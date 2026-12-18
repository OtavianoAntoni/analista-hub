using System.Globalization;
using System.Text;
using AnalistaHub.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;

namespace AnalistaHub.Views;

/// <summary>
/// OTDR-001 — bancada de curvas OTDR dentro do HUB.
///
/// Substitui abrir o STV curva a curva para conferir data, comprimento, perda e eventos: abre
/// arquivos ou uma pasta inteira, mostra uma linha por curva com as colunas que o analista escolher
/// (OTDR-002: cada parâmetro é uma coluna que pode ser mostrada ou ocultada, e a escolha fica
/// gravada), e o traço com os eventos da seleção.
///
/// Só lê. Nada é gravado nos arquivos do analista.
/// </summary>
public sealed partial class OtdrWindow : Window
{
    private const double WidthDip = 1120;
    private const double HeightDip = 720;
    private const int MaxOverlay = 6;
    private const double RowHeight = 28;

    private static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Curvas abertas, na ordem em que chegaram (a tabela aplica filtro e ordenação por cima).</summary>
    private readonly List<OtdrSor.Trace> _traces = new();
    private readonly List<(string File, string Problem)> _failures = new();
    private readonly HashSet<string> _loadedFiles = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Linhas como estão na tela agora (filtradas e ordenadas).</summary>
    private List<OtdrSor.Trace> _view = new();
    private List<OtdrSor.Trace> _selected = new();

    private List<string> _columns = new();
    private string _sortKey = "data";
    private bool _sortDesc;
    private bool _busy;
    private bool _rebuilding;   // a tabela está sendo remontada: a seleção muda sem ser do usuário
    private FileDrop? _drop;    // OTDR-002: arquivos/pastas arrastados do Explorer (WM_DROPFILES)

    // geometria do traço desenhado, para o leitor de cursor
    private double _plotX0, _plotX1, _plotY0, _plotY1, _kmMax, _dbTop, _dbBottom;

    private string? _pendingPaths;
    private bool _pendingActivate = true;

