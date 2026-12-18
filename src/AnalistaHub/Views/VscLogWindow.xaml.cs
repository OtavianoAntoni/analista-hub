using System.Collections.ObjectModel;
using AnalistaHub.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.System;

namespace AnalistaHub.Views;

/// <summary>Uma tentativa (sessão) na lista da esquerda.</summary>
public sealed class VscSessionRow
{
    public VscSessionRow(VscLog.Session session, bool isNew)
    {
        Session = session;
        When = session.StartTime;
        Vsc = session.Vsc;
        Id = ShortId(session.Id);
        IsNew = isNew;

        var (verdict, tone) = session.Verdict();
        Verdict = verdict;

        var code = session.Cause().Code ?? session.Attempts().LastOrDefault()?.Final;
        TagText = code?.ToString() ?? (session.Kind == "REGISTRO" ? "REG" : "—");

        var color = tone switch
        {
            "ok" => UiKit.Ok,
            "bad" => UiKit.Bad,
            "warn" => UiKit.Warn,
            _ => UiKit.Unknown
        };
        TagBrush = new SolidColorBrush(color);
        TagBackground = new SolidColorBrush(Windows.UI.Color.FromArgb(
            0x33, color.R, color.G, color.B));

        var routes = session.Attempts().Count;
        Summary = $"{routes} rota{(routes == 1 ? "" : "s")} · {session.Records.Count} linhas";
        NewVisibility = isNew ? Visibility.Visible : Visibility.Collapsed;
    }

    public VscLog.Session Session { get; }
    public string When { get; }
    public string Vsc { get; }
    public string Id { get; }
    public string Summary { get; }
    public string Verdict { get; }
    public string TagText { get; }
    public bool IsNew { get; }
    public Brush TagBrush { get; }
    public Brush TagBackground { get; }
    public Visibility NewVisibility { get; }

    /// <summary>Id curto para a lista: o começo + o domínio (@172.30.x.x) já basta para distinguir.</summary>
    private static string ShortId(string id)
    {
        var at = id.IndexOf('@');
        if (at < 0) return id;
        var left = id[..at];
        return (left.Length > 10 ? left[..10] + "…" : left) + id[at..];
    }
}

/// <summary>Uma rota tentada na tabela do detalhe.</summary>
public sealed class VscRouteRow
{
    public VscRouteRow(int index, VscLog.Route route, int? cause)
    {
        Index = index.ToString();
        Uri = route.Uri;
        Destinations = route.Destinations;

        var code = route.Final;
        CodeText = code?.ToString() ?? "sem resposta";

        var color = code switch
        {
            200 => UiKit.Ok,
            487 => UiKit.Warn,
            null => UiKit.Unknown,
            _ => UiKit.Bad
        };
        CodeBrush = new SolidColorBrush(color);
        CodeBackground = new SolidColorBrush(Windows.UI.Color.FromArgb(0x33, color.R, color.G, color.B));

        CauseVisibility = code.HasValue && cause.HasValue && code == cause && cause != 200
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    public string Index { get; }
    public string Uri { get; }
    public string Destinations { get; }
    public string CodeText { get; }
    public Brush CodeBrush { get; }
    public Brush CodeBackground { get; }
    public Visibility CauseVisibility { get; }
}

/// <summary>
/// VSC-001 — painel do Log Monitor do VSC dentro do HUB.
///
/// Substitui o workflow manual (Ctrl+F no navegador, copiar o 2º par de colchetes, STOP, Apply) por
/// uma bancada: digita o número, escolhe a janela e vê a cascata de rotas com veredito; ou deixa
/// escutando e a tentativa aparece sozinha quando o cliente liga.
///
/// É uma janela de trabalho, não uma HUD: fica aberta, não fecha ao perder o foco, e não rouba o
/// foco do que o analista está fazendo quando é aberta pelo atalho (isso é decidido por quem chama).
/// </summary>
public sealed partial class VscLogWindow : Window
{
    private const double WidthDip = 1040;
    private const double HeightDip = 700;

    private readonly ObservableCollection<VscSessionRow> _rows = new();
    private readonly List<VscLiveCursor> _cursors = new();
    private readonly List<ToggleButton> _fleetChips = new();

    private DispatcherTimer? _timer;
    private DispatcherTimer? _sondaTimer;   // VSC-004: comunicação com os servidores a cada 5 s
    private bool _sondando;                 // uma rodada de sonda por vez
    private readonly Dictionary<string, bool> _ultimoPonto = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _escutaDesde;          // VSC-005: início da sessão de escuta (limite em horas)
    private CancellationTokenSource? _cts;
    private bool _busy;
    private bool _live;
    private int _liveRewind = VscLog.Chunk;
    private VscLog.Session? _selected;

    /// <summary>Ponto de status de cada servidor (um por aparelho, no chip da frota).</summary>
    private readonly Dictionary<string, Microsoft.UI.Xaml.Shapes.Ellipse> _dots =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Resultado da última sonda de proxy, uma por aparelho da rota (VSC-006). Alimenta a linha do
    /// cabeçalho e a evidência copiada — as duas leem daqui, então nunca divergem.
    /// </summary>
    private List<ProxyCheck> _proxies = new();