    public OtdrWindow()
    {
        InitializeComponent();
        // OTDR-001: título curto + ícone do HUB no título do SO (padronizado com VSC-003)
        UiKit.ApplyWindowIdentity(this, AppPaths.ModoDeTeste ? "Curvas OTDR (teste)" : "Curvas OTDR");

        // tamanho fixo, mesmo motivo da janela principal e do VSC Log (UI-004: reflow caro, área nova branca)
        try
        {
            var presenter = OverlappedPresenter.Create();
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = true;
            AppWindow.SetPresenter(presenter);
        }
        catch (Exception ex) { AppPaths.Log("Otdr: presenter — " + ex.Message); }

        UiKit.TryMica(this);
        UiKit.ApplyTheme(RootGrid);
        UiKit.ApplyChrome(this, round: true);

        _columns = LoadColumns();
        ClockBox.SelectedIndex = SettingsService.Current.OtdrClockUtc ? 0 : 1;

        var rowStyle = new Style(typeof(ListViewItem));
        rowStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(12, 0, 12, 0)));
        rowStyle.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, RowHeight));
        rowStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Left));
        TraceList.ItemContainerStyle = rowStyle;

        OpenFilesButton.Click += async (_, _) => await PickFilesAsync();
        OpenFolderButton.Click += async (_, _) => await PickFolderAsync();
        ClearButton.Click += (_, _) => ClearAll();
        CopyTableButton.Click += (_, _) => CopyTable();
        CopyDetailButton.Click += (_, _) => CopyDetail();
        FilterBox.TextChanged += (_, _) => RenderTable();
        ClockBox.SelectionChanged += (_, _) =>
        {
            SettingsService.Current.OtdrClockUtc = ClockBox.SelectedIndex != 1;
            SettingsService.Save();
            RenderTable();
            RenderDetail();
        };
        TraceList.SelectionChanged += (_, _) => { if (!_rebuilding) OnSelectionChanged(); };
        DetailTabs.SelectionChanged += (_, _) => RenderDetail();

        ColumnsButton.Flyout = BuildColumnsFlyout();

        CurveCanvas.SizeChanged += (_, _) => RenderCurve();
        CurveCanvas.PointerMoved += OnCurvePointer;
        CurveCanvas.PointerExited += (_, _) => ReadoutText.Text = "";

        // OTDR-002: o arrasto do Explorer chega por WM_DROPFILES (FileDrop). O Drop do WinUI ficou
        // como reserva — é o caminho que estourou COMException 0x80040064 (DV_E_FORMATETC) em
        // GetStorageItemsAsync no log de 16/12/18/12; quem chegar primeiro carrega, e o LoadAsync
        // ignora caminho já lido.
        _drop = new FileDrop(this, caminhos => _ = LoadAsync(caminhos));
        Closed += (_, _) => _drop?.Desligar();
        RootGrid.DragOver += (_, e) =>
        {
            try
            {
                if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
                e.AcceptedOperation = DataPackageOperation.Copy;
            }
            catch (Exception ex) { AppPaths.Log("Otdr.DragOver: " + ex.Message); }
        };
        RootGrid.Drop += async (_, e) =>
        {
            try
            {
                if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
                // a lista de itens só vale enquanto o arrasto não termina: segura com o deferral
                var deferral = e.GetDeferral();
                List<string> caminhos;
                try
                {
                    var items = await e.DataView.GetStorageItemsAsync();
                    caminhos = items.Select(i => i.Path).Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
                }
                finally { deferral.Complete(); }
                AppPaths.Log($"FileDrop: {caminhos.Count} caminho(s) recebido(s) por Drop do WinUI");
                await LoadAsync(caminhos);
            }
            catch (Exception ex) { AppPaths.Log("Otdr.Drop(WinUI): " + ex.Message); }
        };

        RenderHeader();
        RenderTable();
        RenderDetail();
    }

    private bool ClockUtc => ClockBox.SelectedIndex != 1;

    // ------------------------------------------------------------------ colunas (OTDR-002)

    /// <summary>Colunas gravadas em settings.json; chave desconhecida é ignorada e "Arquivo" nunca some.</summary>
    private static List<string> LoadColumns()
    {
        var saved = SettingsService.Current.OtdrColumns ?? new List<string>();
        var keys = saved.Where(k => OtdrSor.FindColumn(k) is not null)
                        .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (keys.Count == 0) keys = OtdrSor.DefaultColumnKeys();
        foreach (var fixo in OtdrSor.Columns.Where(c => c.Fixed).Reverse())
            if (!keys.Contains(fixo.Key, StringComparer.OrdinalIgnoreCase)) keys.Insert(0, fixo.Key);
        return keys;
    }

    private void SetColumns(IEnumerable<string> keys)
    {
        // a ordem é sempre a do catálogo: mostrar/ocultar não embaralha a tabela
        var wanted = new HashSet<string>(keys, StringComparer.OrdinalIgnoreCase);
        _columns = OtdrSor.Columns.Where(c => c.Fixed || wanted.Contains(c.Key)).Select(c => c.Key).ToList();
        SettingsService.Current.OtdrColumns = _columns.ToList();
        SettingsService.Save();
        if (!_columns.Contains(_sortKey, StringComparer.OrdinalIgnoreCase)) { _sortKey = "arquivo"; _sortDesc = false; }
        RenderHeader();
        RenderTable();
    }

    private void HideColumn(string key)
    {
        if (OtdrSor.FindColumn(key) is { Fixed: true }) return;
        SetColumns(_columns.Where(k => !string.Equals(k, key, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Flyout "Colunas": uma caixa por parâmetro, agrupadas, com Todas / Padrão.</summary>
    private Flyout BuildColumnsFlyout()
    {
        var flyout = new Flyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        flyout.Opening += (_, _) => flyout.Content = BuildColumnsPanel(flyout);
        return flyout;
    }

    private FrameworkElement BuildColumnsPanel(Flyout flyout)
    {
        var root = new StackPanel { Spacing = 6, Width = 460 };

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var all = new Button { Content = "Todas", FontSize = 11.5, Padding = new Thickness(10, 3, 10, 3) };
        all.Click += (_, _) => { SetColumns(OtdrSor.Columns.Select(c => c.Key)); flyout.Content = BuildColumnsPanel(flyout); };
        var def = new Button { Content = "Restaurar padrão", FontSize = 11.5, Padding = new Thickness(10, 3, 10, 3) };
        def.Click += (_, _) => { SetColumns(OtdrSor.DefaultColumnKeys()); flyout.Content = BuildColumnsPanel(flyout); };
        actions.Children.Add(all);
        actions.Children.Add(def);
        actions.Children.Add(new TextBlock
        {
            Text = "clique direito no título de uma coluna para ocultá-la",
            FontSize = 10.5,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(UiKit.DimText)
        });
        root.Children.Add(actions);

        var scroll = new ScrollViewer { MaxHeight = 440, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var groups = new StackPanel { Spacing = 8 };
        foreach (var grupo in OtdrSor.Columns.GroupBy(c => c.Group))
        {
            var box = new StackPanel { Spacing = 0 };
            box.Children.Add(new TextBlock
            {
                Text = grupo.Key.ToUpper(Br),
                FontSize = 9.5,
                CharacterSpacing = 70,
                Margin = new Thickness(0, 2, 0, 0),
                Foreground = new SolidColorBrush(UiKit.DimText)
            });
            var wrap = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = 150, ItemHeight = 30 };
            foreach (var col in grupo)
            {
                var cb = new CheckBox
                {
                    Content = col.Label,
                    FontSize = 12,
                    MinWidth = 0,
                    IsChecked = _columns.Contains(col.Key, StringComparer.OrdinalIgnoreCase),
                    IsEnabled = !col.Fixed
                };
                if (!string.IsNullOrEmpty(col.Hint)) ToolTipService.SetToolTip(cb, col.Hint);
                var key = col.Key;
                cb.Checked += (_, _) => SetColumns(_columns.Append(key));
                cb.Unchecked += (_, _) => HideColumn(key);
                wrap.Children.Add(cb);
            }
            box.Children.Add(wrap);
            groups.Children.Add(box);
        }
        scroll.Content = groups;
        root.Children.Add(scroll);
        return root;
    }

    // ------------------------------------------------------------------ tabela

    private IEnumerable<OtdrSor.Column> VisibleColumns() =>
        _columns.Select(OtdrSor.FindColumn).OfType<OtdrSor.Column>();

    private double TableWidth() => VisibleColumns().Sum(c => c.Width) + 24;

    private void RenderHeader()
    {
        HeaderRow.Children.Clear();
        HeaderRow.ColumnDefinitions.Clear();
        var i = 0;
        foreach (var col in VisibleColumns())
        {
            HeaderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(col.Width) });
            var arrow = string.Equals(col.Key, _sortKey, StringComparison.OrdinalIgnoreCase) ? (_sortDesc ? " ▼" : " ▲") : "";
            var cell = new Border
            {
                Padding = new Thickness(0, 7, 8, 7),
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                Child = new TextBlock
                {
                    Text = col.Label + arrow,
                    FontSize = 11,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    TextWrapping = TextWrapping.NoWrap
                }
            };
            ToolTipService.SetToolTip(cell, string.IsNullOrEmpty(col.Hint)
                ? "clique para ordenar · clique direito para ocultar"
                : col.Hint + " · clique para ordenar · clique direito para ocultar");

            var key = col.Key;
            cell.Tapped += (_, _) =>
            {
                if (string.Equals(_sortKey, key, StringComparison.OrdinalIgnoreCase)) _sortDesc = !_sortDesc;
                else { _sortKey = key; _sortDesc = false; }
                RenderHeader();
                RenderTable();
            };
            cell.RightTapped += (_, e) =>
            {
                e.Handled = true;
                var menu = new MenuFlyout();
                var hide = new MenuFlyoutItem { Text = $"Ocultar «{OtdrSor.FindColumn(key)?.Label}»", IsEnabled = OtdrSor.FindColumn(key) is not { Fixed: true } };
                hide.Click += (_, _) => HideColumn(key);
                var choose = new MenuFlyoutItem { Text = "Escolher colunas…" };
                choose.Click += (_, _) => ColumnsButton.Flyout?.ShowAt(ColumnsButton);
                var reset = new MenuFlyoutItem { Text = "Restaurar padrão" };
                reset.Click += (_, _) => SetColumns(OtdrSor.DefaultColumnKeys());
                menu.Items.Add(hide);
                menu.Items.Add(new MenuFlyoutSeparator());
                menu.Items.Add(choose);
                menu.Items.Add(reset);
                menu.ShowAt(cell, e.GetPosition(cell));
            };

            Grid.SetColumn(cell, i++);
            HeaderRow.Children.Add(cell);
        }
        TableGrid.Width = TableWidth();
    }

    private List<OtdrSor.Trace> FilteredSorted()
    {
        var utc = ClockUtc;
        IEnumerable<OtdrSor.Trace> q = _traces;

        var filtro = (FilterBox.Text ?? "").Trim();
        if (filtro.Length > 0)
        {
            // procura em todas as colunas visíveis: o que o analista vê é o que ele filtra
            var termos = filtro.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            q = q.Where(t => termos.All(term => _columns.Any(k =>
                OtdrSor.Value(t, k, utc).Contains(term, StringComparison.OrdinalIgnoreCase))));
        }

        var key = _sortKey;
        Func<OtdrSor.Trace, double?> num = t => OtdrSor.SortNumber(t, key);
        var numeric = _traces.Any(t => num(t) is not null);
        // vazio vai para o fim nos dois sentidos
        IOrderedEnumerable<OtdrSor.Trace> ordered = numeric
            ? (_sortDesc ? q.OrderByDescending(t => num(t) ?? double.MinValue) : q.OrderBy(t => num(t) ?? double.MaxValue))
            : (_sortDesc ? q.OrderByDescending(t => OtdrSor.Value(t, key, utc), StringComparer.OrdinalIgnoreCase)
                         : q.OrderBy(t => OtdrSor.Value(t, key, utc), StringComparer.OrdinalIgnoreCase));
        return ordered.ThenBy(t => t.FileName, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.IndexInFile).ToList();
    }

    private void RenderTable()
    {
        var keepSelected = _selected.ToHashSet();
        _view = FilteredSorted();
        var utc = ClockUtc;
        var cols = VisibleColumns().ToList();
        var dim = new SolidColorBrush(UiKit.DimText);
        var bad = new SolidColorBrush(UiKit.Bad);

        _rebuilding = true;
        TraceList.Items.Clear();
        foreach (var t in _view)
        {
            var row = new Grid { Tag = t, Height = RowHeight };
            for (var i = 0; i < cols.Count; i++)
            {
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(cols[i].Width) });
                var key = cols[i].Key;
                var text = OtdrSor.Value(t, key, utc);
                var tb = new TextBlock
                {
                    Text = text.Length > 0 ? text : "—",
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 8, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    TextWrapping = TextWrapping.NoWrap
                };
                if (text.Length == 0) tb.Foreground = dim;
                if (key == "checksum" && text == "não confere") tb.Foreground = bad;
                if (key is "data" or "lambda" or "comprimento" or "perda_total" or "pulso" or "orl" or "atenuacao")
                    tb.FontFamily = new FontFamily("Consolas");
                if (key == "arquivo" && t.Warnings.Count > 0)
                {
                    tb.Text = "⚠ " + tb.Text;
                    ToolTipService.SetToolTip(tb, string.Join("\n", t.Warnings));
                }
                else if (text.Length > 0) ToolTipService.SetToolTip(tb, text);
                Grid.SetColumn(tb, i);
                row.Children.Add(tb);
            }
            TraceList.Items.Add(row);
        }

        // a seleção sobrevive a filtrar e ordenar
        foreach (var item in TraceList.Items.OfType<Grid>())
            if (item.Tag is OtdrSor.Trace t && keepSelected.Contains(t)) TraceList.SelectedItems.Add(item);
        _rebuilding = false;
        OnSelectionChanged();

        EmptyText.Visibility = _traces.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_traces.Count > 0 && _view.Count == 0)
        {
            EmptyText.Text = "Nenhuma curva casa com o filtro.";
            EmptyText.Visibility = Visibility.Visible;
        }
        UpdateStatus();
    }

    private void OnSelectionChanged()
    {
        _selected = TraceList.SelectedItems.OfType<Grid>()
            .Select(g => g.Tag).OfType<OtdrSor.Trace>()
            .OrderBy(t => _view.IndexOf(t)).ToList();
        RenderCurve();
        RenderDetail();
    }

    // ------------------------------------------------------------------ abrir

    /// <summary>
    /// OTDR-002 (prova): manda o próprio WM_DROPFILES para esta janela, com um HDROP montado aqui
    /// dentro — é o que o shell faz quando o analista solta arquivos vindos do Explorer. Existe
    /// porque o arrasto real não pode ser automatizado (mexeria no mouse do dono); com isto a
    /// recepção do drop é provada sem tocar no cursor. Uso: `--otdr-panel --otdr-drop <caminho>`.
    /// </summary>
    public void SimularDrop(params string[] caminhos)
    {
        try
        {
            var hwnd = UiKit.Hwnd(this);
            var bytes = Encoding.Unicode.GetBytes(string.Join("\0", caminhos) + "\0\0");
            const uint GHND = 0x0042;
            const int cabecalho = 20;   // DROPFILES: pFiles(4) + pt(8) + fNC(4) + fWide(4)
            var h = Native.GlobalAlloc(GHND, (UIntPtr)(cabecalho + bytes.Length));
            if (h == IntPtr.Zero) { AppPaths.Log("Otdr.SimularDrop: GlobalAlloc falhou"); return; }

            var p = Native.GlobalLock(h);
            try
            {
                System.Runtime.InteropServices.Marshal.WriteInt32(p, 0, cabecalho);   // pFiles
                System.Runtime.InteropServices.Marshal.WriteInt32(p, 4, 0);           // pt.x
                System.Runtime.InteropServices.Marshal.WriteInt32(p, 8, 0);           // pt.y
                System.Runtime.InteropServices.Marshal.WriteInt32(p, 12, 0);          // fNC
                System.Runtime.InteropServices.Marshal.WriteInt32(p, 16, 1);          // fWide
                System.Runtime.InteropServices.Marshal.Copy(bytes, 0, p + cabecalho, bytes.Length);
            }
            finally { Native.GlobalUnlock(h); }

            Native.PostMessage(hwnd, Native.WM_DROPFILES, h, IntPtr.Zero);
            AppPaths.Log($"Otdr.SimularDrop: WM_DROPFILES enviado ({caminhos.Length} caminho(s))");
        }
        catch (Exception ex) { AppPaths.Log("Otdr.SimularDrop: " + ex); }
    }

    private async Task PickFilesAsync()
    {
        try
        {
            var picker = new Windows.Storage.Pickers.FileOpenPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, UiKit.Hwnd(this));
            foreach (var ext in OtdrSor.Extensions) picker.FileTypeFilter.Add(ext);
            var files = await picker.PickMultipleFilesAsync();
            if (files is null || files.Count == 0) return;
            await LoadAsync(files.Select(f => f.Path).ToList());
        }
        catch (Exception ex) { AppPaths.Log("Otdr.PickFiles: " + ex.Message); SetStatus("Não foi possível abrir o seletor de arquivos.", UiKit.Bad); }
    }

    private async Task PickFolderAsync()
    {
        try
        {
            var picker = new Windows.Storage.Pickers.FolderPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, UiKit.Hwnd(this));
            picker.FileTypeFilter.Add("*");
            var folder = await picker.PickSingleFolderAsync();
            if (folder is null) return;
            SettingsService.Current.OtdrLastFolder = folder.Path;
            SettingsService.Save();
            await LoadAsync(new List<string> { folder.Path });
        }
        catch (Exception ex) { AppPaths.Log("Otdr.PickFolder: " + ex.Message); SetStatus("Não foi possível abrir o seletor de pastas.", UiKit.Bad); }
    }

    /// <summary>Caminhos separados por ';' ou quebra de linha (valor vindo da busca, do atalho ou de --otdr).</summary>
    public static List<string> SplitPaths(string? text) =>
        (text ?? "").Split(new[] { ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(p => p.Trim().Trim('"')).Where(p => p.Length > 0).ToList();

    public async Task LoadAsync(List<string> paths)
    {
        if (_busy || paths.Count == 0) return;
        _busy = true;
        OpenFilesButton.IsEnabled = OpenFolderButton.IsEnabled = false;
        SetStatus("Lendo curvas…", UiKit.Unknown);

        try
        {
            var files = OtdrSor.ExpandPaths(paths).Where(f => !_loadedFiles.Contains(f)).ToList();
            var naoSuportados = paths.Where(File.Exists).Where(p => !OtdrSor.IsSupported(p)).ToList();

            var lidas = await Task.Run(() =>
            {
                var ok = new List<OtdrSor.Trace>();
                var falhas = new List<(string, string)>();
                foreach (var f in files)
                {
                    try { ok.AddRange(OtdrSor.ReadFile(f)); }
                    catch (Exception ex) { falhas.Add((f, ex.Message)); }
                }
                return (ok, falhas);
            });

            foreach (var f in files) _loadedFiles.Add(f);
            _traces.AddRange(lidas.ok);
            _failures.AddRange(lidas.falhas);
            foreach (var p in naoSuportados)
                _failures.Add((p, "formato não lido pelo HUB (.trc, .csor e .tst são proprietários: exporte como .sor)"));

            AppPaths.Log($"Otdr: {files.Count} arquivo(s), {lidas.ok.Count} curva(s), {lidas.falhas.Count} falha(s)");
            RenderTable();

            // a primeira curva nova já aparece selecionada: o analista vê o traço sem clicar
            if (_selected.Count == 0 && TraceList.Items.Count > 0) TraceList.SelectedIndex = 0;
            if (files.Count == 0 && naoSuportados.Count == 0)
                SetStatus(paths.Count > 0 ? "Nenhum .sor novo nesses caminhos." : "Nada para abrir.", UiKit.Warn);
        }
        catch (Exception ex)
        {
            AppPaths.Log("Otdr.Load: " + ex);
            SetStatus("Falha ao ler: " + ex.Message, UiKit.Bad);
        }
        finally
        {
            _busy = false;
            OpenFilesButton.IsEnabled = OpenFolderButton.IsEnabled = true;
        }
    }

    private void ClearAll()
    {
        _traces.Clear();
        _failures.Clear();
        _loadedFiles.Clear();
        _selected.Clear();
        FilterBox.Text = "";
        EmptyText.Text = "Abra arquivos .sor ou uma pasta (ou arraste para esta janela). Cada curva vira uma linha; em Colunas você escolhe quais parâmetros aparecem.";
        RenderTable();
        RenderCurve();
        RenderDetail();
    }

    private void UpdateStatus()
    {
        if (_traces.Count == 0 && _failures.Count == 0) { SetStatus("Nenhuma curva aberta", UiKit.Unknown); return; }
        var arquivos = _traces.Select(t => t.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var txt = $"{_traces.Count} curva{(_traces.Count == 1 ? "" : "s")} de {arquivos} arquivo{(arquivos == 1 ? "" : "s")}";
        if (_view.Count != _traces.Count) txt += $" · {_view.Count} no filtro";
        if (_failures.Count > 0) txt += $" · {_failures.Count} sem leitura (ver Avisos)";
        SetStatus(txt, _failures.Count > 0 ? UiKit.Warn : UiKit.Ok);
    }

    private void SetStatus(string text, Windows.UI.Color color)
    {
        StatusText.Text = text;
        StateDot.Fill = new SolidColorBrush(color);
    }

    // ------------------------------------------------------------------ traço

    private static readonly Windows.UI.Color[] Palette =
    {
        Windows.UI.Color.FromArgb(255, 0x3F, 0xA7, 0xD6),
        Windows.UI.Color.FromArgb(255, 0xF5, 0xA6, 0x23),
        Windows.UI.Color.FromArgb(255, 0x6C, 0xD6, 0x8A),
        Windows.UI.Color.FromArgb(255, 0xE8, 0x7A, 0xC8),
        Windows.UI.Color.FromArgb(255, 0xB3, 0x9D, 0xF2),
        Windows.UI.Color.FromArgb(255, 0xE8, 0x7A, 0x7A),
    };

    private static double KmPerPoint(OtdrSor.Trace t) =>
        t.ResolutionM is double r && r > 0 ? r / 1000.0 : 0.001;

    private void RenderCurve()
    {
        CurveCanvas.Children.Clear();
        var w = CurveCanvas.ActualWidth;
        var h = CurveCanvas.ActualHeight;
        var traces = _selected.Where(t => t.Points.Length > 1).Take(MaxOverlay).ToList();

        if (_selected.Count == 0)
        {
            LegendText.Text = "Selecione uma ou mais linhas para ver o traço (até 6 sobrepostos).";
            return;
        }
        if (traces.Count == 0 || w < 60 || h < 40)
        {
            LegendText.Text = "A curva selecionada não tem pontos de traço no arquivo.";
            return;
        }

        // margens para os rótulos dos eixos
        _plotX0 = 46; _plotX1 = w - 10; _plotY0 = 8; _plotY1 = h - 20;
        _kmMax = traces.Max(t => t.Points.Length * KmPerPoint(t));
        _dbTop = traces.Max(t => t.Points.Max());
        _dbBottom = traces.Min(t => t.Points.Min());
        if (_dbTop - _dbBottom < 1) _dbBottom = _dbTop - 1;
        _dbTop += 0.5;
        if (_kmMax <= 0) _kmMax = 1;

        var dim = new SolidColorBrush(UiKit.DimText);
        var grid = new SolidColorBrush(UiKit.SubtleStroke);

        // grade: 5 divisões em cada eixo
        for (var k = 0; k <= 5; k++)
        {
            var x = _plotX0 + (_plotX1 - _plotX0) * k / 5;
            var y = _plotY0 + (_plotY1 - _plotY0) * k / 5;
            CurveCanvas.Children.Add(new Line { X1 = x, X2 = x, Y1 = _plotY0, Y2 = _plotY1, Stroke = grid, StrokeThickness = 0.5 });
            CurveCanvas.Children.Add(new Line { X1 = _plotX0, X2 = _plotX1, Y1 = y, Y2 = y, Stroke = grid, StrokeThickness = 0.5 });
            AddLabel((_kmMax * k / 5).ToString("0.##", Br), x - 12, _plotY1 + 3, dim);
            AddLabel((_dbTop - (_dbTop - _dbBottom) * k / 5).ToString("0.#", Br), 4, y - 7, dim);
        }
        AddLabel("km", _plotX1 - 14, _plotY1 + 3, dim);
        // a unidade de Y fica à direita: à esquerda ela encostava no rótulo do primeiro traço da grade
        AddLabel("dB", _plotX1 - 14, _plotY0 - 2, dim);

        // traços: redução min/máx por coluna de pixel, para não desenhar 100 mil pontos
        LegendText.Inlines.Clear();
        for (var i = 0; i < traces.Count; i++)
        {
            var t = traces[i];
            var color = Palette[i % Palette.Length];
            var line = new Polyline { Stroke = new SolidColorBrush(color), StrokeThickness = i == 0 ? 1.4 : 1.1 };
            var pts = t.Points;
            var kmPt = KmPerPoint(t);
            var cols = Math.Max(1, (int)(_plotX1 - _plotX0));
            var perCol = Math.Max(1, pts.Length / cols);
            for (var start = 0; start < pts.Length; start += perCol)
            {
                var end = Math.Min(pts.Length, start + perCol);
                float lo = pts[start], hi = pts[start];
                for (var j = start + 1; j < end; j++) { if (pts[j] < lo) lo = pts[j]; if (pts[j] > hi) hi = pts[j]; }
                var x = MapX(start * kmPt);
                line.Points.Add(new Windows.Foundation.Point(x, MapY(hi)));
                if (perCol > 1) line.Points.Add(new Windows.Foundation.Point(x, MapY(lo)));
            }
            CurveCanvas.Children.Add(line);
            LegendText.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = "● ", Foreground = new SolidColorBrush(color) });
            LegendText.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = Short(t) + "    " });
        }

        // eventos da curva principal (a primeira selecionada)
        var main = traces[0];
        var mark = new SolidColorBrush(UiKit.Warn);
        foreach (var ev in main.Events)
        {
            if (ev.DistanceKm < 0 || ev.DistanceKm > _kmMax) continue;
            var x = MapX(ev.DistanceKm);
            CurveCanvas.Children.Add(new Line
            {
                X1 = x, X2 = x, Y1 = _plotY0, Y2 = _plotY1,
                Stroke = mark, StrokeThickness = 0.8, StrokeDashArray = new DoubleCollection { 2, 3 }
            });
            AddLabel(ev.Number.ToString(), x + 2, _plotY0, mark);
        }

        if (_selected.Count > MaxOverlay)
            LegendText.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = $"(+{_selected.Count - MaxOverlay} não desenhadas)" });
    }

    private static string Short(OtdrSor.Trace t)
    {
        var lambda = t.Values.TryGetValue("lambda", out var l) ? $" · {l} nm" : "";
        var curva = t.CurvesInFile > 1 ? $" #{t.IndexInFile}" : "";
        return t.FileName + curva + lambda;
    }

    private double MapX(double km) => _plotX0 + (_plotX1 - _plotX0) * Math.Clamp(km / _kmMax, 0, 1);
    private double MapY(double db) => _plotY0 + (_plotY1 - _plotY0) * Math.Clamp((_dbTop - db) / (_dbTop - _dbBottom), 0, 1);

    private void AddLabel(string text, double x, double y, Brush brush)
    {
        var tb = new TextBlock { Text = text, FontSize = 9.5, Foreground = brush };
        Canvas.SetLeft(tb, x);
        Canvas.SetTop(tb, y);
        CurveCanvas.Children.Add(tb);
    }

    /// <summary>Leitor de cursor: distância e nível do traço principal sob o mouse.</summary>
    private void OnCurvePointer(object sender, PointerRoutedEventArgs e)
    {
        var main = _selected.FirstOrDefault(t => t.Points.Length > 1);
        if (main is null || _plotX1 <= _plotX0) { ReadoutText.Text = ""; return; }
        var p = e.GetCurrentPoint(CurveCanvas).Position;
        if (p.X < _plotX0 || p.X > _plotX1) { ReadoutText.Text = ""; return; }
        var km = (p.X - _plotX0) / (_plotX1 - _plotX0) * _kmMax;
        var idx = (int)Math.Round(km / KmPerPoint(main));
        if (idx < 0 || idx >= main.Points.Length) { ReadoutText.Text = $"{km.ToString("0.000", Br)} km"; return; }
        ReadoutText.Text = $"{km.ToString("0.000", Br)} km · {main.Points[idx].ToString("0.00", Br)} dB";
    }

    // ------------------------------------------------------------------ detalhe

    private void RenderDetail()
    {
        DetailPanel.Children.Clear();
        var dim = new SolidColorBrush(UiKit.DimText);
        var main = _selected.FirstOrDefault();

        if (DetailTabs.SelectedItem == TabWarnings)
        {
            var avisos = WarningLines();
            if (avisos.Count == 0) DetailPanel.Children.Add(Note("Nenhum aviso.", dim));
            foreach (var a in avisos) DetailPanel.Children.Add(Note(a, dim, wrap: true));
            return;
        }

        if (main is null)
        {
            DetailPanel.Children.Add(Note("Selecione uma curva na tabela.", dim));
            return;
        }

        DetailPanel.Children.Add(new TextBlock
        {
            Text = Short(main),
            FontSize = 12,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 0, 4)
        });

        if (DetailTabs.SelectedItem == TabParams) RenderParams(main, dim);
        else RenderEvents(main, dim);
    }

    private static readonly (string Label, double Width)[] EventCols =
    {
        ("Nº", 28), ("Tipo", 118), ("Dist. (km)", 68), ("Perda (dB)", 64), ("Reflexão (dB)", 78), ("dB/km", 50), ("Comentário", 0)
    };

    private void RenderEvents(OtdrSor.Trace t, Brush dim)
    {
        if (t.Events.Count == 0) { DetailPanel.Children.Add(Note("A curva não tem tabela de eventos.", dim)); return; }

        DetailPanel.Children.Add(EventRow(EventCols.Select(c => c.Label).ToArray(), header: true));
        foreach (var e in t.Events)
        {
            DetailPanel.Children.Add(EventRow(new[]
            {
                e.Number.ToString(),
                e.Kind,
                e.DistanceKm.ToString("0.000", Br),
                e.LossDb is double l ? l.ToString("0.000", Br) : "",
                e.ReflectanceDb is double r ? r.ToString("0.00", Br) : "",
                e.SlopeDbKm is double s ? s.ToString("0.000", Br) : "",
                e.Comment
            }, header: false));
        }
    }

    private static Grid EventRow(string[] values, bool header)
    {
        var g = new Grid { Padding = new Thickness(0, header ? 0 : 3, 0, 3) };
        for (var i = 0; i < EventCols.Length; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = EventCols[i].Width > 0 ? new GridLength(EventCols[i].Width) : new GridLength(1, GridUnitType.Star)
            });
            var tb = new TextBlock
            {
                Text = values[i],
                FontSize = header ? 10 : 11.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap,
                Margin = new Thickness(0, 0, 6, 0),
                IsTextSelectionEnabled = !header
            };
            if (header) tb.Foreground = new SolidColorBrush(UiKit.DimText);
            else if (i >= 2 && i <= 5) tb.FontFamily = new FontFamily("Consolas");
            Grid.SetColumn(tb, i);
            g.Children.Add(tb);
        }
        return g;
    }

    private void RenderParams(OtdrSor.Trace t, Brush dim)
    {
        foreach (var grupo in OtdrSor.AllParameters(t, ClockUtc).GroupBy(p => p.Group))
        {
            DetailPanel.Children.Add(new TextBlock
            {
                Text = grupo.Key.ToUpper(Br),
                FontSize = 9.5,
                CharacterSpacing = 70,
                Margin = new Thickness(0, 6, 0, 2),
                Foreground = dim
            });
            foreach (var p in grupo)
            {
                var g = new Grid { ColumnSpacing = 8 };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.Children.Add(new TextBlock { Text = p.Label, FontSize = 11.5, Foreground = dim });
                var v = new TextBlock { Text = p.Value, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
                Grid.SetColumn(v, 1);
                g.Children.Add(v);
                DetailPanel.Children.Add(g);
            }
        }
    }

    private List<string> WarningLines()
    {
        var list = _failures.Select(f => $"{System.IO.Path.GetFileName(f.File)} — {f.Problem}").ToList();
        foreach (var t in _traces)
            foreach (var w in t.Warnings) list.Add($"{t.FileName} — {w}");
        foreach (var t in _traces.Where(t => t.Values.TryGetValue("checksum", out var c) && c == "não confere"))
            list.Add($"{t.FileName} — checksum não confere: o arquivo pode ter sido alterado ou o OTDR calcula de outro jeito.");
        return list;
    }

    private static TextBlock Note(string text, Brush brush, bool wrap = true) => new()
    {
        Text = text,
        FontSize = 11.5,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        IsTextSelectionEnabled = true,
        Foreground = brush
    };

    // ------------------------------------------------------------------ copiar

    /// <summary>
    /// Copia as colunas visíveis em TSV (cola em colunas no Excel): as linhas selecionadas ou, sem
    /// seleção, tudo o que está no filtro.
    /// </summary>
    private void CopyTable()
    {
        var linhas = _selected.Count > 0 ? _view.Where(_selected.Contains).ToList() : _view;
        if (linhas.Count == 0) { SetStatus("Nada para copiar.", UiKit.Warn); return; }
        var cols = VisibleColumns().ToList();
        var utc = ClockUtc;
        var sb = new StringBuilder();
        sb.AppendLine(string.Join("\t", cols.Select(c => c.Label)));
        foreach (var t in linhas)
            sb.AppendLine(string.Join("\t", cols.Select(c => OtdrSor.Value(t, c.Key, utc).Replace('\t', ' '))));
        if (ClipboardService.SetText(sb.ToString().TrimEnd()))
            SetStatus($"{linhas.Count} linha{(linhas.Count == 1 ? "" : "s")} copiada{(linhas.Count == 1 ? "" : "s")} ({cols.Count} colunas)", UiKit.Ok);
    }

    /// <summary>Copia a aba aberta (eventos, parâmetros ou avisos) da curva principal.</summary>
    private void CopyDetail()
    {
        var sb = new StringBuilder();
        var main = _selected.FirstOrDefault();
        if (DetailTabs.SelectedItem == TabWarnings)
            foreach (var a in WarningLines()) sb.AppendLine(a);
        else if (main is not null && DetailTabs.SelectedItem == TabParams)
        {
            sb.AppendLine(Short(main));
            foreach (var p in OtdrSor.AllParameters(main, ClockUtc)) sb.AppendLine($"{p.Label}\t{p.Value}");
        }
        else if (main is not null)
        {
            sb.AppendLine(Short(main));
            sb.AppendLine(string.Join("\t", EventCols.Select(c => c.Label)));
            foreach (var e in main.Events)
                sb.AppendLine(string.Join("\t", e.Number, e.Kind, e.DistanceKm.ToString("0.000", Br),
                    e.LossDb?.ToString("0.000", Br) ?? "", e.ReflectanceDb?.ToString("0.00", Br) ?? "",
                    e.SlopeDbKm?.ToString("0.000", Br) ?? "", e.Comment));
        }
        if (sb.Length == 0) return;
        if (ClipboardService.SetText(sb.ToString().TrimEnd()))
        {
            CopiedText.Visibility = Visibility.Visible;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += (_, _) => { CopiedText.Visibility = Visibility.Collapsed; timer.Stop(); };
            timer.Start();
        }
    }

    // ------------------------------------------------------------------ janela

    /// <summary>Mostra o painel; <paramref name="paths"/> (opcional) abre curvas logo em seguida.</summary>
    public void ShowPanel(string? paths = null, bool activate = true)
    {
        _pendingPaths = paths;
        _pendingActivate = activate;

        // BUG-001 (mesmo cuidado do VSC Log): janela criada neste ciclo ainda não tem HWND
        if (WindowReady()) { PresentPanel(); return; }
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            try { PresentPanel(); }
            catch (Exception ex) { AppPaths.Log("Otdr.ShowPanel (adiado): " + ex); }
        });
    }

    private bool WindowReady()
    {
        try { return AppWindow is not null && UiKit.Hwnd(this) != IntPtr.Zero; }
        catch { return false; }
    }

    private void PresentPanel()
    {
        PlaceWindow();
        AppWindow.Show();
        PlaceWindow();      // depois do Show: a superfície nasce no tamanho certo (ver VscLogWindow)

        if (_pendingActivate)
        {
            Activate();
            UiKit.ForceForeground(this);
        }
        _pendingActivate = true;

        var paths = SplitPaths(_pendingPaths);
        _pendingPaths = null;
        if (paths.Count > 0) _ = LoadAsync(paths);

        AppPaths.Log($"Otdr: painel apresentado hwnd={UiKit.HwndSafe(this)} curvas={_traces.Count}");
    }

    public void HidePanel()
    {
        try { AppWindow.Hide(); } catch (Exception ex) { AppPaths.Log("Otdr.HidePanel: " + ex.Message); }
    }

    public bool Visible
    {
        get
        {
            try { return AppWindow is not null && AppWindow.IsVisible; }
            catch { return false; }
        }
    }

    public void ApplyThemeNow()
    {
        UiKit.ApplyTheme(RootGrid);
        UiKit.ApplyChrome(this, round: true);
        // tabela, traço e detalhe são montados em código com cores do tema: refaz tudo
        RenderHeader();
        RenderTable();
        RenderCurve();
        RenderDetail();
    }

    private void PlaceWindow()
    {
        try
        {
            var scale = UiKit.Scale(this);
            var (left, top, right, bottom) = UiKit.WorkAreaAtCursor();
            var w = Math.Min((int)Math.Round(WidthDip * scale), right - left);
            var h = Math.Min((int)Math.Round(HeightDip * scale), (bottom - top) - (int)Math.Round(48 * scale));
            var x = left + Math.Max(0, (right - left - w) / 2);
            var y = top + Math.Max(0, (bottom - top - h) / 2);
            if (AppPaths.ModoDeTeste) { x = -32000; y = -32000; }
            AppWindow.Move(new PointInt32(x, y));
            AppWindow.ResizeClient(new SizeInt32(w, h));
        }
        catch (Exception ex) { AppPaths.Log("Otdr.PlaceWindow: " + ex.Message); }
    }
}