    /// <summary>Último "DDD x → Aparelho" resolvido, mostrado no estado.</summary>
    private string _routeNote = "";

    // estado pedido por ShowPanel — aplicado quando a janela está pronta para ser apresentada
    private bool _pendingQuery;
    private bool _pendingActivate = true;
    private bool _pendingLive;
    private int _pendingRewind;

    public VscLogWindow()
    {
        InitializeComponent();
        // VSC-003: título curto + ícone do HUB no título do SO (cabeçalho interno segue VSC-002)
        UiKit.ApplyWindowIdentity(this, AppPaths.ModoDeTeste ? "VSC Log Monitor (teste)" : "VSC Log Monitor");

        // janela de tamanho fixo (mesmo motivo da janela principal: reflow caro e área nova branca)
        try
        {
            var presenter = OverlappedPresenter.Create();
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = true;
            AppWindow.SetPresenter(presenter);
        }
        catch (Exception ex) { AppPaths.Log("VscLog: presenter — " + ex.Message); }

        UiKit.TryMica(this);
        UiKit.ApplyTheme(RootGrid);
        UiKit.ApplyChrome(this, round: true);

        SessionList.ItemsSource = _rows;
        SessionList.SelectionChanged += (_, _) => RenderDetail();
        SessionList.IsItemClickEnabled = false;

        WindowBox.SelectedIndex = 1;   // 15 min

        NumberBox.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Enter) return;
            e.Handled = true;
            _ = QueryAsync();
        };
        OriginBox.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Enter) return;
            e.Handled = true;
            _ = QueryAsync();
        };

        QueryButton.Click += (_, _) => _ = QueryAsync();
        ListenToggle.Checked += (_, _) => StartListening();
        ListenToggle.Unchecked += (_, _) => StopListening(keepStatus: true);
        RawButton.Click += (_, _) => ToggleRaw();
        CopyButton.Click += (_, _) => CopyEvidence();

        BuildFleetChips();
        Closed += (_, _) =>
        {
            StopListening(keepStatus: false);
            PararSondaPeriodica();
            _cts?.Cancel();
        };

        ShowNoFleetMessage();
    }

    // ------------------------------------------------------------------ frota

    /// <summary>
    /// Um chip por servidor, montados a partir da configuração da máquina (VSC-004). Sem os botões
    /// "automática" e "todos": sem chip marcado a ferramenta escolhe pelo DDD; marcar um ou mais
    /// chips força aqueles servidores (é toggle, dá para marcar vários).
    /// </summary>
    private void BuildFleetChips()
    {
        FleetChips.Children.Clear();
        _fleetChips.Clear();
        _dots.Clear();
        _ultimoPonto.Clear();

        var fleet = VscLog.Fleet();
        if (fleet.Count == 0) return;

        foreach (var host in fleet)
        {
            var ponto = new Microsoft.UI.Xaml.Shapes.Ellipse
            {
                Width = 7,
                Height = 7,
                Margin = new Thickness(0, 0, 5, 0),
                Fill = new SolidColorBrush(UiKit.Unknown),
                VerticalAlignment = VerticalAlignment.Center
            };
            _dots[host.Label] = ponto;

            var interno = new StackPanel { Orientation = Orientation.Horizontal };
            interno.Children.Add(ponto);
            interno.Children.Add(new TextBlock { Text = host.Label, FontSize = 11 });

            var chip = new ToggleButton
            {
                Content = interno,
                Tag = host.Label,
                FontSize = 11,
                Padding = new Thickness(8, 4, 10, 4),
                IsChecked = false
            };
            ToolTipService.SetToolTip(chip, host.Label + " · " +
                (host.DddList.Length > 0 ? "DDDs " + string.Join(",", host.DddList) : "sem DDDs informados") +
                " · teto " + host.EffectiveCap + " min" + "\nclique para forçar este servidor (clique de novo para voltar ao automático)");

            // VSC-004: o clique alterna (não é radio) — vários servidores podem ser forçados juntos
            chip.Checked += (_, _) => { if (_live) RestartCursors(); };
            chip.Unchecked += (_, _) => { if (_live) RestartCursors(); };
            _fleetChips.Add(chip);
            FleetChips.Children.Add(chip);
        }
    }

    /// <summary>Pinta o ponto de um servidor: verde respondeu, vermelho falhou, cinza ainda não consultado.</summary>
    private void SetDot(string label, bool? ok)
    {
        if (!_dots.TryGetValue(label, out var ponto)) return;
        ponto.Fill = new SolidColorBrush(ok switch
        {
            true => UiKit.Ok,
            false => UiKit.Bad,
            null => UiKit.Unknown
        });
    }

    /// <summary>
    /// Sonda cada servidor (uma requisição HTTP por aparelho, em paralelo) e pinta o ponto de status.
    /// VSC-004: repetida a cada 5 s **com a janela aberta** — exceção consciente ao "sem polling
    /// recorrente" do UI-006; timeout de 3 s por servidor e uma rodada por vez.
    /// </summary>
    private async Task ProbeFleetAsync()
    {
        if (_sondando) return;
        var fleet = VscLog.Fleet();
        if (fleet.Count == 0) return;

        _sondando = true;
        try
        {
            var responderam = 0;
            var tarefas = fleet.Select(async host =>
            {
                bool ok;
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                    var (arquivo, tip) = await VscLog.StateAsync(host, cts.Token);
                    ok = arquivo.Length > 0 && tip > 0;
                }
                catch (Exception ex)
                {
                    ok = false;
                    // a sonda repete a cada 5 s: o log só registra quando o estado MUDA
                    if (!(_ultimoPonto.TryGetValue(host.Label, out var antes) && antes == false))
                        AppPaths.Log("VscLog: sonda de " + host.Label + " falhou — " + ex.Message);
                }

                if (ok) Interlocked.Increment(ref responderam);
                if (_ultimoPonto.TryGetValue(host.Label, out var anterior) && anterior == ok) return;
                _ultimoPonto[host.Label] = ok;
                DispatcherQueue.TryEnqueue(() => SetDot(host.Label, ok));
            });

            await Task.WhenAll(tarefas);
            // HOME-004: o mesmo resultado alimenta o dot do vsc-log no Início
            VscLog.PublicarDisponibilidade(responderam, fleet.Count);
        }
        finally { _sondando = false; }
    }

    /// <summary>VSC-004: a sonda de comunicação roda a cada 5 s enquanto o painel está na tela.</summary>
    private void IniciarSondaPeriodica()
    {
        _sondaTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _sondaTimer.Tick -= OnSondaTick;
        _sondaTimer.Tick += OnSondaTick;
        _sondaTimer.Start();
        _ = ProbeFleetAsync();
    }

    private void PararSondaPeriodica() => _sondaTimer?.Stop();

    private void OnSondaTick(object? sender, object e)
    {
        if (!Visible) return;
        _ = ProbeFleetAsync();
    }

    /// <summary>Quem consultar: pelo DDD (padrão) ou a escolha manual dos chips.</summary>
    private (List<VscLog.Host> Hosts, string Note) ResolveTargets(string number)
    {
        var fleet = VscLog.Fleet();
        var manuais = _fleetChips.Where(c => c.IsChecked == true).Select(c => (string)c.Tag!).ToList();

        if (manuais.Count > 0)
        {
            var alvos = fleet.Where(h => manuais.Contains(h.Label, StringComparer.OrdinalIgnoreCase)).ToList();
            return (alvos, alvos.Count == fleet.Count
                ? "todos os aparelhos (manual)"
                : "manual: " + string.Join(" + ", alvos.Select(h => h.Label)));
        }

        var rota = VscLog.RouteByDdd(number, fleet);
        return (rota.Hosts, rota.Note);
    }

    /// <summary>VSCs marcados agora (nenhum marcado = todos, o estado do chip "todas").</summary>
    private List<VscLog.Host> SelectedFleet()
    {
        var fleet = VscLog.Fleet();
        var marcados = _fleetChips.Where(c => c.IsChecked == true)
            .Select(c => (string)c.Tag!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return marcados.Count == 0
            ? fleet
            : fleet.Where(h => marcados.Contains(h.Label)).ToList();
    }

    private void ShowNoFleetMessage()
    {
        SubtitleText.Text = VscLog.Fleet().Count > 0
            ? "Diagnóstico de tentativa de ligação no log do VSC."
            : "Frota do VSC não configurada — informe os servidores em Configurações → VSC Log Monitor.";
    }

    /// <summary>
    /// A lista de servidores foi gravada na tela de Configurações: remonta os chips e, se a escuta
    /// estiver ligada, reinicia os cursores com a frota nova. Sem fechar e reabrir o painel.
    /// </summary>
    public void RebuildFleet()
    {
        BuildFleetChips();
        ShowNoFleetMessage();
        if (_live) RestartCursors();
        SetStatus($"servidores atualizados · {VscLog.Fleet().Count} aparelho(s)");
        _ = ProbeFleetAsync();
    }

    // ------------------------------------------------------------------ janela

    /// <summary>Mostra o painel. <paramref name="query"/> dispara a consulta; <paramref name="activate"/> rouba o foco.</summary>
    public void ShowPanel(string? number = null, int minutes = 0, bool query = false, bool activate = true,
        bool live = false, int liveRewind = 0)
    {
        if (!string.IsNullOrWhiteSpace(number)) NumberBox.Text = number.Trim();

        if (minutes > 0)
        {
            // janela pedida por quem chamou (ex.: --vsc <numero> --minutes 30)
            for (var i = 0; i < WindowBox.Items.Count; i++)
                if (WindowBox.Items[i] is ComboBoxItem item && item.Tag is string tag &&
                    int.TryParse(tag, out var value) && value == minutes)
                {
                    WindowBox.SelectedIndex = i;
                    break;
                }
        }

        _pendingQuery = query;
        _pendingActivate = activate;
        _pendingLive = live;
        _pendingRewind = liveRewind;

        // BUG-001: a janela criada NESTE mesmo ciclo (caso da busca rápida) ainda não tem HWND — mover
        // ou mostrar ali lançava NullReferenceException e o painel não abria. Se o HWND já existe,
        // apresenta agora; se não, apresenta no próximo ciclo da fila, quando o Windows já criou a janela.
        if (WindowReady())
        {
            PresentPanel();
            return;
        }

        AppPaths.Log("VscLog.ShowPanel: janela sem HWND neste ciclo — apresentando no próximo");
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            try { PresentPanel(); }
            catch (Exception ex) { AppPaths.Log("VscLog.ShowPanel (adiado): " + ex); }
        });
    }

    /// <summary>HWND já existe? Criar a janela e mexer nela no mesmo ciclo não funciona no WinUI 3.</summary>
    private bool WindowReady()
    {
        try
        {
            if (AppWindow is null) return false;
            return UiKit.Hwnd(this) != IntPtr.Zero;
        }
        catch (Exception ex)
        {
            AppPaths.Log("VscLog.WindowReady: " + ex.GetType().Name + " — " + ex.Message);
            return false;
        }
    }

    /// <summary>Coloca na tela e aplica o estado pedido em <see cref="ShowPanel"/>.</summary>
    private void PresentPanel()
    {
        PlaceWindow();
        AppWindow.Show();
        // Redimensiona DEPOIS do Show: com a janela já visível o WM_SIZE chega à composição e a
        // superfície nasce no tamanho certo. Antes disso o último trecho (o rodapé) saía sem pintura.
        PlaceWindow();

        // durante teste automatizado o painel abre SEM foco: a janela de quem trabalha não pode pular
        if (_pendingActivate)
        {
            Activate();
            UiKit.ForceForeground(this);
            NumberBox.Focus(FocusState.Programmatic);
        }

        // VSC-004: os pontos de status valem desde a abertura e são renovados a cada 5 s
        IniciarSondaPeriodica();

        if (_pendingQuery)
        {
            _pendingQuery = false;
            AppPaths.Log($"VscLog: consulta automática para «{NumberBox.Text}»");
            _ = QueryAsync();
        }

        // "--vsc-live": a escuta começa já ligada (flag de estado, sem clique). Com liveRewind > 0
        // o cursor volta atrás em bytes — é assim que se prova a escuta com histórico recente.
        if (_pendingLive)
        {
            _pendingLive = false;
            _liveRewind = _pendingRewind > 0 ? _pendingRewind : VscLog.Chunk;
            ListenToggle.IsChecked = true;
        }

        _pendingActivate = true;      // próxima abertura volta ao padrão (o chamador decide de novo)

        AppPaths.Log($"VscLog: painel apresentado hwnd={UiKit.HwndSafe(this)} visivel={Visible} " +
                     $"pos={AppWindow.Position.X},{AppWindow.Position.Y} size={AppWindow.Size.Width}x{AppWindow.Size.Height}");
    }

    public void HidePanel()
    {
        StopListening(keepStatus: false);
        PararSondaPeriodica();
        _cts?.Cancel();
        try { AppWindow.Hide(); } catch (Exception ex) { AppPaths.Log("VscLog.HidePanel: " + ex.Message); }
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
        RenderDetail();     // os cartões são montados em código: refaz no tema novo
    }

    private void PlaceWindow()
    {
        try
        {
            var scale = UiKit.Scale(this);
            var (left, top, right, bottom) = UiKit.WorkAreaAtCursor();
            var w = (int)Math.Round(WidthDip * scale);
            // a janela tem de caber na área útil: nesta máquina (1366×728) o tamanho cheio ficava
            // 11 px mais alto que a tela e o rodapé nascia fora
            var h = Math.Min((int)Math.Round(HeightDip * scale), (bottom - top) - (int)Math.Round(48 * scale));
            var x = left + Math.Max(0, (right - left - w) / 2);
            var y = top + Math.Max(0, (bottom - top - h) / 2);

            // modo de teste: janela em (-32000,-32000) — PrintWindow captura mesmo fora da tela e
            // ninguém vê nada (skill desktop-ui-verification, "captura de janela fora da tela")
            if (AppPaths.ModoDeTeste && !AppPaths.ModoDeTesteNaTela) { x = -32000; y = -32000; }

            // MoveAndResize conta a moldura/título; o painel precisa do CLIENTE com esse tamanho,
            // senão o rodapé nasce fora da área visível (medido: 700 pedidos → 661 de cliente).
            AppWindow.Move(new PointInt32(x, y));
            AppWindow.ResizeClient(new SizeInt32(w, h));
        }
        catch (Exception ex) { AppPaths.Log("VscLog.PlaceWindow: " + ex.Message); }
    }

    // ------------------------------------------------------------------ consulta retroativa

    private int SelectedMinutes()
    {
        if (WindowBox.SelectedItem is ComboBoxItem item && item.Tag is string tag && int.TryParse(tag, out var m))
            return m;
        return 15;
    }

    private async Task QueryAsync()
    {
        if (_busy) return;

        var number = (NumberBox.Text ?? "").Trim();
        var problem = FieldValidation.Check(new Models.ToolInput { Label = "Número", Type = "phone" }, number);
        if (problem is not null) { SetStatus(problem); return; }

        var (fleet, rota) = ResolveTargets(number);
        if (fleet.Count == 0) { SetStatus("Frota do VSC não configurada."); return; }
        _routeNote = rota;

        _busy = true;
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        QueryButton.IsEnabled = false;
        var previsto = fleet.Min(h => Math.Min(SelectedMinutes(), h.EffectiveCap));
        var tetoCortou = fleet.Any(h => h.EffectiveCap < SelectedMinutes());
        SetStatus($"{rota} · consultando · janela {previsto} min" +
                  (tetoCortou ? " (teto do aparelho)" : "") + "…");

        try
        {
            var origem = (OriginBox.Text ?? "").Trim();
            var minutes = SelectedMinutes();

            // VSC-006: a sonda do proxy sai junto com a leitura do log — UDP com timeout curto, então
            // não atrasa a lista. Só roda quando o analista pede uma consulta (decisão de produto);
            // a escuta não sonda, para não bater no SBC a cada ciclo.
            var proxyTask = Task.WhenAll(fleet.Select(h => SipProbe.CheckAsync(h.Label, h.Proxy, 1500, ct)));

            var scans = await Task.WhenAll(fleet.Select(h =>
                VscLog.ScanAsync(h, number, origem.Length > 0 ? origem : null, minutes, ct))).ConfigureAwait(true);

            if (ct.IsCancellationRequested) return;

            _rows.Clear();
            _selected = null;

            var found = 0;
            var problems = new List<string>();
            var lines = 0;
            var relogios = new List<string>();

            foreach (var scan in scans)
            {
                SetDot(scan.Host.Label, scan.Ok);
                if (!scan.Ok) { problems.Add(scan.Error ?? "falha"); continue; }
                lines += scan.Lines;

                // o aviso de relógio é POR APARELHO: um VSC pode estar horas fora do horário local e
                // outro não. Antes o primeiro sem desvio deixava o campo vazio e o segundo escrevia o
                // dele como se fosse o único — o texto aparecia sem dizer de quem era.
                var desvio = VscLog.HumanOffset(scan.ClockOffsetSeconds);
                if (desvio.Length > 0) relogios.Add($"{desvio} ({scan.Host.Label})");

                foreach (var session in scan.Sessions)
                {
                    _rows.Add(new VscSessionRow(session, isNew: false));
                    found++;
                }
            }

            FileText.Text = DescribeFiles(scans) +
                            (relogios.Count > 0 ? " · " + string.Join(" · ", relogios) : "");

            // VSC-006: o estado do proxy entra no cabeçalho junto do estado do log. Falha da sonda não
            // pode derrubar a consulta — se ela explodir, a linha simplesmente não aparece.
            try { _proxies = (await proxyTask.ConfigureAwait(true)).ToList(); }
            catch (Exception ex)
            {
                AppPaths.Log("VscLog proxy: " + ex.Message);
                _proxies = new List<ProxyCheck>();
            }
            ShowProxyState();

            // janela efetiva: o teto de cada aparelho pode ser diferente (R8 — custo, não limitação técnica)
            var janelas = scans.Where(s => s.Ok).Select(s => s.MinutesUsed).Distinct().OrderBy(x => x).ToList();
            var janelaTexto = janelas.Count == 0
                ? $"{minutes} min"
                : janelas.Count == 1 ? $"{janelas[0]} min" : string.Join("/", janelas) + " min";
            var cortado = scans.Any(s => s.Ok && s.Capped);
            var nota = cortado ? " (teto do aparelho)" : "";

            if (_rows.Count > 0)
            {
                SessionList.SelectedIndex = 0;
                EmptyListText.Visibility = Visibility.Collapsed;
                // falha de um VSC não pode sumir quando outro respondeu: a linha de estado diz quais
                var falhas = problems.Count > 0 ? " · " + string.Join(" · ", problems) : "";
                SetStatus($"{rota} · {found} tentativa(s) · {lines:N0} linhas · janela {janelaTexto}{nota}{falhas}");
            }
            else
            {
                EmptyListText.Text = problems.Count > 0
                    ? string.Join("\n", problems)
                    : $"Nenhuma tentativa com «{number}» nos últimos {janelaTexto}{nota} ({rota}). " +
                      (rota.StartsWith("DDD", StringComparison.Ordinal)
                          ? "Procurei só no aparelho da região — use «todos» para procurar nos outros."
                          : "Se a ligação foi agora, use Escutar.");
                EmptyListText.Visibility = Visibility.Visible;
                SetStatus(problems.Count > 0
                    ? string.Join(" · ", problems)
                    : $"{rota} · nada encontrado em {janelaTexto}{nota} · {lines:N0} linhas");
            }

            RenderDetail();
        }
        catch (OperationCanceledException) { SetStatus("consulta cancelada"); }
        catch (Exception ex)
        {
            AppPaths.Log("VscLog.QueryAsync: " + ex);
            SetStatus("falha na consulta: " + ex.Message);
        }
        finally
        {
            _busy = false;
            QueryButton.IsEnabled = true;
        }
    }

    private static string DescribeFiles(IEnumerable<VscLog.ScanResult> scans) =>
        string.Join(" · ", scans.Where(s => s.LogFile.Length > 0)
            .Select(s => s.LogFile)
            .Distinct());

    // ------------------------------------------------------------------ escuta ao vivo

    private void StartListening()
    {
        if (_live) return;

        var number = (NumberBox.Text ?? "").Trim();
        var terms = VscLog.Terms(number, (OriginBox.Text ?? "").Trim());
        if (terms.Count == 0)
        {
            ListenToggle.IsChecked = false;
            SetStatus("informe o número (ou a origem) para escutar");
            return;
        }

        // VSC-004: escutar mira SÓ o servidor do DDD do número — marca o chip dele (com DDD fora do
        // mapa, RouteByDdd devolve a frota inteira e os chips ficam como estão)
        var rota = VscLog.RouteByDdd(number, VscLog.Fleet());
        if (rota.Ddd is not null)
        {
            var donos = rota.Hosts.Select(h => h.Label).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var chip in _fleetChips)
                chip.IsChecked = donos.Contains((string)chip.Tag!);
        }

        var fleet = SelectedFleet();
        if (fleet.Count == 0) { ListenToggle.IsChecked = false; SetStatus("Frota do VSC não configurada."); return; }

        RestartCursors();
        _live = true;
        _escutaDesde = DateTime.Now;   // VSC-005: o teto conta desta sessão de escuta
        _timer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick -= OnTick;
        _timer.Tick += OnTick;
        _timer.Start();

        LiveDot.Fill = new SolidColorBrush(UiKit.Ok);
        SetStatus($"escutando {string.Join(" + ", fleet.Select(h => h.Label))} pelo número {number}…");
        AppPaths.Log($"VscLog: escuta iniciada ({string.Join(",", fleet.Select(h => h.Label))}) para {number} ({rota.Note})");
    }

    /// <summary>
    /// VSC-005: a sessão de "Escutar" completou o teto. Desliga a escuta (o Unchecked do ToggleButton
    /// passa por StopListening), registra no log e avisa. Reiniciar é só ligar de novo.
    /// </summary>
    private void EncerrarEscutaPorTeto(double horas)
    {
        var texto = horas >= 1
            ? (horas == Math.Floor(horas) ? $"{horas:0} h" : $"{horas:0.#} h")
            : $"{Math.Round(horas * 60):0} min";
        AppPaths.Log($"VscLog: escuta encerrada pelo teto de {texto}");
        try { ToastController.ShowMessage("Escuta encerrada", $"Limite de {texto} atingido", "VSC Log Monitor"); }
        catch (Exception ex) { AppPaths.Log("VscLog.EncerrarEscutaPorTeto (aviso): " + ex.Message); }
        SetStatus($"escuta encerrada pelo teto de {texto}");
        ListenToggle.IsChecked = false;
        if (_live) StopListening(keepStatus: true);
    }

    private void RestartCursors()
    {
        _cursors.Clear();
        var (alvos, _) = ResolveTargets(NumberBox.Text ?? "");
        foreach (var host in alvos) _cursors.Add(new VscLiveCursor(host, _liveRewind));
    }

    private void StopListening(bool keepStatus)
    {
        if (!_live && _timer is null) return;
        _live = false;
        _timer?.Stop();
        LiveDot.Fill = new SolidColorBrush(UiKit.Unknown);
        if (ListenToggle.IsChecked == true)
        {
            ListenToggle.IsChecked = false;
            return;    // o Unchecked chama de novo com keepStatus
        }
        if (!keepStatus) SetStatus("escuta parada");
        else SetStatus(_rows.Count > 0 ? $"escuta parada · {_rows.Count} tentativa(s) na lista" : "escuta parada");
    }

    private async void OnTick(object? sender, object e)
    {
        if (_busy || !_live || _cursors.Count == 0) return;

        // VSC-005: teto da sessão de "Escutar" (padrão 2 h, configurável em VscListenMaxHours; 0 = sem teto)
        var teto = SettingsService.Current.VscListenMaxHours;
        if (teto > 0 && DateTime.Now - _escutaDesde >= TimeSpan.FromHours(teto))
        {
            EncerrarEscutaPorTeto(teto);
            return;
        }

        var terms = VscLog.Terms((NumberBox.Text ?? "").Trim(), (OriginBox.Text ?? "").Trim());
        if (terms.Count == 0) return;

        _busy = true;
        try
        {
            _cts ??= new CancellationTokenSource();
            var ct = _cts.Token;

            var added = 0;
            foreach (var cursor in _cursors.ToList())
            {
                if (cursor.SkipUntil > DateTime.Now) continue;
                try { added += await cursor.PollAsync(ct); }
                catch (OperationCanceledException) { throw; }
                catch (VscException ex)
                {
                    cursor.SkipUntil = DateTime.Now.AddSeconds(60);
                    SetStatus(ex.Message + " — tentando de novo em 1 min");
                    AppPaths.Log($"VscLog: escuta pulando {cursor.Host.Label} por 1 min — {ex.Message}");
                }
            }

            if (added == 0) return;

            // remonta a lista preservando a seleção atual e o que já estava marcado como novo
            var seen = _rows.Select(r => r.Session.Id).ToHashSet(StringComparer.Ordinal);
            var novos = 0;

            foreach (var cursor in _cursors.ToList())
            {
                foreach (var session in VscLog.Group(cursor.Buffer.ToList(), terms, cursor.Host.Label))
                {
                    if (seen.Contains(session.Id)) continue;
                    _rows.Insert(0, new VscSessionRow(session, isNew: true));
                    novos++;
                }
            }

            if (novos == 0) return;

            EmptyListText.Visibility = Visibility.Collapsed;
            if (SessionList.SelectedItem is null) SessionList.SelectedIndex = 0;
            SetStatus($"escutando · {novos} tentativa(s) nova(s) · {_rows.Count} na lista");
            AppPaths.Log($"VscLog: escuta capturou {novos} sessão(ões)");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            AppPaths.Log("VscLog.OnTick: " + ex);
            SetStatus("falha na escuta: " + ex.Message);
        }
        finally
        {
            _busy = false;
        }
    }

    // ------------------------------------------------------------------ detalhe

    private void RenderDetail()
    {
        var row = SessionList.SelectedItem as VscSessionRow;
        if (row is null)
        {
            DetailBody.Visibility = Visibility.Collapsed;
            DetailEmptyText.Visibility = Visibility.Visible;
            _selected = null;
            return;
        }

        _selected = row.Session;
        var session = row.Session;

        DetailEmptyText.Visibility = Visibility.Collapsed;
        DetailBody.Visibility = Visibility.Visible;

        var fromTo = session.FromTo();
        OriginText.Text = fromTo is null
            ? "—"
            : $"{fromTo.Value.OriginNumber} ({fromTo.Value.OriginIp})";
        RequestText.Text = fromTo?.Requested ?? session.Id;

        var (_, portDb, portValue, portReturn) = session.Info();
        var portability = portDb is null
            ? "nenhuma"
            : (portReturn.Count > 0 ? string.Join(", ", portReturn) : "sem retorno") +
              (portValue is null ? "" : $" (consulta {portValue})");

        // VSC-009: saiu o contador "N Rotas, x linhas" — a lista de rotas é a própria resposta
        FactsText.Text = $"portabilidade: {portability} · {session.Records.Count} linhas de log · sessão em {session.Vsc}";

        var attempts = session.Attempts();
        var cause = session.Cause().Code;
        RoutesList.ItemsSource = attempts.Select((r, i) => new VscRouteRow(i + 1, r, cause)).ToList();

        var media = session.Media();
        if (media.Ports is not null)
        {
            var events = media.Events.Count > 0 ? string.Join(" · ", media.Events) : "sem evento";
            MediaText.Text = $"mídia: portas {media.Ports} ({events})" +
                             (media.Relay is null ? "" : $" · relay {media.Relay}");
            MediaText.Visibility = Visibility.Visible;
        }
        else
        {
            MediaText.Visibility = Visibility.Collapsed;
        }

        var cdr = session.Cdr();
        var disc = session.Disconnect();
        CdrText.Text = cdr is not null
            ? $"CDR {cdr.Value.Id} · {cdr.Value.Duration}s · disconnect {cdr.Value.Disconnect} " +
              $"({VscSip.DisconnectMeaning(cdr.Value.Disconnect, cdr.Value.Text)})"
            : disc is not null
                ? $"sem CDR · disconnect {disc.Value.Code} " +
                  $"({VscSip.DisconnectMeaning(disc.Value.Code, disc.Value.Text)})"
                : "sem CDR nesta janela";

        var (verdict, tone) = session.Verdict();
        VerdictText.Text = verdict;
        VerdictText.Foreground = new SolidColorBrush(tone switch
        {
            "ok" => UiKit.Ok,
            "bad" => UiKit.Bad,
            _ => UiKit.Warn
        });

        RawText.Text = session.RawText();
        RawButton.Content = RawBorder.Visibility == Visibility.Visible
            ? "ocultar linhas cruas"
            : $"ver {session.Records.Count} linhas cruas";
        CopiedText.Visibility = Visibility.Collapsed;
    }

    private void ToggleRaw()
    {
        var show = RawBorder.Visibility != Visibility.Visible;
        RawBorder.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        RawButton.Content = show
            ? "ocultar linhas cruas"
            : _selected is null ? "ver linhas cruas" : $"ver {_selected.Records.Count} linhas cruas";
    }

    /// <summary>Recorte pronto para o ticket: cabeçalho, proxy da região, rotas, mídia, CDR e veredito.</summary>
    private void CopyEvidence()
    {
        if (_selected is null) return;
        var session = _selected;
        var text = VscLog.Evidence(session, ProxyEvidenceFor(session.Vsc));
        if (ClipboardService.SetText(text))
        {
            CopiedText.Visibility = Visibility.Visible;
            AppPaths.Log($"VscLog: evidência copiada ({session.Id}, {text.Length} caracteres)");
        }
        else
        {
            SetStatus("não consegui copiar para a área de transferência");
        }
    }

    // ------------------------------------------------------------------ utilidades

    /// <summary>
    /// Desenha o estado do proxy no cabeçalho (VSC-006): uma frase por aparelho da rota, com a cor do
    /// pior estado — a leitura é "posso confiar neste tronco agora?". Sem proxy configurado a linha
    /// aparece em tom neutro, dizendo que falta configuração em vez de inventar um estado.
    /// </summary>
    private void ShowProxyState()
    {
        if (_proxies.Count == 0) { ProxyText.Visibility = Visibility.Collapsed; return; }

        ProxyText.Text = string.Join(" · ", _proxies.Select(p => p.HeaderText));
        ProxyText.Visibility = Visibility.Visible;

        var configurados = _proxies.Where(p => p.Configured).ToList();
        var cor = configurados.Count == 0 ? UiKit.Unknown
                : configurados.All(p => p.State == ProxyState.Ok) ? UiKit.Ok
                : configurados.Any(p => p.State == ProxyState.Down) ? UiKit.Bad
                : UiKit.Warn;
        ProxyText.Foreground = new SolidColorBrush(cor);

        // o log é a testemunha da tela nas verificações sem foco (a captura por PrintWindow pode sair
        // branca em 125%): aqui fica o texto exato que o cabeçalho mostra e a cor aplicada.
        AppPaths.Log($"VscLog proxy: «{ProxyText.Text}» cor={cor} " +
                     string.Join(" | ", _proxies.Select(p => $"{p.Label}={p.State}" +
                         (p.Ip.Length > 0 ? $" ip={p.Ip}" : ""))));
    }

    /// <summary>Linha de proxy do aparelho que atendeu a sessão, para o recorte do ticket.</summary>
    private string? ProxyEvidenceFor(string vscLabel) =>
        _proxies.FirstOrDefault(p => p.Configured &&
                                     string.Equals(p.Label, vscLabel, StringComparison.OrdinalIgnoreCase))
                ?.EvidenceLine;

    private void SetStatus(string text) => StatusText.Text = text;
}