/// <summary>Porta única da janela OTDR (mesmo ciclo de vida do <see cref="VscLogController"/>).</summary>
public static class OtdrController
{
    private static OtdrWindow? _panel;
    private static bool _closed;

    public static void Open(string? paths = null, bool activate = true)
    {
        try
        {
            if (_panel is null || _closed)
            {
                _panel = new OtdrWindow();
                _closed = false;
                _panel.Closed += (_, _) =>
                {
                    _closed = true;
                    AppPaths.Log("Otdr: painel fechado pelo usuário — próxima abertura cria janela nova");
                };
            }
            _panel.ShowPanel(paths, activate);
        }
        catch (Exception ex) { AppPaths.Log("OtdrController.Open: " + ex); }
    }

    public static void HideAll()
    {
        try { _panel?.HidePanel(); } catch { }
    }

    /// <summary>OTDR-002 (prova): dispara o WM_DROPFILES na janela aberta (ver OtdrWindow.SimularDrop).</summary>
    public static void SimularDrop(string caminho)
    {
        try { _panel?.SimularDrop(caminho); }
        catch (Exception ex) { AppPaths.Log("OtdrController.SimularDrop: " + ex.Message); }
    }

    public static void Rebuild()
    {
        if (_panel is null) return;
        var visivel = _panel.Visible;
        try { _panel.HidePanel(); } catch { }
        _panel = null;
        _closed = false;
        if (visivel) Open();
    }

    public static void ApplyTheme()
    {
        try { _panel?.ApplyThemeNow(); } catch (Exception ex) { AppPaths.Log("Otdr.ApplyTheme: " + ex.Message); }
    }
}