/// <summary>Instância única do painel do VSC (busca, card da ferramenta, atalho e bandeja).</summary>
public static class VscLogController
{
    private static VscLogWindow? _panel;
    private static bool _closed;

    public static void Rebuild()
    {
        if (_panel is null) return;
        var visivel = _panel.Visible;
        try { _panel.HidePanel(); } catch { }
        _panel = null;
        _closed = false;
        if (visivel) Open();
    }

    public static void Open(string? number = null, bool query = false, bool activate = true, int minutes = 0,
        bool live = false, int liveRewind = 0)
    {
        try
        {
            AppPaths.Log($"VscLogController.Open: cria={_panel is null || _closed} fechado={_closed} " +
                         $"hwnd={(_panel is null ? IntPtr.Zero : UiKit.HwndSafe(_panel))}");

            // BUG-001: se o usuário fechou o painel pelo X, a instância antiga está morta — reusa-la dava
            // NullReferenceException em toda abertura seguinte. Fecha o ciclo e cria outra janela.
            if (_panel is null || _closed)
            {
                _panel = new VscLogWindow();
                _closed = false;
                _panel.Closed += (_, _) =>
                {
                    _closed = true;
                    AppPaths.Log("VscLog: painel fechado pelo usuário — próxima abertura cria janela nova");
                };
            }

            _panel.ShowPanel(number, minutes, query, activate, live, liveRewind);
        }
        catch (Exception ex) { AppPaths.Log("VscLogController.Open: " + ex); }
    }

    public static void HideAll()
    {
        try { _panel?.HidePanel(); } catch { }
    }

    public static void ApplyTheme()
    {
        try { _panel?.ApplyThemeNow(); } catch (Exception ex) { AppPaths.Log("VscLog.ApplyTheme: " + ex.Message); }
    }

    /// <summary>A lista de servidores mudou: o painel aberto remonta os chips.</summary>
    public static void ReloadFleet()
    {
        try { _panel?.RebuildFleet(); } catch (Exception ex) { AppPaths.Log("VscLog.ReloadFleet: " + ex.Message); }
    }
}
