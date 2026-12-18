using System.Collections.ObjectModel;
using AnalistaHub.Models;
using AnalistaHub.Services;
using AnalistaHub.Views;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.System;
using Windows.UI.Core;

namespace AnalistaHub;

public sealed class NavItem
{
    public string Title { get; init; } = "";
    /// <summary>CFG-008: estado do toggle do menu lateral (true = ferramenta ligada).</summary>
    public bool Ativa { get; set; } = true;
    /// <summary>CFG-008: so item de ferramenta ganha o toggle; Inicio e Configuracoes nao.</summary>
    public Visibility ToggleVisibility => ToolId is null ? Visibility.Collapsed : Visibility.Visible;
    /// <summary>HOME-003: só item de ferramenta ganha a alça de arrasto (⋮⋮); Início e Configurações são fixos.</summary>
    public Visibility HandleVisibility => ToolId is null ? Visibility.Collapsed : Visibility.Visible;
    public string Glyph { get; init; } = "\uE8A7";
    /// <summary>Ícone já resolvido (glifo do sistema ou arquivo .ico/.png da ferramenta).</summary>
    public FrameworkElement? IconVisual { get; init; }
    public string? ToolId { get; init; }
    public string Kind { get; init; } = "tool";
}

public sealed partial class MainWindow : Window
{
    private Action<bool>? _armHotkeyCapture;
    private Action? _validateCurrentTool;
    private Action? _runUpdateCheck;
    /// <summary>Assinatura viva do UpdateFlow na tela de Configurações (a página é reconstruída).</summary>
    private Action<UpdateState>? _updateFlowHandler;
    /// <summary>
    /// UPD-009: ligado enquanto o próprio código devolve o combo de canal ao valor válido — a troca
    /// programática não é uma escolha do usuário e não pode reentrar no handler.
    /// </summary>
    private bool _repintandoCanal;
    /// <summary>
    /// UPD-009: gesto de troca de canal da página de Configurações montada. Existe para o modo de
    /// teste (`--switch-branch`) acionar o MESMO caminho do usuário, sem clique sintético.
    /// </summary>
    private Action<string>? _trocarCanal;
    /// <summary>
    /// HOME-001: campo e ação "Buscar" de cada card da página Início. Existe para o diagnóstico
    /// `--home-buscar` acionar o MESMO caminho do usuário, sem clique sintético.
    /// </summary>
    private readonly Dictionary<string, (TextBox Entrada, Button Buscar, Action Disparar)> _homeCampos =
        new(StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// HOME-004: referência viva da bolinha de cada card do Início, para repintar sem remontar a
    /// página (o estado da frota do VSC chega por <see cref="ToolStatusService.Changed"/>).
    /// </summary>
    private readonly Dictionary<string, (Models.ToolManifest Tool, TextBlock Alvo, Button Botao, TextBlock Motivo)> _homeStatus =
        new(StringComparer.OrdinalIgnoreCase);
    /// <summary>HOME-004: sonda a frota do VSC a cada 60 s enquanto a página Início está aberta.</summary>
    private DispatcherTimer? _homeTimer;
    /// <summary>
    /// CFG-007: áreas da página da ferramenta que podem ser destacadas (título do bloco ou rótulo de
    /// campo → elemento). A página é montada em código a cada navegação, então o mapa é refeito no
    /// mesmo gesto.
    /// </summary>
    private readonly Dictionary<string, FrameworkElement> _areas = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Área que o próximo desenho da página deve destacar (redirect do CFG-007).</summary>
    private string? _destaquePendente;
    private bool _nudging;

    // UI-004 (2.3): tamanho ÚNICO em DIP (1120×760), que o Windows converte para pixels conforme a
    // escala do monitor (125 % ⇒ 1400×950). Fixar elimina o reflow a cada arrasto — e o defeito de
    // área não pintada que ele provocava. O retângulo real é guardado depois que o DPI assenta e um
    // vigia de 300 ms o restaura (maximizar por Win+↑ não passa pelo presenter).
    private const int FixedWidthDip = 1120;
    private const int FixedHeightDip = 760;
    private Native.RECT _rectFixo;
    private double _escalaFixa = 1.0;
    private bool _travado;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _vigia;

    public MainWindow()
    {
        InitializeComponent();
        Title = "Analista Hub";
        AppWindow.Resize(new SizeInt32(FixedWidthDip, FixedHeightDip));
        CenterOnScreen();
        UiKit.ApplyChrome(this, round: false);

        // Fechar no X destrói a janela nesta versão do WinAppSDK (AppWindow.Closing não é acionado
        // nem cancelável). O app continua vivo pela janela oculta da bandeja, e qualquer ação de
        // "abrir" recria a janela na hora — ver App.EnsureMainWindow.
        Closed += (_, _) => AppPaths.Log("janela principal fechada — app segue na bandeja, abrir recria");

        // O empurrão de re-render NÃO roda aqui: mexer no tamanho de uma janela que ainda não foi
        // mostrada deixa a ilha XAML sem conteúdo (janela branca). Só depois de Show + Activate.
        Activated += OnFirstActivated;
        // UI-006: fallback de disparo — ao focar a janela reconfere a cor de destaque (Apply é
        // idempotente e não toca em nada quando a cor não mudou). Nunca em timer.
        Activated += (_, _) => AccentTheme.Apply("foco");

        UiKit.ApplyTheme(RootGrid);

        // Ajuste do dono (15/12/2026): o toggle do menu lateral fica 40% menor (escala 0.6). A
        // escala é aplicada aqui, no container do item — declarar <ScaleTransform> dentro do
        // DataTemplate derrubou o carregamento da janela (tela branca).
        NavList.ContainerContentChanging += (_, e) =>
        {
            if (e.InRecycleQueue || e.Item is not NavItem) return;
            if (e.ItemContainer?.ContentTemplateRoot is not Grid raiz) return;
            foreach (var filho in raiz.Children)
            {
                if (filho is not ToggleSwitch sw) continue;
                sw.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
                // Ajuste final do dono (15/12): escala 0.47 (47% do tamanho padrao do controle).
                sw.RenderTransform = new ScaleTransform { ScaleX = 0.47, ScaleY = 0.47 };
                break;
            }
        };

        var icon = AppPaths.IconFile;
        if (File.Exists(icon))
        {
            try { AppWindow.SetIcon(icon); } catch { }
        }

        RebuildNav();
        UpdateHotkeyHint();

        // HOME-004: o dot do vsc-log no Início muda quando a sonda da frota muda o estado
        ToolStatusService.Changed += id => DispatcherQueue.TryEnqueue(() => RepintarStatusHome(id));
    }

    /// <summary>
    /// Primeira ativação: aqui o HWND já existe. Desliga o fechamento pelo usuário e força o repaint
    /// inicial (sem isso a primeira janela também pode sair parcialmente em branco).
    /// </summary>
    private void OnFirstActivated(object sender, Microsoft.UI.Xaml.WindowActivatedEventArgs args)
    {
        Activated -= OnFirstActivated;
        DisableUserClose();
        LockWindowSize();
        ScheduleRenderKick();
    }

    /// <summary>
    /// Tira o menu de sistema da janela (WS_SYSMENU). Efeito: some o botão X do título e o Alt+F4
    /// deixa de fechar — e fechar a janela é justamente o que faz o WinUI derrubar a composição e
    /// as janelas seguintes abrirem em branco. Sair é pelo menu do ícone → "Fechar aplicativo".
    /// </summary>
    private void DisableUserClose()
    {
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            if (hwnd == IntPtr.Zero) return;

            var style = Native.GetWindowLongPtr(hwnd, Native.GWL_STYLE).ToInt64();
            if ((style & Native.WS_SYSMENU) == 0)
            {
                AppPaths.Log("janela principal: já sem menu de sistema");
                return;
            }

            Native.SetWindowLongPtr(hwnd, Native.GWL_STYLE, (IntPtr)(style & ~Native.WS_SYSMENU));
            Native.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_FRAMECHANGED);
            AppPaths.Log("janela principal: menu de sistema removido (sem X, sem Alt+F4) — sair pelo menu do ícone");
        }
        catch (Exception ex) { AppPaths.Log("disable close: " + ex.Message); }
    }
    /// <summary>
    /// Força o conteúdo a repintar: empurrão de 1 px (gera WM_SIZE) + UpdateLayout. Cura a janela
    /// que abre parcialmente em branco e só carrega quando o usuário mexe nela.
    /// </summary>
    public void NudgeRender()
    {
        if (_nudging) return;
        _nudging = true;
        try
        {
            var size = AppWindow.Size;
            var pos = AppWindow.Position;
            if (size.Width <= 2 || size.Height <= 2) return;

            Content?.UpdateLayout();

            AppWindow.MoveAndResize(new RectInt32(pos.X, pos.Y, size.Width - 1, size.Height));
            AppWindow.MoveAndResize(new RectInt32(pos.X, pos.Y, size.Width, size.Height));

            Content?.UpdateLayout();
            AppPaths.Log($"re-render: janela {size.Width}x{size.Height} em ({pos.X},{pos.Y}) escala {UiKit.Scale(this) * 100:0}%");
        }
        catch (Exception ex) { AppPaths.Log("re-render: " + ex.Message); }
        finally { _nudging = false; }
    }

    /// <summary>Agenda o empurrão para depois que a janela aparecer e o DPI já tiver assentado.</summary>
    public void ScheduleRenderKick()
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(120);
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            NudgeRender();
            FixarTamanhoAtual();
            IniciarVigia();
        };
        timer.Start();
    }

    /// <summary>
    /// Guarda o retângulo REAL depois que o DPI assentou. É esse retângulo (não um valor em DIP) que
    /// o vigia restaura: maximizar por WM_SYSCOMMAND não passa pelo presenter nem pelo
    /// AppWindow.Changed, então a única testemunha confiável é o GetWindowRect.
    /// </summary>
    private void FixarTamanhoAtual()
    {
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            if (hwnd == IntPtr.Zero || !Native.GetWindowRect(hwnd, out var r)) return;
            if (r.Right - r.Left <= 0) return;

            _rectFixo = r;
            _escalaFixa = UiKit.Scale(this);
            _travado = true;
            AppPaths.Log($"janela fixa: retângulo {r.Right - r.Left}×{r.Bottom - r.Top} em {r.Left},{r.Top} " +
                         $"(escala {_escalaFixa:0.##})");
        }
        catch (Exception ex) { AppPaths.Log("fixar tamanho: " + ex.Message); }
    }

    private void IniciarVigia()
    {
        try
        {
            if (_vigia is not null) return;
            _vigia = DispatcherQueue.CreateTimer();
            _vigia.Interval = TimeSpan.FromMilliseconds(300);
            _vigia.IsRepeating = true;
            _vigia.Tick += (_, _) => VigiarTamanho();
            _vigia.Start();
        }
        catch (Exception ex) { AppPaths.Log("vigia: " + ex.Message); }
    }

    private void VigiarTamanho()
    {
        try
        {
            if (!_travado || !AppWindow.IsVisible) return;
            if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter
                { State: Microsoft.UI.Windowing.OverlappedPresenterState.Minimized }) return;

            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            if (hwnd == IntPtr.Zero || !Native.GetWindowRect(hwnd, out var r)) return;

            // Mudou de monitor (DPI diferente)? O Windows já ajustou o tamanho; adotar em vez de
            // brigar — e o alvo passa a ser o novo, coerente com a escala do monitor.
            var escala = UiKit.Scale(this);
            if (Math.Abs(escala - _escalaFixa) > 0.01)
            {
                AppPaths.Log($"janela fixa: DPI {_escalaFixa:0.##}→{escala:0.##}; adotando o novo retângulo");
                FixarTamanhoAtual();
                NudgeRender();
                return;
            }

            var largura = r.Right - r.Left;
            var altura = r.Bottom - r.Top;
            var alvoL = _rectFixo.Right - _rectFixo.Left;
            var alvoA = _rectFixo.Bottom - _rectFixo.Top;
            if (Math.Abs(largura - alvoL) <= 4 && Math.Abs(altura - alvoA) <= 4) return;

            AppPaths.Log($"janela fixa: vigia viu {largura}×{altura} (alvo {alvoL}×{alvoA}); restaurando");
            Native.SetWindowPos(hwnd, IntPtr.Zero, _rectFixo.Left, _rectFixo.Top, alvoL, alvoA,
                Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
            NudgeRender();
        }
        catch (Exception ex) { AppPaths.Log("vigia: " + ex.Message); }
    }

    /// <summary>
    /// Tamanho ÚNICO da janela principal (UI-004): 1120×760 px, centrada na área útil do monitor onde
    /// está o cursor e limitada a 94 % dela. Fixar elimina o reflow a cada arrasto — e o defeito de
    /// área não pintada que aparecia ao esticar. Em DPI diferente de 100 % o Windows pode escalar a
    /// janela ao movê-la entre monitores (limitação do WinUI 3 nesta versão); o tamanho em 100 % é o
    /// que o app garante.
    /// </summary>
    private void CenterOnScreen()
    {
        var (left, top, right, bottom) = UiKit.WorkAreaAtCursor();
        var maxWidth = (int)((right - left) * 0.94);
        var maxHeight = (int)((bottom - top) * 0.94);
        var size = AppWindow.Size;

        var width = Math.Min(size.Width, Math.Max(900, maxWidth));
        var height = Math.Min(size.Height, Math.Max(600, maxHeight));

        AppWindow.MoveAndResize(new RectInt32(
            left + Math.Max(0, (right - left - width) / 2),
            top + Math.Max(0, (bottom - top - height) / 2),
            width, height));

        AppPaths.Log($"janela: {size.Width}×{size.Height} → {width}×{height} px " +
                     $"(área útil {right - left}×{bottom - top})");
    }

    /// <summary>
    /// Tira a borda de redimensionamento e o maximizar. O presenter cuida do lado do WinUI; os
    /// estilos clássicos (WS_THICKFRAME/WS_MAXIMIZEBOX) garantem que o Windows não devolva a alça ao
    /// mover a janela para outro monitor ou ao reaplicar estilos.
    /// Subclass em WM_SYSCOMMAND não serve aqui: o WinUI troca o WndProc da janela depois (a mesma
    /// razão pela qual o WM_CLOSE não é cancelável — SPEC §5.3). Maximizar por Win+↑ é revertido pelo
    /// guard de tamanho em <see cref="HookDpiChanges"/>.
    /// </summary>
    private void LockWindowSize()
    {
        try
        {
            if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
            {
                presenter.IsResizable = false;
                presenter.IsMaximizable = false;
            }

            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            if (hwnd == IntPtr.Zero) return;

            var style = Native.GetWindowLongPtr(hwnd, Native.GWL_STYLE).ToInt64();
            var semBorda = style & ~(Native.WS_THICKFRAME | Native.WS_MAXIMIZEBOX);
            if (semBorda == style)
            {
                AppPaths.Log("janela fixa: já sem borda de redimensionamento");
                return;
            }

            Native.SetWindowLongPtr(hwnd, Native.GWL_STYLE, (IntPtr)semBorda);
            Native.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_FRAMECHANGED);
            AppPaths.Log("janela fixa: borda de redimensionamento e maximizar removidos");
        }
        catch (Exception ex) { AppPaths.Log("lock size: " + ex.Message); }
    }

    /// <summary>Diagnóstico: rola a página atual (usado por <c>--scroll-y</c> para provar blocos abaixo da dobra).</summary>
    public void ScrollContentTo(double offset) => ContentScroll.ChangeView(null, offset, null, true);

    public void SetHotkeyWarning(string message)
    {
        HotkeyWarning.Text = message;
        HotkeyWarning.Visibility = Visibility.Visible;
    }

    public void UpdateHotkeyHint()
    {
        HotkeyHint.Text = $"Atalho de ativação: {App.Settings.Hotkey}";
    }

    public void RebuildNav()
    {
        var selected = (NavList.SelectedItem as NavItem)?.Title;
        var items = new List<NavItem>
        {
            new() { Title = "Início", Glyph = "\uE80F", IconVisual = ToolIcons.Material("home", 15), Kind = "home" }
        };
        var desativadas = ToolVisibility.Desativadas();

        // HOME-003: a ordem gravada em config.local.json (hub.tools.ordem) manda no menu lateral;
        // ID desconhecido é ignorado e ferramenta nova entra no fim (na ordem do catálogo).
        var ordem = LocalConfig.GetList("hub.tools.ordem");
        int Posicao(ToolManifest t)
        {
            var i = ordem.FindIndex(id => string.Equals(id, t.Id, StringComparison.OrdinalIgnoreCase));
            return i < 0 ? int.MaxValue : i;
        }

        var ferramentas = App.Catalog.Tools.Select((t, i) => (t, i))
            .OrderBy(x => Posicao(x.t))
            .ThenBy(x => x.i)
            .Select(x => x.t)
            .ToList();

        items.AddRange(ferramentas.Select(t => new NavItem
        {
            Title = t.IsBroken ? $"{t.Name} (com problema)" : t.Name,
            Glyph = t.IconGlyph,
            IconVisual = ToolIcons.Create(t, 20, 15),
            ToolId = t.Id,
            Kind = "tool",
            // CFG-008: o toggle nasce com o estado gravado no config.local.json
            Ativa = !desativadas.Any(d => string.Equals(d, t.Id, StringComparison.OrdinalIgnoreCase))
        }));
        items.Add(new NavItem { Title = "Configurações", Glyph = "\uE713", IconVisual = ToolIcons.Material("settings", 15), Kind = "settings" });

        // O ToggleSwitch dispara Toggled ao receber o IsOn pelo binding: durante a montagem isso
        // nao e escolha do usuario e nao pode gravar nada.
        _montandoNav = true;
        try
        {
            _navItens = new ObservableCollection<NavItem>(items);
            NavList.ItemsSource = _navItens;
            NavList.SelectedItem = _navItens.FirstOrDefault(i => i.Title == selected) ?? _navItens[0];
        }
        finally { _montandoNav = false; }
    }

    // ---- HOME-003: reordenar ferramentas arrastando a alça (⋮⋮) do item do menu ----------------

    private ObservableCollection<NavItem>? _navItens;
    private string? _navArrasteId;
    private uint _navArrastePonteiro;
    private double _navArrasteY0;
    private bool _navArrastando;

    private void OnNavHandlePressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not FrameworkElement alca || alca.Tag is not string toolId || _navItens is null) return;
        _navArrasteId = toolId;
        _navArrastePonteiro = e.Pointer.PointerId;
        _navArrasteY0 = e.GetCurrentPoint(NavList).Position.Y;
        _navArrastando = false;
        alca.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void OnNavHandleMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_navArrasteId is null || _navItens is null || e.Pointer.PointerId != _navArrastePonteiro) return;
        var y = e.GetCurrentPoint(NavList).Position.Y;
        if (!_navArrastando && Math.Abs(y - _navArrasteY0) < 8) return;   // só arrasta depois do limiar
        _navArrastando = true;

        var origem = _navItens.ToList().FindIndex(i => string.Equals(i.ToolId, _navArrasteId, StringComparison.OrdinalIgnoreCase));
        if (origem < 0) return;

        var alvo = origem;
        for (var i = 0; i < _navItens.Count; i++)
        {
            if (_navItens[i].ToolId is null) continue;   // Início e Configurações são fixos
            if (NavList.ContainerFromIndex(i) is not ListViewItem container) continue;
            var topo = container.TransformToVisual(NavList).TransformPoint(new Windows.Foundation.Point(0, 0)).Y;
            if (y > topo + container.ActualHeight / 2) alvo = i;
        }
        if (alvo == origem) return;

        // os itens fixos (Início na 0 e Configurações no fim) nunca são destino
        alvo = Math.Clamp(alvo, 1, _navItens.Count - 2);
        if (alvo == origem) return;
        _navItens.Move(origem, alvo);
        e.Handled = true;
    }

    private void OnNavHandleReleased(object sender, PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement alca && _navArrasteId is not null) alca.ReleasePointerCapture(e.Pointer);
        if (_navArrasteId is null) return;
        if (_navArrastando) GravarOrdemNav();
        _navArrasteId = null;
        _navArrastando = false;
    }

    private void GravarOrdemNav()
    {
        if (_navItens is null) return;
        var ids = _navItens.Where(i => i.ToolId is not null).Select(i => i.ToolId!).ToList();
        LocalConfig.Set("hub.tools.ordem", string.Join(";", ids));
        AppPaths.Log("home: ordem das ferramentas gravada — " + string.Join(",", ids));
    }

    // ---- CFG-008: visibilidade por ferramenta no menu lateral ------------------------------

    private bool _montandoNav;

    /// <summary>
    /// O toggle do menu lateral e o unico lugar que liga/desliga a ferramenta. Desligar descarta o
    /// que ela tiver carregado e a tira da busca rapida, do Inicio e do menu da bandeja; ligar
    /// devolve tudo. A gravacao vai para o config.local.json (ToolVisibility).
    /// </summary>
    private void OnNavVisibilityToggled(object sender, RoutedEventArgs e)
    {
        if (_montandoNav) return;
        if (sender is not ToggleSwitch toggle || toggle.Tag is not string toolId || toolId.Length == 0) return;

        ToolVisibility.Definir(toolId, toggle.IsOn);
        // Redesenha fora do evento do proprio toggle: reconstruir a lista dentro do Toggled
        // destruiria o controle que disparou.
        DispatcherQueue.TryEnqueue(() =>
        {
            RebuildNav();
            RenderSelectedPage();
        });
    }

    /// <summary>O clique no toggle nao pode trocar a selecao do menu (Tapped tratado).</summary>
    private void OnNavToggleTapped(object sender, TappedRoutedEventArgs e) => e.Handled = true;

    /// <summary>"Reativar" sobre o filtro preto da pagina desativada.</summary>
    private void OnReativarToolClick(object sender, RoutedEventArgs e)
    {
        if (NavList.SelectedItem is not NavItem item || item.ToolId is null) return;
        ToolVisibility.Definir(item.ToolId, true);
        RebuildNav();
        RenderSelectedPage();
    }

    /// <summary>Filtro preto 30% + controles desligados na pagina de ferramenta desativada.</summary>
    private void AtualizarVeil(string? toolId)
    {
        var off = toolId is not null && ToolVisibility.Desativada(toolId);
        VeilDesativada.Visibility = off ? Visibility.Visible : Visibility.Collapsed;
        ContentScroll.IsEnabled = !off;
    }

    private void OnNavSelectionChanged(object sender, SelectionChangedEventArgs e) => RenderSelectedPage();

    /// <summary>
    /// Desenha a página selecionada. Separado do evento porque a troca de tema precisa REDESENHAR a
    /// página: os elementos são criados em código com a cor do tema vigente na criação, e só trocar
    /// RequestedTheme deixava metade da tela com as cores antigas.
    /// </summary>
    public void RenderSelectedPage()
    {
        if (NavList.SelectedItem is not NavItem item) return;
        if (item.Kind != "home") PararSondaHome();
        ContentScroll.ChangeView(null, 0, null);
        // a página antiga deixa de existir: o gesto de canal só vale para a montagem nova
        _trocarCanal = null;
        _areas.Clear();   // CFG-007: a página é remontada; o mapa de áreas vale só para este desenho

        if (item.Kind == "home") ShowHome();
        else if (item.Kind == "settings") ShowSettings();
        else if (item.ToolId is not null)
        {
            var tool = App.Catalog.Find(item.ToolId);
            if (tool is null) ShowHome();
            else ShowTool(tool);
        }
        AtualizarVeil(item.Kind == "tool" ? item.ToolId : null);
    }

    /// <summary>Aplica a preferência de tema nesta janela e redesenha o conteúdo.</summary>
    public void ApplyThemeNow()
    {
        UiKit.ApplyTheme(RootGrid);
        UiKit.ApplyChrome(this, round: false);
        // UI-006: o contraste AA do destaque depende do tema ativo (claro/escuro) — recalcula aqui.
        AccentTheme.Apply("tema");
        RenderSelectedPage();
    }

    /// <summary>Rola o conteúdo da página (usado pelo modo de teste para capturar o que está abaixo da dobra).</summary>
    public void ScrollTo(double offset) => ContentScroll.ChangeView(null, offset, null);

    /// <summary>Deslocamento vertical atual — o que o UPD-009 mede antes e depois da troca de canal.</summary>
    public double ScrollOffset => ContentScroll.VerticalOffset;

    /// <summary>Canal efetivo do atualizador (main/beta), lido do mesmo lugar que a tela mostra.</summary>
    public string CanalEfetivo => UpdateService.EffectiveBranch().Name;

    /// <summary>
    /// UPD-009: troca o canal pelo mesmo caminho do gesto do usuário — mudar a seleção do combo.
    /// Usado pelo modo de teste (`--switch-branch`), sem clique sintético. Devolve false quando a
    /// página de Configurações não está montada (o combo só existe lá).
    /// </summary>
    public bool TrocarCanalComoUsuario(string canal)
    {
        if (_trocarCanal is null) return false;
        _trocarCanal(canal);
        return true;
    }

    /// <summary>
    /// SQ-008: navega para a página da ferramenta e destaca o bloco que precisa de ajuste. O
    /// destaque espera o layout da página nova (o gesto de navegação monta o conteúdo).
    /// </summary>
    public void AbrirConfigDaFerramenta(string toolId, string blocoTitulo)
    {
        NavigateTo(toolId);
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
            () => DestacarBloco(blocoTitulo));
    }

    /// <summary>Navega para uma página por identificador (usado por --page e pelo painel).</summary>
    public void NavigateTo(string page)
    {
        if (NavList.ItemsSource is not IEnumerable<NavItem> items) return;

        var target = page.Equals("home", StringComparison.OrdinalIgnoreCase) ? items.FirstOrDefault(i => i.Kind == "home")
            : page.Equals("settings", StringComparison.OrdinalIgnoreCase) ? items.FirstOrDefault(i => i.Kind == "settings")
            : items.FirstOrDefault(i => string.Equals(i.ToolId, page, StringComparison.OrdinalIgnoreCase));

        if (target is null) return;
        NavList.SelectedItem = target;

        // lembra onde o usuário estava: se ele fechar a janela no X, abrir de novo volta aqui
        var marker = target.Kind switch
        {
            "home" => "home",
            "settings" => "settings",
            _ => target.ToolId ?? "home"
        };
        if (!string.Equals(App.Settings.LastPage, marker, StringComparison.OrdinalIgnoreCase))
        {
            App.Settings.LastPage = marker;
            SettingsService.Save();
        }
    }

    /// <summary>
    /// Menu da bandeja → "Procurar atualização agora": abre Configurações e dispara a verificação
    /// no mesmo gesto (o usuário vê o resultado, não só um clique sem retorno).
    /// </summary>
    public void CheckUpdatesNow()
    {
        NavigateTo("settings");
        DispatcherQueue.TryEnqueue(() =>
        {
            try { _runUpdateCheck?.Invoke(); }
            catch (Exception ex) { AppPaths.Log("CheckUpdatesNow: " + ex.Message); }
        });
    }

    /// <summary>
    /// UPD-012 (modo de teste): abre o MESMO diálogo do "O que mudou" com um arquivo markdown
    /// qualquer — prova headings (H1 16 px), código, link e HTML literal sem depender do changelog.
    /// </summary>
    public async void ShowMarkdownPreview(string caminho)
    {
        try
        {
            var texto = File.ReadAllText(caminho);
            var corpo = new ScrollViewer
            {
                Content = MarkdownView.Render(texto),
                MaxHeight = 420,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            var dialog = new ContentDialog
            {
                Title = "Prévia markdown (teste)",
                Content = corpo,
                CloseButtonText = "Fechar",
                XamlRoot = (Content as FrameworkElement)?.XamlRoot
            };
            await dialog.ShowAsync();
        }
        catch (Exception ex) { AppPaths.Log("markdown preview: " + ex.Message); }
    }

    /// <summary>
    /// UPD-003: "O que mudou nesta versão" abre sozinho no 1º início após a atualização, com o texto
    /// RESUMIDO (CHANGELOG_PUBLIC.md) e o scroll no topo. Se o pacote não trouxe o resumo, cai para o
    /// PATCHLOG técnico — é o fallback registrado no patch request.
    /// </summary>
    public async void ShowPublicWhatsNew()
    {
        var versao = UpdateService.CurrentVersion;
        var resumido = PatchNotes.PublicSectionFor(versao);
        var texto = resumido ?? PatchNotes.SectionFor(versao);
        if (string.IsNullOrWhiteSpace(texto))
        {
            AppPaths.Log("whatsNew automático: sem changelog no pacote — aviso não abriu");
            return;
        }

        // UPD-012: markdown renderizado com Markdig (headings, listas, negrito, código, links;
        // HTML sai como texto literal). O parser de linha antigo quebrava frases em blocos.
        var corpoTexto = MarkdownView.Render(texto);

        var corpo = new ScrollViewer
        {
            Content = corpoTexto,
            MaxHeight = 420,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        // scroll no TOPO assim que o conteúdo mede (o padrão pode herdar a posição do último aviso)
        corpo.Loaded += (_, _) => corpo.ChangeView(null, 0, null, true);

        var dialog = new ContentDialog
        {
            Title = "O que mudou nesta versão",
            Content = corpo,
            CloseButtonText = "Fechar",
            XamlRoot = (Content as FrameworkElement)?.XamlRoot
        };

        try
        {
            await dialog.ShowAsync();
            // marca só depois de realmente exibido: falha aqui volta a tentar no próximo início
            App.Settings.PublicChangelogSeenVersion = UpdateService.Normalize(versao);
            SettingsService.Save();
            AppPaths.Log($"whatsNew automático: v{versao} exibida ({texto.Length} caracteres, " +
                         $"{(resumido is null ? "PATCHLOG técnico" : "changelog público")})");
        }
        catch (Exception ex) { AppPaths.Log("whatsNew automático: " + ex.Message); }
    }

    /// <summary>
    /// Abre Configurações e arma a captura do atalho (mesmo caminho do botão Definir atalho).
    /// Usado por --arm-hotkey, que serve para testar a captura sem mouse.
    /// </summary>
    public void ArmHotkeyCapture()
    {
        NavigateTo("settings");
        UiKit.ForceForeground(this);

        // a janela pode não estar ativa no instante do arranque: rearma depois de assentar
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(700);
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            UiKit.ForceForeground(this);
            _armHotkeyCapture?.Invoke(true);
        };
        timer.Start();
    }

    /// <summary>
    /// Roda a validação de credencial da ferramenta aberta — o MESMO caminho do 320 ms de digitação.
    /// Usado por --validate-once para testar a tela sem depender de teclado.
    /// </summary>
    public void ValidateCredentialsNow() =>
        DispatcherQueue.TryEnqueue(() => _validateCurrentTool?.Invoke());

    private void OnOpenHudClick(object sender, RoutedEventArgs e) => HudController.Show();

    /// <summary>
    /// UI-001: fechar pede confirmação DENTRO da janela (ContentDialog, foco travado). "Mudei de
    /// ideia" e Esc cancelam; só "Encerrar" termina o processo (código 0).
    /// </summary>
    private async void OnExitClick(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = "Encerrar o Analista Hub?",
            Content = "Isso irá encerrar a aplicação, deseja continuar?",
            PrimaryButtonText = "Encerrar",
            CloseButtonText = "Mudei de ideia",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = (Content as FrameworkElement)?.XamlRoot
        };

        if (Application.Current.Resources.TryGetValue("HubDangerButton", out var danger) && danger is Style dangerStyle)
            dialog.PrimaryButtonStyle = dangerStyle;

        ContentDialogResult resultado;
        try { resultado = await dialog.ShowAsync(); }
        catch (Exception ex) { AppPaths.Log("confirmar saída: " + ex.Message); return; }

        if (resultado == ContentDialogResult.Primary)
        {
            AppPaths.Log("saída confirmada pelo usuário");
            App.ExitApp();
        }
        else AppPaths.Log("saída cancelada pelo usuário");
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e)
    {
        // UI-002: minimizar = esconder para a bandeja, processo vivo. Não chamamos Minimize() para
        // não ocupar a barra de tarefas, e não fechamos a janela: fechar de verdade desmonta o host
        // XAML e a próxima abertura viria em branco (corrigido no 2.1).
        try
        {
            AppWindow.Hide();
            AppPaths.Log("janela principal: escondida na bandeja (processo segue vivo)");
        }
        catch (Exception ex) { AppPaths.Log("minimizar: " + ex.Message); }
    }

    // ================================================================== captura de atalho (SQ-003)

    private static bool TeclaDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    private static bool EhModificador(VirtualKey key) => key is VirtualKey.Control or VirtualKey.Shift
        or VirtualKey.Menu or VirtualKey.LeftWindows or VirtualKey.RightWindows;

    private static string NomeTecla(VirtualKey key)
    {
        var v = (int)key;
        if (v is >= 0x30 and <= 0x39) return ((char)v).ToString();
        if (v is >= 0x41 and <= 0x5A) return ((char)v).ToString();
        if (v is >= 0x70 and <= 0x87) return "F" + (v - 0x6F);
        return key switch
        {
            VirtualKey.Space => "Space",
            VirtualKey.Enter => "Enter",
            VirtualKey.Tab => "Tab",
            VirtualKey.Insert => "Insert",
            VirtualKey.Delete => "Delete",
            VirtualKey.Home => "Home",
            VirtualKey.End => "End",
            VirtualKey.PageUp => "PageUp",
            VirtualKey.PageDown => "PageDown",
            VirtualKey.Left => "Left",
            VirtualKey.Up => "Up",
            VirtualKey.Right => "Right",
            VirtualKey.Down => "Down",
            _ => key.ToString()
        };
    }

    /// <summary>Muda a cor de um texto de status sem depender de estilo.</summary>
    private static void PintarStatus(TextBlock alvo, string texto, bool erro)
    {
        alvo.Text = texto;
        alvo.Foreground = new SolidColorBrush(erro ? UiKit.Bad : UiKit.DimText);
    }

    // ================================================================== widgets
    private Border Card(UIElement child, Thickness? padding = null) => new()
    {
        Background = new SolidColorBrush(UiKit.Card),
        BorderBrush = new SolidColorBrush(UiKit.CardStroke),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10),
        Padding = padding ?? new Thickness(18, 16, 18, 16),
        Child = child
    };

    private void AddPageHeader(string title, string? subtitle = null)
    {
        ContentPanel.Children.Add(new TextBlock { Text = title, Style = (Style)Application.Current.Resources["HubTitle"] });
        if (!string.IsNullOrWhiteSpace(subtitle))
            ContentPanel.Children.Add(new TextBlock { Text = subtitle, Style = (Style)Application.Current.Resources["HubSubtitle"] });
    }

    private void AddBlock(string heading, UIElement body)
    {
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock
        {
            // UI-006: título de seção em CAIXA ALTA e na cor de destaque do Windows (token).
            Text = heading.ToUpperInvariant(),
            FontSize = 13,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = (Brush)Application.Current.Resources["HubAccentBrush"]
        });
        panel.Children.Add(body);
        var card = Card(panel);
        // CFG-007: guarda o bloco para o destaque por título ("Servidores do VSC", por exemplo)
        _areas[heading] = card;
        ContentPanel.Children.Add(card);
    }

    /// <summary>
    /// CFG-009: componente unico de "estado com dois nomes" — toggle a esquerda, rotulo do estado
    /// a direita e subtitulo abaixo descrevendo o estado escolhido. Usado em "Comportamento do
    /// atalho" (pagina da ferramenta) e em Configuracoes -> Icone da bandeja (CFG-004).
    /// </summary>
    private static StackPanel ToggleEstado(
        bool ligado, string rotuloDesligado, string rotuloLigado,
        string subDesligado, string subLigado, string nomeAcessivel,
        Action<bool> aoMudar)
    {
        var painel = new StackPanel { Spacing = 6 };
        var linha = new Grid { ColumnSpacing = 12 };
        linha.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        linha.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var rotulo = new TextBlock { FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        var subtitulo = Muted("");
        var toggle = new ToggleSwitch
        {
            IsOn = ligado,
            MinWidth = 0,
            Margin = new Thickness(0),
            // o rotulo do estado e o TextBlock da direita; nada de "Ativado/Desativado"
            OnContent = null,
            OffContent = null
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(toggle, nomeAcessivel);

        void Atualizar()
        {
            rotulo.Text = toggle.IsOn ? rotuloLigado : rotuloDesligado;
            subtitulo.Text = toggle.IsOn ? subLigado : subDesligado;
        }

        toggle.Toggled += (_, _) => { Atualizar(); aoMudar(toggle.IsOn); };
        Atualizar();

        Grid.SetColumn(rotulo, 1);
        linha.Children.Add(toggle);
        linha.Children.Add(rotulo);
        painel.Children.Add(linha);
        painel.Children.Add(subtitulo);
        return painel;
    }

    private static TextBlock Para(string text, double size = 13) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        FontSize = size
    };

    private static TextBlock Muted(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        FontSize = 12,
        Foreground = new SolidColorBrush(UiKit.DimText)
    };

    // ---- CFG-005: "comentários extras" ------------------------------------------------
    // Regra do item: ocultar é NÃO CRIAR o elemento (o painel é montado em código), nunca
    // Visibility/Opacity — assim o texto também sai da árvore de acessibilidade e do Tab.
    // Quem alterna a preferência precisa REDESENHAR a página (RenderSelectedPage): o conteúdo já
    // montado não muda sozinho.

    /// <summary>Texto de comentário extra, ou <c>null</c> quando a preferência está desligada.</summary>
    private static TextBlock? Extra(string text) => App.Settings.ShowExtras ? Muted(text) : null;

    /// <summary>Acrescenta o comentário extra ao painel só quando a preferência está ligada.</summary>
    private static void AddExtra(StackPanel panel, string text)
    {
        if (Extra(text) is { } bloco) panel.Children.Add(bloco);
    }

    /// <summary>Bloco inteiro que só existe como comentário extra (some inteiro com a preferência off).</summary>
    private void AddExtraBlock(string heading, UIElement body)
    {
        if (App.Settings.ShowExtras) AddBlock(heading, body);
    }

    private static StackPanel KeyValue(string key, string value)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = key, Width = 150, FontSize = 12, Opacity = 0.7 });
        panel.Children.Add(new TextBlock { Text = value, FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 560 });
        return panel;
    }

    /// <summary>
    /// OTDR-006 — seção "Leitor padrão" da ferramenta Curvas OTDR. O toggle registra o HUB como
    /// candidato a abrir <c>.sor</c> (registro do usuário, sem admin); o botão abre a tela do
    /// Windows para torná-lo o padrão de fato — o Windows 8+ não aceita isso por registro
    /// (<c>UserChoice</c> é protegido por hash).
    /// </summary>
    private FrameworkElement BuildOtdrReaderPanel()
    {
        var painel = new StackPanel { Spacing = 8 };

        var estado = Muted("");
        var escolher = new Button { Content = "Tornar padrão no Windows…", FontSize = 12 };

        void Atualizar()
        {
            estado.Text = FileAssociation.EhPadrao
                ? "Hoje o Windows abre arquivos .sor no Analista Hub."
                : FileAssociation.CandidatoRegistrado
                    ? "O HUB já aparece em \"Abrir com\". Use o botão para escolhê-lo como padrão no Windows."
                    : "O HUB ainda não aparece em \"Abrir com\" — ligue o toggle.";
            escolher.IsEnabled = FileAssociation.CandidatoRegistrado;
        }

        var toggle = new ToggleSwitch
        {
            Header = "Candidato a leitor de arquivos .sor",
            IsOn = App.Settings.OtdrLeitorPadrao,
            OnContent = "ligado",
            OffContent = "desligado"
        };
        toggle.Toggled += (_, _) =>
        {
            App.Settings.OtdrLeitorPadrao = toggle.IsOn;
            SettingsService.Save();
            if (toggle.IsOn) FileAssociation.Registrar();
            Atualizar();
        };

        escolher.Click += (_, _) =>
        {
            if (!FileAssociation.CandidatoRegistrado) FileAssociation.Registrar();
            FileAssociation.AbrirTelaDoWindows();
            Atualizar();
        };

        painel.Children.Add(toggle);
        painel.Children.Add(escolher);
        painel.Children.Add(estado);
        painel.Children.Add(Muted("Ligar o toggle grava as entradas do Analista Hub em HKCU (sem administrador) e é refeito a cada abertura do HUB, porque a atualização troca a pasta do programa. Desligar o toggle apenas para de registrar."));

        Atualizar();
        return painel;
    }

    /// <summary>
    /// VSC-004 — editor dos servidores do painel do VSC.
    ///
    /// Endereço de infraestrutura não pode morar no repositório, então a tela é o lugar de informar:
    /// uma linha por servidor, no formato <c>RÓTULO|endereço[:porta]</c>. Grava na chave
    /// <c>vsc-log.vscs</c> do <c>config.local.json</c> (arquivo da máquina, fora do git) e recarrega a
    /// frota do painel já aberto, sem reiniciar.
    /// </summary>
    private StackPanel BuildVscServersEditor()
    {
        var painel = new StackPanel { Spacing = 8 };

        var caixa = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12.5,
            Height = 96,
            PlaceholderText = "VSC 1|192.0.2.10|30|11,21|sip1.exemplo.com",
            Text = string.Join(Environment.NewLine, LocalConfig.GetList("vsc-log.vscs"))
        };

        var aviso = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };

        var salvar = new Button { Content = "Salvar servidores" };
        if (Application.Current.Resources.TryGetValue("AccentButtonStyle", out var estilo) && estilo is Style s)
            salvar.Style = s;

        salvar.Click += (_, _) =>
        {
            // VSC-001: o parser vive em Services/VscServersText (o mesmo que o diagnóstico
            // --vsc-servers usa) e devolve TODAS as linhas com problema, não só a primeira.
            var (itens, problemas) = VscServersText.Parse(caixa.Text);
            if (problemas.Count > 0)
            {
                aviso.Text = string.Join("\n", problemas);
                aviso.Foreground = new SolidColorBrush(UiKit.Bad);
                aviso.Visibility = Visibility.Visible;
                return;
            }

            var gravou = LocalConfig.Set("vsc-log.vscs", VscServersText.Format(itens));
            AppPaths.Log($"VSC: {itens.Count} servidor(es) gravado(s) na configuração local — ok={gravou}");

            aviso.Text = gravou
                ? (itens.Count == 0
                    ? "Nenhum servidor configurado — o painel abre avisando."
                    : $"{itens.Count} servidor(es) salvo(s). O painel já usa esta lista.")
                : "Não consegui gravar o arquivo de configuração — veja o log.";
            aviso.Foreground = new SolidColorBrush(gravou ? UiKit.Ok : UiKit.Bad);
            aviso.Visibility = Visibility.Visible;

            ToolPanels.ReloadFleet();
        };

        painel.Children.Add(Muted("Uma linha por servidor: endereço[:porta] ou RÓTULO|endereço[:porta]|teto_em_min|DDDs|proxy. " +
                                  "Exemplos: 192.0.2.10 e VSC 1|192.0.2.11|30|11,21|sip1.exemplo.com — porta 80 quando não informada. " +
                                  "Sem rótulo, o endereço é o nome do servidor na tela. " +
                                  "O teto de janela é o custo da leitura: o aparelho mais movimentado gasta " +
                                  "~15 s por minuto de log (sem teto, 30 min). Os DDDs fazem a ferramenta " +
                                  "consultar só o servidor da região do número; sem eles, consulta todos. " +
                                  "O proxy (5º campo, porta SIP 5060 quando não informada) é o SBC daquela região: " +
                                  "é ele que o painel testa a cada Consultar para dizer Proxy: OK no cabeçalho — " +
                                  "sem ele, nenhum proxy é testado. " +
                                  "Estes dados ficam só nesta máquina."));
        painel.Children.Add(caixa);
        painel.Children.Add(salvar);
        painel.Children.Add(aviso);
        return painel;
    }

    // ================================================================== início
    private void ShowHome()
    {
        ContentPanel.Children.Clear();
        _homeCampos.Clear();
        _homeStatus.Clear();
        IniciarSondaHome();
        AddPageHeader("Início", "Cada ferramenta agrupa um script e sabe se apresentar: para que serve, como executar, o que exige e como entrega o resultado.");

        

        // CFG-008: a página Início só lista ferramentas ativas (decisão de 15/12).
        var tools = App.Catalog.Tools.Where(t => !ToolVisibility.Desativada(t.Id)).ToList();
        if (tools.Count == 0)
        {
            AddBlock("Nenhuma ferramenta instalada", Para(
                $"Coloque manifestos .json em:\n{AppPaths.ToolsDir}\n\nCada .json descreve uma ferramenta e o script que ela executa."));
            return;
        }

        foreach (var tool in tools)
        {
            var card = new StackPanel { Spacing = 10 };

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { Spacing = 4 };
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            titleRow.Children.Add(ToolIcons.Create(tool, 18, 14));
            titleRow.Children.Add(new TextBlock { Text = tool.Name, FontSize = 15, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            left.Children.Add(titleRow);
            left.Children.Add(Muted(tool.IsBroken
                ? "Manifesto com problema: " + tool.LoadError
                : tool.LoadWarning ?? tool.Description));

            // AUTH-001 · "menu Iniciar" do patch = a página Início (decisão de produto): o aviso de
            // credencial a vencer aparece aqui, com o mesmo texto da página da ferramenta.
            if (!tool.IsBroken && CredentialAge.Aviso(tool) is { } avisoCredencial)
            {
                var alerta = Muted(avisoCredencial);
                alerta.Foreground = new SolidColorBrush(UiKit.Warn);
                left.Children.Add(alerta);
            }
            row.Children.Add(left);

            // SQ-008 / HOME-002: a bolinha agora é BOTÃO — clicar leva à área que precisa de ajuste
            // (e, antes de navegar, mede a comunicação sob demanda).
            var status = new TextBlock
            {
                Text = "○",
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            var statusBtn = new Button
            {
                Content = status,
                Padding = new Thickness(8, 2, 8, 2),
                Background = null,
                BorderThickness = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            var motivo = Muted("");
            motivo.Visibility = Visibility.Collapsed;
            statusBtn.Click += async (_, _) =>
            {
                var estado = await ToolStatusService.CheckAsync(tool);
                NavigateTo(tool.Id);
                DestacarBloco(AreaDeConfiguracao(tool, estado));
            };
            Grid.SetColumn(statusBtn, 1);
            row.Children.Add(statusBtn);
            card.Children.Add(row);
            card.Children.Add(motivo);

            if (!tool.IsBroken)
            {
                // HOME-001: o card traz o input que a ferramenta espera + "Buscar" à direita.
                // Ferramenta de base local (Consulta SSE) pede termo livre.
                var campo = tool.IsDataset ? null : tool.Inputs.FirstOrDefault();

                // Largura fixa no campo: o card vive num StackPanel vertical (largura infinita na
                // medição), então coluna "*" não distribui espaço — a linha inteira estouraria a
                // janela e o botão sairia de vista.
                var linhaBusca = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };

                var entrada = new TextBox
                {
                    PlaceholderText = campo is not null && !string.IsNullOrWhiteSpace(campo.Placeholder)
                        ? campo.Placeholder
                        : tool.IsDataset ? "SIGLA, cidade ou termo" : "valor para consultar",
                    FontSize = 13.5,
                    Width = 460
                };

                var buscar = new Button
                {
                    Content = "Buscar",
                    IsEnabled = false,
                    VerticalAlignment = VerticalAlignment.Bottom
                };
                if (Application.Current.Resources.TryGetValue("AccentButtonStyle", out var accentStyle) &&
                    accentStyle is Style estilo)
                    buscar.Style = estilo;

                var aviso = new TextBlock
                {
                    FontSize = 11.5,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = new SolidColorBrush(UiKit.Bad),
                    Visibility = Visibility.Collapsed
                };

                void Disparar()
                {
                    var valor = entrada.Text.Trim();
                    if (valor.Length == 0) return;

                    // validação básica por ferramenta: IP/MAC inválido não dispara consulta
                    if (campo is not null)
                    {
                        var problema = FieldValidation.Check(campo, valor);
                        if (problema is not null)
                        {
                            aviso.Text = problema;
                            aviso.Visibility = Visibility.Visible;
                            return;
                        }
                    }

                    aviso.Visibility = Visibility.Collapsed;

                    if (tool.OpensPanel)
                    {
                        ToolPanels.Open(tool, valor);
                        return;
                    }

                    // HOME-001: mesma execução da busca rápida — abre os campos já preenchidos e
                    // consulta. Não duplica validação nem apresentação de resultado.
                    HudController.ShowTool(tool.Id);
                    HudController.FillFirstField(valor);
                    HudController.Submit();
                }

                entrada.TextChanged += (_, _) =>
                {
                    buscar.IsEnabled = entrada.Text.Trim().Length > 0;
                    if (aviso.Visibility == Visibility.Visible) aviso.Visibility = Visibility.Collapsed;
                };
                entrada.KeyDown += (_, e) =>
                {
                    if (e.Key != VirtualKey.Enter) return;
                    e.Handled = true;
                    if (buscar.IsEnabled) Disparar();
                };
                buscar.Click += (_, _) => Disparar();

                linhaBusca.Children.Add(entrada);
                linhaBusca.Children.Add(buscar);

                card.Children.Add(linhaBusca);
                card.Children.Add(aviso);
                _homeCampos[tool.Id] = (entrada, buscar, Disparar);
            }

            ContentPanel.Children.Add(Card(card));

            AplicarStatus(tool, status, statusBtn, motivo);
            _homeStatus[tool.Id] = (tool, status, statusBtn, motivo);
        }
    }

    /// <summary>
    /// HOME-004: com a página Início aberta, a frota do VSC é sondada a cada 60 s (o painel aberto
    /// sonda a cada 5 s e publica pela mesma porta). Ao sair do Início o laço para.
    /// </summary>
    private void IniciarSondaHome()
    {
        _homeTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        _homeTimer.Tick -= OnHomeTimerTick;
        _homeTimer.Tick += OnHomeTimerTick;
        _homeTimer.Start();

        // primeira sonda já na abertura (se o estado está velho ou nunca foi medido)
        if (VscLog.Fleet().Count > 0 &&
            (VscLog.Disponibilidade == VscLog.FleetAvailability.Desconhecida ||
             DateTime.Now - VscLog.DisponibilidadeQuando > TimeSpan.FromSeconds(60)))
            _ = VscLog.SondarDisponibilidadeAsync();
    }

    private void PararSondaHome() => _homeTimer?.Stop();

    private void OnHomeTimerTick(object? sender, object e)
    {
        if (NavList.SelectedItem is NavItem item && item.Kind == "home" && VscLog.Fleet().Count > 0)
            _ = VscLog.SondarDisponibilidadeAsync();
    }

    /// <summary>Repinta a bolinha de um card do Início quando o estado da ferramenta mudou.</summary>
    private void RepintarStatusHome(string toolId)
    {
        if (!_homeStatus.TryGetValue(toolId, out var par)) return;
        AplicarStatus(par.Tool, par.Alvo, par.Botao, par.Motivo);
    }

    /// <summary>
    /// Pinta a bolinha a partir da fonte única (<see cref="ToolStatusService"/>) — SEM rede. A
    /// checagem de comunicação é sob demanda (clique na bolinha): abrir a tela não dispara TCP.
    /// </summary>
    private void AplicarStatus(ToolManifest tool, TextBlock alvo, Button botao, TextBlock motivo)
    {
        var estado = ToolStatusService.Get(tool);

        alvo.Text = estado.Health is ToolHealth.Unknown or ToolHealth.Off ? "○" : "●";
        alvo.Foreground = new SolidColorBrush(CorDoEstado(estado.Health));
        ToolTipService.SetToolTip(botao, string.IsNullOrWhiteSpace(estado.Detail)
            ? "Clique para testar agora e abrir a configuração"
            : estado.Detail + Environment.NewLine + "Clique para testar agora e abrir a configuração");

        motivo.Text = estado.Reason;
        motivo.Visibility = string.IsNullOrWhiteSpace(estado.Reason) ? Visibility.Collapsed : Visibility.Visible;
    }

    private static Windows.UI.Color CorDoEstado(ToolHealth health) => health switch
    {
        ToolHealth.Ok => UiKit.Ok,           // verde
        ToolHealth.Local => UiKit.Warn,      // amarelo/laranja: erro que não é de comunicação
        ToolHealth.Partial => UiKit.Warn,    // HOME-004: algum servidor fora — mesmo laranja
        ToolHealth.Expired => UiKit.Warn,    // credencial vencida: pede reautenticação
        ToolHealth.Comm => UiKit.Bad,        // vermelho: sem comunicação
        _ => UiKit.Unknown                   // cinza
    };

    /// <summary>Qual bloco da página da ferramenta resolve cada estado (clique na bolinha).</summary>
    public static string AreaDeConfiguracao(ToolManifest tool, ToolStatusSnapshot estado)
    {
        // CFG-007: a área é a que o próprio manifesto declara para a chave que falta
        if (estado.Reason.Contains("Configuração incompleta", StringComparison.OrdinalIgnoreCase) &&
            ConfigGate.Faltando(tool) is { Count: > 0 } faltasCfg)
            return faltasCfg[0].Section;

        if (estado.Reason.Contains("tabela NM", StringComparison.OrdinalIgnoreCase) ||
            estado.Reason.Contains("Base de dados", StringComparison.OrdinalIgnoreCase))
            return "Base de dados";

        if (estado.Reason.Contains("Script", StringComparison.OrdinalIgnoreCase))
            return "Arquivos";

        return tool.IsDataset ? "Base de dados" : "Configurações e credenciais";
    }

    /// <summary>
    /// Destaca (borda de alerta + 3 piscadas + rolagem até o bloco) a seção que precisa de ajuste.
    /// Casa pelo título do bloco: os cards de AddBlock começam com o título em cor de destaque.
    /// </summary>
    private void DestacarBloco(string titulo)
    {
        if (string.IsNullOrWhiteSpace(titulo)) return;

        // CFG-007/UI-006: o mapa de áreas é a fonte (comparação sem caixa de maiúsculas/minúsculas —
        // o título do card sai em CAIXA ALTA desde a UI-006, e a busca por texto exato errava).
        if (!_areas.TryGetValue(titulo, out var alvo))
        {
            AppPaths.Log($"status: bloco «{titulo}» não existe nesta página — nada destacado");
            return;
        }

        if (alvo is not Border card)
        {
            alvo.StartBringIntoView();
            AppPaths.Log($"status: destaque em «{titulo}» (elemento sem borda)");
            return;
        }

        card.BorderBrush = new SolidColorBrush(UiKit.Warn);
        card.BorderThickness = new Thickness(2);
        card.StartBringIntoView();
        _ = PiscarAsync(card);
        AppPaths.Log($"status: destaque no bloco «{titulo}»");
    }

    /// <summary>Pinta a borda do último card acrescentado (usado pelos avisos de credencial).</summary>
    private void DestacarUltimoBloco(Windows.UI.Color cor)
    {
        if (ContentPanel.Children.Count == 0) return;
        if (ContentPanel.Children[ContentPanel.Children.Count - 1] is not Border cartao) return;
        cartao.BorderBrush = new SolidColorBrush(cor);
        cartao.BorderThickness = new Thickness(2);
    }

    private static async Task PiscarAsync(Border card)
    {
        for (var i = 0; i < 3; i++)
        {
            card.Opacity = 0.55;
            await Task.Delay(120);
            card.Opacity = 1;
            await Task.Delay(120);
        }
    }

    /// <summary>
    /// Diagnóstico (`--home-buscar id valor`): escreve no campo do card da página Início e aciona o
    /// "Buscar" pelo mesmo caminho do usuário (TextChanged → validação → consulta).
    /// </summary>
    public void HomeBuscar(string toolId, string valor)
    {
        if (!_homeCampos.TryGetValue(toolId, out var par))
        {
            AppPaths.Log($"home-buscar: card «{toolId}» não encontrado");
            return;
        }

        par.Entrada.Text = valor ?? "";

        // O TextChanged do WinUI pode ser entregue depois desta chamada (mesma família do UX-002);
        // esperar um tick é o que garante ler o estado real do botão antes de decidir.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            AppPaths.Log($"home-buscar: «{toolId}» = \"{valor}\" · botão={(par.Buscar.IsEnabled ? "habilitado" : "desabilitado")}");
            if (!par.Buscar.IsEnabled) return;   // vazio: nada dispara (aceite HOME-001)
            par.Disparar();
        });
    }

    // HOME-001 substituiu os botões "Abrir"/"Testar" do card por input + "Buscar", que executa pelo
    // MESMO caminho da busca rápida (HUD). O antigo RunFromDashboardAsync saiu junto: era o único
    // chamador do trecho e duplicava validação e apresentação de resultado.

    // ================================================================== ferramenta
    private void ShowTool(ToolManifest tool)
    {
        ContentPanel.Children.Clear();
        AddPageHeader(tool.Name, tool.IsBroken ? null : tool.Description);

        // indicador único de "testando" para toda validação desta ferramenta
        var busyRing = new ProgressRing
        {
            Width = 16,
            Height = 16,
            IsActive = false,
            Visibility = Visibility.Collapsed,
            Foreground = (Brush)Application.Current.Resources["HubAccentBrush"]
        };
        var busyText = Muted("");
        var busyRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, -6, 0, 0)
        };
        busyRow.Children.Add(busyRing);
        busyRow.Children.Add(busyText);
        ContentPanel.Children.Add(busyRow);

        void SetToolBusy(bool on, string message = "testando…")
        {
            busyRing.IsActive = on;
            busyRing.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            busyText.Text = on ? message : "";
        }

        if (tool.IsBroken)
        {
            // PKG-005 / TOOL-DIAG-001: além do motivo, um caminho para o relatório de ambiente —
            // é o que transforma "não funciona" em "o .ps1 não está no disco".
            var corpoQuebrado = new StackPanel { Spacing = 10 };
            corpoQuebrado.Children.Add(Para(
                $"Não foi possível usar esta ferramenta.\n\nMotivo: {tool.LoadError}\n\nArquivo: {tool.SourcePath}"));
            var diagQuebrado = new Button { Content = "Gerar diagnóstico de ambiente" };
            diagQuebrado.Click += (_, _) => App.GerarDiagnosticoAbrindo();
            corpoQuebrado.Children.Add(diagQuebrado);
            AddBlock("Manifesto com problema", corpoQuebrado);
            return;
        }

        // PKG-005: o sintoma do antivírus é este — o manifesto existe, o script não. O relatório é o
        // caminho para o suporte; a bolinha da ferramenta já está laranja por causa disto (SQ-008).
        // Ferramenta de painel (kind: panel) não declara script: não entra nesta checagem.
        if (!tool.OpensPanel && !tool.ScriptExists)
        {
            var corpoSemScript = new StackPanel { Spacing = 10 };
            corpoSemScript.Children.Add(Para(
                $"O script «{tool.Script}» não está no disco:\n{tool.ExpandedScript}\n\n" +
                "Reinstale pelo pacote do Analista Hub. Se o arquivo desaparecer de novo, o antivírus do " +
                "endpoint está removendo — gere o diagnóstico e envie ao suporte.", 12.5));
            var diagSemScript = new Button { Content = "Gerar diagnóstico de ambiente" };
            diagSemScript.Click += (_, _) => App.GerarDiagnosticoAbrindo();
            corpoSemScript.Children.Add(diagSemScript);
            AddBlock("Script não encontrado", corpoSemScript);
            DestacarUltimoBloco(UiKit.Bad);
        }

        // PKG-003: o manifesto do usuário foi ignorado a favor do instalado — sem esta linha o analista
        // não entende por que a edição dele não valeu.
        if (tool.LoadWarning is not null) AddBlock("Aviso do catálogo", Para(tool.LoadWarning));

        // AUTH-001: primeira seção da página da ferramenta. Vencida bloqueia a execução; perto de
        // vencer só avisa, com o texto completo combinado com produto.
        if (CredentialAge.Expired(tool) is { } credencialVencida)
        {
            AddBlock("Credenciais vencidas", Para(
                $"{credencialVencida.Detail}\n\nA ferramenta fica bloqueada até você salvar a senha de " +
                "novo em “Configurações e credenciais”, abaixo.", 12.5));
            DestacarUltimoBloco(UiKit.Bad);
        }
        else if (CredentialAge.Aviso(tool) is { } avisoCredencial)
        {
            AddBlock("Aviso de credenciais", Para(avisoCredencial, 12.5));
            DestacarUltimoBloco(UiKit.Warn);
        }

        // 1 — para que serve
        AddBlock("Para que serve", Para(string.IsNullOrWhiteSpace(tool.LongDescription) ? tool.Description : tool.LongDescription));

        // 2 — como executar
        var how = new StackPanel { Spacing = 8 };
        how.Children.Add(KeyValue("Busca / atalho", $"{App.Settings.Hotkey} → digite o nome da ferramenta → Enter"));
        how.Children.Add(KeyValue("Exemplo", tool.Examples.Count > 0 ? string.Join("   ·   ", tool.Examples) : "—"));
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 4, 0, 0) };
        if (tool.OpensPanel)
        {
            var openData = new Button
            {
                Content = tool.IsPanel ? "Abrir painel" : "Abrir consulta",
                Style = (Style)Application.Current.Resources["AccentButtonStyle"]
            };
            openData.Click += (_, _) => ToolPanels.Open(tool);
            actions.Children.Add(openData);

            var openHudData = new Button { Content = "Abrir no comando" };
            openHudData.Click += (_, _) => HudController.ShowTool(tool.Id);
            actions.Children.Add(openHudData);
        }
        else
        {
            var openHud = new Button { Content = "Abrir no comando", Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
            openHud.Click += (_, _) => HudController.ShowTool(tool.Id);
            actions.Children.Add(openHud);
            // TOOL-CFG-002: "Testar agora" saiu — a consulta rápida é o campo da página Início
            // e a busca rápida; nenhuma outra ação desta seção dependia dele.
        }
        how.Children.Add(actions);
        // CX-MKT-010: na pagina do mkt-serial a secao "Como executar" e comentario extra (oculta por
        // padrao; volta com o toggle "Comentarios extras"). Nas demais ferramentas continua sempre.
        if (App.Settings.ShowExtras || !string.Equals(tool.Id, "mkt-serial", StringComparison.OrdinalIgnoreCase))
            AddBlock("Como executar", how);

        // VSC-004: servidores do VSC são configuração da máquina. A tela é o lugar de informar o
        // endereço — o repositório é público e nunca traz IP de infraestrutura.
        if (tool.IsPanel && string.Equals(tool.Id, ToolPanels.VscToolId, StringComparison.OrdinalIgnoreCase))
            AddBlock("Servidores do VSC", BuildVscServersEditor());

        // OTDR-006: leitor padrão de .sor — toggle (candidato no registro do usuário) + tela do Windows
        if (string.Equals(tool.Id, ToolPanels.OtdrToolId, StringComparison.OrdinalIgnoreCase))
            AddBlock("Leitor padrão", BuildOtdrReaderPanel());

        // base local: transparência de onde vêm os dados e como atualizar
        if (tool.IsDataset)
        {
            var catalog = SseCatalog.Current;
            var data = new StackPanel { Spacing = 8 };

            // CX-SSE-001: a transparência da base é comentário extra. Com extras desligados fica só o
            // botão de importar — é o único caminho pela UI para a lista de NMs, então nunca some.
            if (App.Settings.ShowExtras)
            {
                data.Children.Add(KeyValue("Arquivo", catalog.DataPath));
                data.Children.Add(KeyValue("Conteúdo", catalog.Loaded
                    ? $"{catalog.Cities.Count} cidades · {catalog.TotalWithAccess} com NM/OLT/VPN · " +
                      $"{catalog.TotalLines} linhas · base de {catalog.Generated}"
                    : catalog.Error ?? "base não carregada"));
                if (catalog.Sources.Count > 0)
                    data.Children.Add(KeyValue("Origem", string.Join("   ·   ", catalog.Sources.Select(s => s.File))));

                // NET-005: de onde veio a lista de NMs (share, variável, pasta do usuário) e o caminho
                // efetivo. Quando a origem configurada falha, o aviso aparece AQUI — não só no log.
                data.Children.Add(KeyValue("Rede interna", catalog.RedeResumo));
                if (catalog.RedeAviso.Length > 0)
                    data.Children.Add(Muted(catalog.RedeAviso));

                // recarrega sem fechar o app: o catálogo é singleton e a lista de NMs pode ter chegado
                // ao share depois da abertura
                var recarregar = new Button { Content = "Recarregar dados" };
                recarregar.Click += (_, _) =>
                {
                    var novo = SseCatalog.Reload();
                    AppPaths.Log($"Recarregar dados: {novo.RedeResumo}");
                    RenderSelectedPage();
                    Views.ToastController.ShowMessage("Base recarregada",
                        $"{novo.Cities.Count} cidades · {novo.TotalWithAccess} com NM",
                        novo.RedeResumo);
                };
                data.Children.Add(recarregar);
            }

            // SSE-002: importar a lista de NMs pela UI. Antes só dava para editar config.local.json ou
            // copiar o arquivo à mão — e a consulta ficava sem NM sem o usuário saber o motivo.
            var importar = new Button { Content = "Importar sse-rede.local.json…" };
            importar.Click += async (_, _) =>
            {
                var picker = new Windows.Storage.Pickers.FileOpenPicker();
                WinRT.Interop.InitializeWithWindow.Initialize(picker,
                    WinRT.Interop.WindowNative.GetWindowHandle(this));
                picker.FileTypeFilter.Add(".json");

                var arquivo = await picker.PickSingleFileAsync();
                if (arquivo is null) return;

                var validacao = SseCatalog.ValidarRede(arquivo.Path);
                if (!validacao.Ok)
                {
                    ToastController.ShowFailure(null, "Arquivo recusado",
                        "O JSON não serve como lista de NMs.\n" + validacao.Motivo);
                    return;
                }

                if (File.Exists(Path.Combine(AppPaths.DataDir, "sse-rede.local.json")))
                {
                    var confirmar = new ContentDialog
                    {
                        Title = "Substituir a lista atual?",
                        Content = "Já existe uma lista importada. A atual será guardada como .bak.",
                        PrimaryButtonText = "Substituir",
                        CloseButtonText = "Cancelar",
                        XamlRoot = RootGrid.XamlRoot
                    };
                    if (await confirmar.ShowAsync() != ContentDialogResult.Primary) return;
                }

                var importado = SseCatalog.ImportarRede(arquivo.Path, sobrescrever: true);
                if (!importado.Ok)
                {
                    ToastController.ShowFailure(null, "Não consegui importar", importado.Motivo);
                    return;
                }

                RenderSelectedPage();
                ToastController.ShowMessage("Lista de NMs importada",
                    $"{importado.Cidades} cidade(s)", AppPaths.DataDir + "\\sse-rede.local.json");
            };
            data.Children.Add(importar);

            // CX-SSE-001: o parágrafo que explica de onde vêm os dados também é comentário extra
            AddExtra(data, "Nada é consultado na rede: os dados ficam neste arquivo (planilhas do SSE + " +
                           "cadastro de municípios da ANATEL). Para atualizar, rode build_merge.py e copie o " +
                           "JSON para a pasta de dados do Hub.");
            AddBlock("Base de dados", data);

            // mesmas opções do menu ⚙ do painel de consulta: uma preferência, dois lugares
            var extras = new StackPanel { Spacing = 10 };
            extras.Children.Add(Muted(
                "Estas opções valem para a Consulta SSE — painel flutuante e comando — e ficam gravadas. " +
                "Se o painel estiver aberto, ele se atualiza na hora."));
            extras.Children.Add(SseExtras.Build(SsePanelController.AplicarExtras, comTitulo: false));
            AddBlock("Dados extras da consulta", extras);
        }

        // 3 — configurações e credenciais
        var requirements = new StackPanel { Spacing = 12 };

        // 3a — (o gatilho ":mkt" que ficava aqui saiu no 2.2.1: a invocação é pelo nome na busca ou
        // pelo atalho de teclado da ferramenta. Ver docs/REGRAS-DE-FERRAMENTA.md, R1.)

        // 3b — campos de entrada (entrada da consulta)
        if (tool.Inputs.Count > 0)
        {
            foreach (var field in tool.Inputs)
            {
                var required = field.Required ? "obrigatório" : "opcional";
                // CX-MKT-003: "vazio = clipboard" e o detalhe (CIDR, formato) são comentário extra;
                // tipo e obrigatoriedade ficam sempre visíveis.
                var detalhe = App.Settings.ShowExtras
                    ? (field.EmptyUsesClipboard ? " · vazio = clipboard" : "") +
                      (string.IsNullOrWhiteSpace(field.Hint) ? "" : $" · {field.Hint}")
                    : "";
                // CX-MKT-012: "Entrada: <rotulo>" e comentario extra (oculto por padrao)
                if (App.Settings.ShowExtras)
                    requirements.Children.Add(KeyValue($"Entrada: {field.Label}", $"{field.Type} · {required}{detalhe}"));
            }
        }

        // 3b.1 — servidor do inventário (MKT-002). O manifesto traz ${CFG:<chave>} e a página passa a
        // ter editor; a chave vem do catálogo (NetworkRequirement.HostConfigKey), sem if por id.
        if (tool.Network is { } redeHost && redeHost.HostConfigKey.Length > 0)
        {
            var servidor = new StackPanel { Spacing = 8 };
            var campoHost = new TextBox
            {
                Header = "Servidor do inventário (IP ou host)",
                Text = redeHost.Host,
                PlaceholderText = "10.0.0.1",
                FontFamily = new FontFamily("Consolas"),
                Width = 320
            };
            var statusHost = Muted("");
            var confirmarTroca = false;

            // CFG-007: o campo do servidor é a área que o destaque procura quando falta configurar
            _areas["Servidor do inventário (IP ou host)"] = campoHost;

            // MKT-006: o botao "Salvar" saiu da linha. Grava no Enter ou quando "Testar conexao" e
            // acionado; perder o foco NAO grava (evita gravar host digitado pela metade). A troca de
            // um host ja configurado continua pedindo confirmacao (2o Enter ou 2o acionamento).
            bool GravarHost(bool anunciar)
            {
                var problema = ServiceHost.Problema(campoHost.Text, redeHost.Port);
                if (problema is not null)
                {
                    statusHost.Text = problema;
                    return false;
                }

                var (host, porta) = ServiceHost.Separar(campoHost.Text, redeHost.Port);
                var atual = LocalConfig.Get(redeHost.HostConfigKey);

                if (!confirmarTroca && atual.Length > 0 &&
                    !string.Equals(atual, host, StringComparison.OrdinalIgnoreCase))
                {
                    confirmarTroca = true;
                    statusHost.Text = $"Já configurado como {atual}. Confirme de novo (Enter ou «Testar conexão») para substituir.";
                    return false;
                }

                if (!LocalConfig.Set(redeHost.HostConfigKey, host))
                {
                    statusHost.Text = "Não consegui gravar em " + LocalConfig.FilePath;
                    return false;
                }

                // a validacao de credenciais usa outra chave: as duas precisam apontar para o mesmo host
                LocalConfig.Set(tool.Id + ".url", ServiceHost.UrlAuth(host, porta));
                confirmarTroca = false;
                App.ReloadCatalog();

                if (anunciar)
                {
                    statusHost.Text = $"{host}:{porta} gravado";
                    ToastController.ShowMessage("Servidor salvo", $"{host}:{porta}",
                        "Gravado em config.local.json. A validação de credenciais passa a usar este endereço.");
                }
                return true;
            }

            campoHost.KeyDown += (_, e) =>
            {
                if (e.Key != Windows.System.VirtualKey.Enter) return;
                e.Handled = true;
                GravarHost(true);
            };

            var testarHost = new Button { Content = "Testar conexão" };
            testarHost.Click += async (_, _) =>
            {
                // grava antes de testar (o endereco testado e o que fica gravado)
                if (!GravarHost(false)) return;

                var (host, porta) = ServiceHost.Separar(campoHost.Text, redeHost.Port);
                testarHost.IsEnabled = false;
                statusHost.Text = $"testando TCP em {host}:{porta}…";
                var ok = await Probes.CheckTcpAsync(host, porta, 3000);
                testarHost.IsEnabled = true;
                statusHost.Text = ok
                    ? $"acessível em {host}:{porta} (TCP; não valida login)"
                    : $"sem resposta de {host}:{porta} — verifique a VPN e o endereço";
            };

            var linhaHost = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            linhaHost.Children.Add(campoHost);
            linhaHost.Children.Add(testarHost);

            servidor.Children.Add(linhaHost);
            servidor.Children.Add(statusHost);
            // CX-MKT-004: caminho do arquivo e o alcance do teste são comentário extra
            AddExtra(servidor, "Fica em " + LocalConfig.FilePath + ". Enter grava o endereço; " +
                "Testar conexão grava antes de testar e mede só o TCP: não consulta o inventário nem valida a senha.");
            requirements.Children.Add(servidor);
        }

        // 3c — credenciais: digitáveis, gravadas sozinhas e validadas no serviço
        if (tool.Credentials is not null)
        {
            // MKT-006: o bloco de credenciais passou a se chamar "Autenticacao".
            requirements.Children.Add(new TextBlock
            {
                Text = "Autenticação",
                FontSize = 13,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Margin = new Thickness(0, 4, 0, 0)
            });

            var canValidate = CredentialValidator.CanValidate(tool);
            var entries = new List<(CredentialField field, Func<string> read, Action clear, Border frame, TextBlock status)>();
            var credPanel = new StackPanel { Spacing = 10 };
            var credStatus = Muted("");
            var suppress = true;     // não valida enquanto a tela está sendo montada
            var validating = false;
            Microsoft.UI.Dispatching.DispatcherQueueTimer? debounce = null;

            var neutral = UiKit.SubtleStroke;
            var green = UiKit.Ok;
            var amber = UiKit.Warn;

            void Paint(AuthState state, string message = "")
            {
                foreach (var entry in entries)
                {
                    var color = state switch
                    {
                        AuthState.Ok => green,
                        AuthState.Refused => amber,
                        _ => neutral           // sem resposta / não verificado: não julga a credencial
                    };
                    entry.frame.BorderBrush = new SolidColorBrush(color);
                    // MKT-006: indicador unico (o mesmo dot do SQ-008) no lugar do texto "— ok".
                    entry.status.Text = state == AuthState.Unknown ? "○" : "●";
                    entry.status.Foreground = new SolidColorBrush(state switch
                    {
                        AuthState.Ok => green,
                        AuthState.Refused => amber,
                        AuthState.Unreachable => neutral,
                        _ => UiKit.Unknown
                    });
                    ToolTipService.SetToolTip(entry.status, state switch
                    {
                        AuthState.Ok => "Credenciais aceitas pelo serviço",
                        AuthState.Refused => "Credenciais recusadas pelo serviço",
                        AuthState.Unreachable => "Serviço sem resposta",
                        _ => "Credencial ainda não verificada"
                    });
                }

                // CX-MKT-012: "serviço: auth_success" e texto tecnico — so com Comentarios extras
                if (!string.IsNullOrWhiteSpace(message) && App.Settings.ShowExtras)
                    credStatus.Text = "serviço: " + message;
            }

            void SaveCredentials(bool announce)
            {
                foreach (var (field, read, _, _, _) in entries)
                    CredentialStore.Set(tool.Id, field.Key, read());

                var state = Probes.CheckCredentials(tool);
                credStatus.Text = state.Complete
                    ? "credenciais salvas e cifradas neste computador"
                    : "faltando: " + string.Join(", ", state.Missing);
                if (announce) credStatus.Text += " · salvo agora";
            }

            async void RunValidationAsync()
            {
                if (!canValidate || validating) return;
                SaveCredentials(false);

                if (!Probes.CheckCredentials(tool).Complete)
                {
                    Paint(AuthState.Unknown);
                    credStatus.Text = "preencha usuário e senha para validar";
                    return;
                }

                validating = true;
                SetToolBusy(true, "validando credenciais…");
                Paint(AuthState.Unknown);
                credStatus.Text = "consultando o serviço…";

                var result = await CredentialValidator.ValidateAsync(tool, CancellationToken.None);

                validating = false;
                SetToolBusy(false);
                Paint(result.State, result.Message);
            }

            void ScheduleValidation()
            {
                if (suppress) return;              // regra 3.1: só por interação do usuário
                debounce?.Stop();
                debounce = DispatcherQueue.CreateTimer();
                // CX-MKT-006: o texto cita este número; ajustável por <tool>.auth-debounce-ms
                debounce.Interval = TimeSpan.FromMilliseconds(
                    Math.Clamp(LocalConfig.Int(tool.Id + ".auth-debounce-ms", 320), 50, 2000));   // regra 3.2
                debounce.IsRepeating = false;
                debounce.Tick += (_, _) => RunValidationAsync();
                debounce.Start();
            }

            // MKT-006: "Apagar" apaga as credenciais inteiras (usuario e senha), com confirmacao, e
            // fica ao lado do campo de senha.
            var botaoApagar = new Button { Content = "Apagar" };
            botaoApagar.Click += async (_, _) =>
            {
                var confirmar = new ContentDialog
                {
                    Title = "Apagar credenciais?",
                    Content = "Usuário e senha desta ferramenta serão removidos deste computador.",
                    PrimaryButtonText = "Apagar",
                    CloseButtonText = "Cancelar",
                    DefaultButton = ContentDialogButton.Close,
                    XamlRoot = RootGrid.XamlRoot
                };
                if (await confirmar.ShowAsync() != ContentDialogResult.Primary) return;

                CredentialStore.Clear(tool.Id);
                foreach (var (_, _, clear, _, _) in entries) clear();
                Paint(AuthState.Unknown);
                credStatus.Text = "credenciais apagadas deste computador";
                AppPaths.Log($"ferramenta {tool.Id}: credenciais apagadas pela tela");
            };

            foreach (var field in tool.Credentials.Fields)
            {
                var currentValue = CredentialStore.Get(tool.Id, field.Key);

                var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                header.Children.Add(new TextBlock { Text = field.Label, FontSize = 12, Opacity = 0.75 });
                var fieldStatus = new TextBlock
                {
                    Text = "○",
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = new SolidColorBrush(UiKit.Unknown)
                };
                header.Children.Add(fieldStatus);

                var frame = new Border
                {
                    BorderThickness = new Thickness(1.5),
                    CornerRadius = new CornerRadius(6),
                    BorderBrush = new SolidColorBrush(neutral),
                    Width = 340,
                    // Width fixo dentro de um StackPanel vertical: sem isto o XAML centraliza o campo
                    // (Stretch com largura definida centraliza) e ele desalinha do rotulo.
                    HorizontalAlignment = HorizontalAlignment.Left
                };

                if (field.Secret)
                {
                    var box = new PasswordBox
                    {
                        PlaceholderText = field.Placeholder,
                        Password = currentValue,
                        PasswordRevealMode = PasswordRevealMode.Peek,
                        BorderThickness = new Thickness(0),
                        Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0))
                    };
                    box.PasswordChanged += (_, _) => ScheduleValidation();
                    box.LostFocus += (_, _) => SaveCredentials(false);
                    frame.Child = box;
                    entries.Add((field, () => box.Password, () => box.Password = "", frame, fieldStatus));
                }
                else
                {
                    var box = new TextBox
                    {
                        PlaceholderText = field.Placeholder,
                        Text = currentValue,
                        BorderThickness = new Thickness(0),
                        Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0))
                    };
                    box.TextChanged += (_, _) => ScheduleValidation();
                    box.LostFocus += (_, _) => SaveCredentials(false);
                    frame.Child = box;
                    entries.Add((field, () => box.Text, () => box.Text = "", frame, fieldStatus));
                }

                var item = new StackPanel { Spacing = 4 };
                item.Children.Add(header);
                if (field.Secret)
                {
                    // usuario: campo sozinho; senha: campo + "Apagar" a direita (MKT-006)
                    var linhaCampo = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                    linhaCampo.Children.Add(frame);
                    linhaCampo.Children.Add(botaoApagar);
                    item.Children.Add(linhaCampo);
                }
                else
                {
                    item.Children.Add(frame);
                }
                credPanel.Children.Add(item);
            }

            // MKT-006: "Salvar credenciais" saiu — as credenciais gravam ao perder o foco (como ja
            // faziam) e a validacao dispara sozinha ao parar de digitar. "Apagar" ficou na linha da senha.
            credPanel.Children.Add(credStatus);

            // CX-MKT-006: como as credenciais são guardadas é comentário extra — e o número citado é o
            // mesmo que o debounce usa de verdade (`<tool>.auth-debounce-ms`).
            if (canValidate)
            {
                var espera = Math.Clamp(LocalConfig.Int(tool.Id + ".auth-debounce-ms", 320), 50, 2000);
                AddExtra(credPanel,
                    $"Guardadas com a criptografia do seu usuário do Windows (DPAPI). A senha é conferida no serviço {espera} ms depois que você para de digitar.");
            }
            else
            {
                credPanel.Children.Add(Muted("Esta ferramenta ainda não declarou como validar credenciais — o HUB guarda, mas não confere."));
            }

            var initial = Probes.CheckCredentials(tool);
            credStatus.Text = initial.Complete
                ? "credenciais salvas e cifradas neste computador"
                : "faltando: " + string.Join(", ", initial.Missing);

            var lastKnown = CredentialValidator.LastKnown(tool.Id);
            if (lastKnown.State != AuthState.Unknown) Paint(lastKnown.State, lastKnown.Message);

            _validateCurrentTool = RunValidationAsync;

            requirements.Children.Add(credPanel);

            suppress = false;   // a partir daqui, digitar dispara validação
        }

        if (tool.Network is not null)
        {
            // CX-MKT-012: "Servico - rotulo - host:porta" e comentario extra (oculto por padrao)
            if (App.Settings.ShowExtras)
                requirements.Children.Add(KeyValue("Serviço", $"{tool.Network.Label} — {tool.Network.Host}:{tool.Network.Port}"));

            // CX-MKT-008 / MKT-005: o manifesto decide se a página mostra o teste de TCP. A ferramenta que
            // já testa a conexão no próprio fluxo (editor de host) traz "probe": false e não ganha um
            // segundo botão "Testar conexão" acima do texto de cache.
            if (tool.Network.Probe)
            {
                var probeRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                var probeButton = new Button { Content = "Testar conexão", FontSize = 12 };
                var probeResult = Muted("não verificado");
                probeButton.Click += async (_, _) =>
                {
                    probeResult.Text = "testando…";
                    SetToolBusy(true, "testando conexão…");
                    var ok = await Probes.CheckTcpAsync(tool.Network!.Host, tool.Network.Port, 3000);
                    SetToolBusy(false);
                    probeResult.Text = ok
                        ? $"respondeu ({DateTime.Now:HH:mm:ss})"
                        : "sem resposta — verifique a VPN";
                };
                probeRow.Children.Add(probeButton);
                probeRow.Children.Add(probeResult);
                requirements.Children.Add(probeRow);
            }
        }

        // CX-MKT-009: o texto do cache JWT é comentário extra e cita o valor configurado
        // (`<tool>.jwt-cache-min`, padrão 45 — o que o script já faz).
        if (!string.IsNullOrWhiteSpace(tool.Notes))
        {
            var minutos = Math.Clamp(LocalConfig.Int(tool.Id + ".jwt-cache-min", 45), 1, 1440);
            AddExtra(requirements, tool.Notes!.Replace("45 min", $"{minutos} min"));
        }
        // CFG-008: a secao "Visibilidade" saiu daqui — o liga/desliga agora e o toggle sem texto no
        // menu lateral (substitui o antigo CFG-001 "oculta da busca").

        // SQ-003: atalho global só desta ferramenta (não abre a busca)
        var atalhoPanel = new StackPanel { Spacing = 8 };
        // TOOL-CFG-003: o campo somente-leitura (combinação em Consolas) saiu da UI — era o "campo
        // técnico" com prefixo "ativo:". A combinação vigente aparece só na linha de status.
        var atalhoAtual = App.Settings.ToolHotkeys.TryGetValue(tool.Id, out var atalhoGravado) ? atalhoGravado : "";
        var atalhoBtn = new Button { Content = "Definir atalho" };
        var atalhoLimpar = new Button { Content = "Remover" };
        var atalhoStatus = Muted("");
        var armado = false;

        void MostrarEstado()
        {
            if (App.HotkeyProblems.TryGetValue(tool.Id, out var problema))
                PintarStatus(atalhoStatus, problema, erro: true);
            else if (string.IsNullOrWhiteSpace(atalhoAtual))
                PintarStatus(atalhoStatus, "sem atalho de ativação — a ferramenta só abre pela busca ou pelo menu", erro: false);
            else
                PintarStatus(atalhoStatus, $"registrado: {atalhoAtual}", erro: false);
        }

        void Capturar(object? s, KeyRoutedEventArgs e)
        {
            if (!armado) return;
            var tecla = e.OriginalKey;
            if (tecla == VirtualKey.Escape)
            {
                armado = false;
                atalhoBtn.Content = "Definir atalho";
                PintarStatus(atalhoStatus, "captura cancelada", erro: false);
                e.Handled = true;
                return;
            }
            if (EhModificador(tecla)) return;          // espera a tecla "de verdade"

            e.Handled = true;

            var mods = new List<string>();
            if (TeclaDown(VirtualKey.Control)) mods.Add("Ctrl");
            if (TeclaDown(VirtualKey.Menu)) mods.Add("Alt");
            if (TeclaDown(VirtualKey.Shift)) mods.Add("Shift");
            if (TeclaDown(VirtualKey.LeftWindows) || TeclaDown(VirtualKey.RightWindows)) mods.Add("Win");

            if (mods.Count == 0)
            {
                PintarStatus(atalhoStatus, "use pelo menos um modificador (Ctrl, Alt, Shift ou Win)", erro: true);
                return;
            }

            var combo = string.Join("+", mods.Append(NomeTecla(tecla)));
            armado = false;
            atalhoBtn.Content = "Definir atalho";

            if (App.ApplyToolHotkey(tool.Id, combo, out var erro))
            {
                atalhoAtual = combo;
                MostrarEstado();
            }
            else PintarStatus(atalhoStatus, erro, erro: true);
        }

        atalhoBtn.Click += (_, _) =>
        {
            armado = true;
            atalhoBtn.Content = "pressione a combinação… (Esc cancela)";
            PintarStatus(atalhoStatus, "captura armada — pressione a combinação agora", erro: false);
            atalhoBtn.Focus(FocusState.Programmatic);
        };

        atalhoLimpar.Click += (_, _) =>
        {
            if (App.ApplyToolHotkey(tool.Id, "", out var erro))
            {
                atalhoAtual = "";
                MostrarEstado();
            }
            else PintarStatus(atalhoStatus, erro, erro: true);
        };

        ContentPanel.KeyDown += Capturar;

        atalhoPanel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { atalhoBtn, atalhoLimpar }
        });
        atalhoPanel.Children.Add(atalhoStatus);
        // CX-MKT-001
        AddExtra(atalhoPanel,
            "Atalho de ativação desta ferramenta: dispara sem abrir a busca. O que acontece ao acionar está em " +
            "«Comportamento do atalho», logo abaixo.");
        AddBlock("Atalho de ativação", atalhoPanel);
        MostrarEstado();

        // CFG-003 + CFG-009: o que o atalho faz quando e acionado — por ferramenta, padrao
        // "Aguardar input". Apresentacao: toggle a esquerda (OFF = Aguardar input), rotulo do estado
        // a direita e subtitulo descrevendo o estado escolhido.
        if (!tool.OpensPanel && tool.Inputs.Count > 0)
        {
            var comportamento = new StackPanel { Spacing = 6 };
            var atual = SettingsService.ShortcutBehaviorFor(tool.Id);
            var idFerramenta = tool.Id;
            comportamento.Children.Add(ToggleEstado(
                ligado: string.Equals(atual, "consult", StringComparison.OrdinalIgnoreCase),
                rotuloDesligado: "Aguardar input",
                rotuloLigado: "Consultar direto",
                subDesligado: "O atalho abre a ferramenta com o primeiro campo em foco para digitar ou colar.",
                subLigado: "O atalho consulta na hora, com o valor que estiver na area de transferencia naquele momento.",
                nomeAcessivel: $"Comportamento do atalho de {tool.Name}",
                aoMudar: ligado =>
                {
                    SettingsService.SetShortcutBehavior(idFerramenta, ligado ? "consult" : "ask");
                    AppPaths.Log($"ferramenta {idFerramenta}: comportamento do atalho = {(ligado ? "consult" : "ask")}");
                }));

            // CX-MKT-002
            AddExtra(comportamento,
                "Em «Consultar direto», area de transferencia vazia ou valor invalido cai para «Aguardar " +
                "input», com um unico aviso dizendo o motivo.");
            AddBlock("Comportamento do atalho", comportamento);
        }

        // CX-SSE-002: ferramenta de base (kind=dataset) não tem credenciais nem serviço — o bloco não
        // existe para ela. Antes ele só não aparecia porque ficava vazio.
        // CX-MAC-002 (consolida CX-MAC-001): no mac-vendor o bloco inteiro e comentario extra —
        // com "Comentarios extras" desligado (o padrao) a pagina dele fica sem "Servico" e sem o
        // botao "Testar conexao" (a bolinha de estado testa ao clicar).
        var blocoSoPorExtras = string.Equals(tool.Id, "mac-vendor", StringComparison.OrdinalIgnoreCase);
        if (!tool.IsDataset && (!blocoSoPorExtras || App.Settings.ShowExtras))
            AddBlock("Configurações e credenciais", requirements);

        // 4 — apresentação do resultado
        var output = new StackPanel { Spacing = 10 };
        output.Children.Add(Para("O que é copiado/digitado: " + (string.IsNullOrWhiteSpace(tool.Output.ValueLabel) ? "o valor devolvido pelo script" : tool.Output.ValueLabel)));

        var current = SettingsService.OutputModeFor(tool.Id, tool.Output.Default);
        var radios = new StackPanel { Spacing = 4 };
        foreach (var mode in tool.Output.Allowed.Distinct())
        {
            var (label, description) = mode switch
            {
                "clipboard" => ("Copiar (padrão)", "copia o valor e mostra o aviso"),
                "type" => ("Digitar", "copia e digita no campo que estava em foco"),
                "notify" => ("Só avisar", "mostra o aviso sem copiar"),
                _ => (mode, "")
            };
            var rb = new RadioButton
            {
                Content = $"{label} — {description}",
                GroupName = "out-" + tool.Id,
                IsChecked = string.Equals(current, mode, StringComparison.OrdinalIgnoreCase),
                FontSize = 13
            };
            var capturedMode = mode;
            rb.Checked += (_, _) =>
            {
                SettingsService.Current.OutputMode[tool.Id] = capturedMode;
                SettingsService.Save();
            };
            radios.Children.Add(rb);
        }
        output.Children.Add(radios);
        AddBlock("Como o resultado é apresentado", output);

        // histórico
        var recent = HistoryStore.Recent(tool.Id, 5).ToList();
        var history = new StackPanel { Spacing = 4 };
        if (recent.Count == 0) history.Children.Add(Muted("Nenhuma execução registrada ainda."));
        foreach (var entry in recent)
        {
            var mark = entry.Ok ? "OK" : "ERRO";
            history.Children.Add(Muted($"{entry.When:dd/MM HH:mm} · {mark} · {entry.Seconds:0.0}s · {Truncate(entry.Input, 40)}" +
                                       (entry.Ok ? $" → {Truncate(entry.Detail, 60)}" : $" → {Truncate(entry.Detail, 80)}")));
        }
        AddBlock("Últimas execuções", history);

        // CX-MKT-011: na pagina do mkt-serial a secao "Arquivos" tambem e comentario extra.
        if (App.Settings.ShowExtras || !string.Equals(tool.Id, "mkt-serial", StringComparison.OrdinalIgnoreCase))
        {
            AddBlock("Arquivos", new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    Muted("Script: " + tool.ExpandedScript),
                    Muted("Manifesto: " + tool.SourcePath + (tool.FromUserFolder ? " (sua pasta)" : " (embutido)"))
                }
            });
        }

        // CFG-007: a página foi aberta por um bloqueio de configuração? Mostra onde falta preencher.
        // O pedido vale para UM desenho: na próxima navegação a página volta ao normal.
        if (_destaquePendente is { } secaoPendente)
        {
            _destaquePendente = null;
            HighlightArea(secaoPendente);
        }
    }

    /// <summary>
    /// CFG-007: abre a página da ferramenta com a área da configuração pendente destacada.
    /// Redesenha quando a página já é a atual (navegar para o mesmo item não dispara evento).
    /// </summary>
    public void GoToToolConfig(string toolId, string section)
    {
        _destaquePendente = section;

        var jaNaPagina = NavList.SelectedItem is NavItem atual &&
                         string.Equals(atual.ToolId, toolId, StringComparison.OrdinalIgnoreCase);

        if (jaNaPagina) RenderSelectedPage();
        else NavigateTo(toolId);
    }

    /// <summary>
    /// CFG-007: leva a área para a vista e pisca a borda dela três vezes, devolvendo o valor original
    /// no fim — a página não fica marcada para sempre. Elemento sem borda (painel, por exemplo) só é
    /// trazido para a vista.
    /// </summary>
    private void HighlightArea(string section)
    {
        if (!_areas.TryGetValue(section, out var alvo))
        {
            AppPaths.Log($"config: área «{section}» não existe nesta página — destaque não aplicado");
            return;
        }

        // o layout só existe depois do desenho: enfileira no fim da fila para o BringIntoView valer
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            try { alvo.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = true }); }
            catch (Exception ex) { AppPaths.Log("config: BringIntoView falhou — " + ex.Message); }
        });

        Brush? bordaOriginal = null;
        var espessuraOriginal = new Thickness(0);
        switch (alvo)
        {
            case Border b: bordaOriginal = b.BorderBrush; espessuraOriginal = b.BorderThickness; break;
            case Control c: bordaOriginal = c.BorderBrush; espessuraOriginal = c.BorderThickness; break;
        }
        if (bordaOriginal is null) return;

        var destaque = new SolidColorBrush(UiKit.Warn);
        var passos = 0;
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(420);
        timer.IsRepeating = true;
        timer.Tick += (_, _) =>
        {
            passos++;
            var aceso = passos % 2 == 1;
            var cor = aceso ? destaque : bordaOriginal;
            var espessura = aceso ? new Thickness(2) : espessuraOriginal;

            switch (alvo)
            {
                case Border b: b.BorderBrush = cor; b.BorderThickness = espessura; break;
                case Control c: c.BorderBrush = cor; c.BorderThickness = espessura; break;
            }

            if (passos < 6) return;
            timer.Stop();
        };
        timer.Start();
    }

    private static string Truncate(string s, int max) => string.IsNullOrEmpty(s) || s.Length <= max ? s : s[..max] + "…";

    private static void OpenPath(string path)
    {
        try
        {
            if (File.Exists(path) || Directory.Exists(path))
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
            else
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.GetDirectoryName(path)!) { UseShellExecute = true });
        }
        catch (Exception ex) { AppPaths.Log("OpenPath: " + ex.Message); }
    }

    // ================================================================== configurações
    private void ShowSettings()
    {
        ContentPanel.Children.Clear();
        AddPageHeader("Configurações", "Preferências do aplicativo. Valem para todas as ferramentas.");

        // atalho — a captura só acontece depois de o usuário armar ("Definir atalho").
        // Assim uma tecla perdida com o campo focado não troca o atalho global sem querer.
        var hotkeyPanel = new StackPanel { Spacing = 8 };
        var hotkeyStatus = Muted("");

        var hotkeyBox = new TextBox
        {
            IsReadOnly = true,
            Width = 300,
            Text = App.Settings.Hotkey,
            PlaceholderText = "atalho atual",
            FontFamily = new FontFamily("Consolas")
        };

        var armButton = new Button { Content = "Definir atalho" };
        var armed = false;

        void SetArmed(bool on)
        {
            armed = on;
            armButton.Content = on ? "pressione a combinação… (Esc cancela)" : "Definir atalho";
            if (on)
            {
                hotkeyStatus.Text = "captura armada — pressione a combinação agora";
                hotkeyBox.Focus(FocusState.Programmatic);
            }
        }

        armButton.Click += (_, _) => SetArmed(true);

        static bool IsDown(VirtualKey key) =>
            InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

        static bool IsModifier(VirtualKey key) => key is VirtualKey.Control or VirtualKey.Shift or VirtualKey.Menu
            or VirtualKey.LeftWindows or VirtualKey.RightWindows;

        static string KeyName(VirtualKey key)
        {
            var v = (int)key;
            if (v is >= 0x30 and <= 0x39) return ((char)v).ToString();   // 0-9
            if (v is >= 0x41 and <= 0x5A) return ((char)v).ToString();   // A-Z
            if (v is >= 0x70 and <= 0x87) return "F" + (v - 0x6F);       // F1-F24
            return key switch
            {
                VirtualKey.Space => "Space",
                VirtualKey.Enter => "Enter",
                VirtualKey.Tab => "Tab",
                VirtualKey.Escape => "Escape",
                VirtualKey.Back => "Backspace",
                VirtualKey.Insert => "Insert",
                VirtualKey.Delete => "Delete",
                VirtualKey.Home => "Home",
                VirtualKey.End => "End",
                VirtualKey.PageUp => "PageUp",
                VirtualKey.PageDown => "PageDown",
                VirtualKey.Left => "Left",
                VirtualKey.Up => "Up",
                VirtualKey.Right => "Right",
                VirtualKey.Down => "Down",
                _ => key.ToString()
            };
        }

        static string ModifiersOnly()
        {
            var parts = new List<string>();
            if (IsDown(VirtualKey.Control)) parts.Add("Ctrl");
            if (IsDown(VirtualKey.Menu)) parts.Add("Alt");
            if (IsDown(VirtualKey.Shift)) parts.Add("Shift");
            if (IsDown(VirtualKey.LeftWindows) || IsDown(VirtualKey.RightWindows)) parts.Add("Win");
            return string.Join("+", parts);
        }

        static string ComboFor(VirtualKey finalKey)
        {
            var mods = ModifiersOnly();
            return mods.Length > 0 ? mods + "+" + KeyName(finalKey) : KeyName(finalKey);
        }

        hotkeyBox.GotFocus += (_, _) =>
        {
            if (armed) hotkeyStatus.Text = "captura armada — pressione a combinação agora";
        };

        hotkeyBox.LostFocus += (_, _) =>
        {
            if (armed)
            {
                SetArmed(false);
                hotkeyStatus.Text = "captura cancelada (o campo perdeu o foco)";
            }
        };

        hotkeyBox.KeyDown += (_, e) =>
        {
            if (!armed) return; // tecla perdida não troca o atalho global

            if (IsModifier(e.Key))
            {
                e.Handled = true;
                var mods = ModifiersOnly();
                hotkeyBox.Text = mods.Length > 0 ? mods + " + …" : "";
                return;
            }

            if (e.Key == VirtualKey.Escape)
            {
                e.Handled = true;
                hotkeyBox.Text = App.Settings.Hotkey;
                hotkeyStatus.Text = "captura cancelada";
                SetArmed(false);
                return;
            }

            e.Handled = true;
            var combo = ComboFor(e.Key);
            AppPaths.Log($"captura: key={e.Key} ({(int)e.Key}) mods=[{ModifiersOnly()}] combo={combo}");
            var hasModifier = combo.Contains("Ctrl+") || combo.Contains("Alt+") || combo.Contains("Shift+") || combo.Contains("Win+");
            if (!hasModifier)
            {
                hotkeyStatus.Text = "use Ctrl, Alt, Shift ou Win junto com a tecla";
                hotkeyBox.Text = App.Settings.Hotkey;
                return;
            }

            if (App.ApplyHotkey(combo, out var error))
            {
                hotkeyBox.Text = combo;
                hotkeyStatus.Text = $"atalho ativo: {combo}";
                AppPaths.Log("atalho global definido pelo usuário: " + combo);
                UpdateHotkeyHint();
            }
            else
            {
                hotkeyBox.Text = App.Settings.Hotkey;
                hotkeyStatus.Text = error + " O atalho anterior continua valendo.";
                AppPaths.Log("atalho recusado pelo Windows: " + combo);
            }
            SetArmed(false);
        };

        _armHotkeyCapture = SetArmed;

        var armRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        armRow.Children.Add(hotkeyBox);
        armRow.Children.Add(armButton);
        hotkeyPanel.Children.Add(armRow);
        hotkeyPanel.Children.Add(hotkeyStatus);
        hotkeyPanel.Children.Add(Muted("Clique em \"Definir atalho\" e pressione a combinação — ela é gravada na hora. Evite Alt+Espaço (PowerToys Run) e Win+Alt+Espaço (Paleta de Comandos)."));
        AddBlock("Atalho de ativação", hotkeyPanel);

        // aviso
        var toastPanel = new StackPanel { Spacing = 8 };
        var toastRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        var secondsBox = new NumberBox
        {
            Value = App.Settings.ToastSeconds,
            Minimum = 4,
            Maximum = 120,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
            Width = 140
        };
        var saveToast = new Button { Content = "Salvar" };
        saveToast.Click += (_, _) =>
        {
            App.Settings.ToastSeconds = (int)Math.Clamp(secondsBox.Value, 4, 120);
            SettingsService.Save();
        };
        toastRow.Children.Add(secondsBox);
        toastRow.Children.Add(saveToast);
        toastPanel.Children.Add(toastRow);
        toastPanel.Children.Add(Muted("Segundos que o aviso de resultado fica na tela antes de fechar sozinho."));
        AddBlock("Aviso de resultado", toastPanel);

        // início com o Windows
        var startupPanel = new StackPanel { Spacing = 8 };
        var startupToggle = new ToggleSwitch
        {
            Header = "Iniciar com o Windows",
            IsOn = StartupShortcut.Exists(),
            OnContent = "ligado",
            OffContent = "desligado"
        };
        var startupStatus = Muted("");
        startupStatus.Visibility = Visibility.Collapsed;   // só aparece depois de mexer no toggle
        startupToggle.Toggled += (_, _) =>
        {
            var error = StartupShortcut.Set(startupToggle.IsOn);
            startupStatus.Visibility = Visibility.Visible;
            startupStatus.Text = error ?? (startupToggle.IsOn ? "atalho criado na pasta Inicializar" : "atalho removido");
        };
        startupPanel.Children.Add(startupToggle);
        startupPanel.Children.Add(startupStatus);
        // CX-GLB-001: o caminho do atalho é comentário extra (o texto vem de StartupShortcut.Location,
        // que já é ".lnk" — o ".ink" era typo em documento, não no código).
        AddExtra(startupPanel, StartupShortcut.Location);
        AddBlock("Inicialização", startupPanel);

        // aparência
        var themePanel = new StackPanel { Spacing = 8 };
        var themeCombo = new ComboBox { Width = 220 };
        foreach (var item in new[] { "Escuro", "Claro", "Sistema" }) themeCombo.Items.Add(item);
        themeCombo.SelectedItem = App.Settings.Theme;
        themeCombo.SelectionChanged += (_, _) =>
        {
            if (themeCombo.SelectedItem is string theme)
            {
                App.Settings.Theme = theme;
                SettingsService.Save();

                // Troca completa (janela + página + janelas flutuantes) fora deste evento
                ThemeService.Apply();
            }
        };
        themePanel.Children.Add(themeCombo);
        AddExtra(themePanel, "O tema vale para todas as janelas do HUB (principal, busca rápida, aviso e consulta).");
        AddBlock("Aparência", themePanel);

        // CFG-005: o botão que decide se os textos de ajuda técnica aparecem. Alternar REDESENHA a
        // página (os elementos são criados na montagem) — e o redesenho vai para a fila porque destruir
        // o próprio ToggleSwitch dentro do evento dele é pedir encrenca.
        var extrasPanel = new StackPanel { Spacing = 8 };
        var extrasToggle = new ToggleSwitch
        {
            Header = "Comentários extras",
            IsOn = App.Settings.ShowExtras,
            OnContent = "ligado",
            OffContent = "desligado"
        };
        extrasToggle.Toggled += (_, _) =>
        {
            App.Settings.ShowExtras = extrasToggle.IsOn;
            SettingsService.Save();
            DispatcherQueue.TryEnqueue(RenderSelectedPage);
        };
        // UI-007: lembrar (ou nao) a posicao arrastada dos popups
        var janelasPanel = new StackPanel { Spacing = 8 };
        var lembrarToggle = new ToggleSwitch
        {
            Header = "Lembrar a posição do aviso de resultado e do painel de consulta",
            IsOn = App.Settings.RememberPopupPosition,
            OnContent = "lembra",
            OffContent = "não lembra"
        };
        lembrarToggle.Toggled += (_, _) =>
        {
            App.Settings.RememberPopupPosition = lembrarToggle.IsOn;
            if (!lembrarToggle.IsOn) App.Settings.PopupPositions.Clear();
            SettingsService.Save();
            AppPaths.Log($"janelas: lembrar posição = {(lembrarToggle.IsOn ? "sim" : "não")}");
        };
        janelasPanel.Children.Add(lembrarToggle);
        janelasPanel.Children.Add(Muted(
            "Ligado, o aviso e o painel de consulta reabrem onde você deixou; desligado, abrem sempre na " +
            "posição padrão. Arrastar pela barra superior funciona nos dois casos; a janela fica sempre " +
            "dentro da área de trabalho."));
        AddBlock("Janelas", janelasPanel);

        extrasPanel.Children.Add(extrasToggle);
        extrasPanel.Children.Add(Muted("Mostra os textos de ajuda técnica (caminhos de arquivo, detalhes de implementação e dicas). Desligado, a tela fica só com o que é preciso para operar as ferramentas."));
        AddBlock("Comentários extras", extrasPanel);

        // dados e ferramentas
        var dataPanel = new StackPanel { Spacing = 8 };
        var dataRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var openData = new Button { Content = "Abrir pasta de dados" };
        openData.Click += (_, _) => OpenPath(AppPaths.DataDir);
        var openTools = new Button { Content = "Abrir pasta de ferramentas" };
        openTools.Click += (_, _) => OpenPath(AppPaths.ToolsDir);
        var reload = new Button { Content = "Recarregar ferramentas" };
        reload.Click += (_, _) => App.ReloadCatalog();
        dataRow.Children.Add(openData);
        dataRow.Children.Add(openTools);
        dataRow.Children.Add(reload);
        dataPanel.Children.Add(dataRow);
        // CX-GLB-003: os três textos desta seção saíram de vez (decisão do dono: "todos"). Ficam só os
        // botões. O que saiu: "Ferramentas do usuário: <pasta>", "Dados: <pasta>" e
        // "Lista de NMs: <resumo>".
        AddBlock("Dados e ferramentas", dataPanel);

        // histórico
        var historyPanel = new StackPanel { Spacing = 8 };
        var historyToggle = new ToggleSwitch
        {
            Header = "Manter histórico de execuções",
            IsOn = App.Settings.KeepHistory,
            OnContent = "ligado",
            OffContent = "desligado"
        };
        historyToggle.Toggled += (_, _) =>
        {
            App.Settings.KeepHistory = historyToggle.IsOn;
            SettingsService.Save();
        };
        var clearHistory = new Button { Content = "Apagar histórico" };
        clearHistory.Click += (_, _) => { try { File.Delete(AppPaths.HistoryFile); } catch { } };
        historyPanel.Children.Add(historyToggle);
        historyPanel.Children.Add(clearHistory);
        AddBlock("Histórico", historyPanel);

        // icone da bandeja (CFG-004) com o MESMO componente do CFG-009: toggle a esquerda, rotulo do
        // estado a direita e subtitulo descrevendo o estado escolhido.
        var trayPanel = new StackPanel { Spacing = 8 };
        trayPanel.Children.Add(ToggleEstado(
            ligado: SettingsService.TrayLeftClickActionFor() == "search",
            rotuloDesligado: "Abrir janela principal",
            rotuloLigado: "Abrir busca rápida",
            subDesligado: "O clique esquerdo no ícone da bandeja abre a janela principal do Analista HUB.",
            subLigado: "O clique esquerdo no ícone da bandeja abre a busca rápida.",
            nomeAcessivel: "Clique esquerdo no ícone da bandeja",
            aoMudar: ligado =>
            {
                App.Settings.TrayLeftClickAction = ligado ? "search" : "window";
                SettingsService.Save();
                App.Tray?.SetTooltip(App.TooltipBandeja());
                AppPaths.Log("bandeja: clique esquerdo = " + App.Settings.TrayLeftClickAction);
            }));
        trayPanel.Children.Add(Muted(
            "O clique direito continua abrindo o menu (Restaurar / Sair). O duplo clique faz o mesmo " +
            "que o clique esquerdo."));
        AddBlock("Ícone da bandeja", trayPanel);

        // busca rápida (HUD)
        var hudPanel = new StackPanel { Spacing = 8 };
        var countToggle = new ToggleSwitch
        {
            Header = "Ocultar contagem de ferramentas",
            IsOn = App.Settings.HideToolCount,
            OnContent = "oculta",
            OffContent = "mostra"
        };
        countToggle.Toggled += (_, _) =>
        {
            App.Settings.HideToolCount = countToggle.IsOn;
            SettingsService.Save();
        };
        hudPanel.Children.Add(countToggle);

        // SQ-002: fechar ao clicar fora (padrão ligado)
        var outsideToggle = new ToggleSwitch
        {
            Header = "Fechar a busca ao clicar fora",
            IsOn = App.Settings.HudCloseOnClickOutside,
            OnContent = "fecha",
            OffContent = "continua aberta"
        };
        outsideToggle.Toggled += (_, _) =>
        {
            App.Settings.HudCloseOnClickOutside = outsideToggle.IsOn;
            SettingsService.Save();
        };
        hudPanel.Children.Add(outsideToggle);
        hudPanel.Children.Add(Muted(
            "Vale para o rodapé da busca rápida (Ctrl+Alt+Space). A contagem continua aparecendo quando " +
            "nenhuma ferramenta é encontrada — ali o número é o próprio aviso."));
        AddBlock("Busca rápida", hudPanel);

        // ping do destino (NET-001): espera entre a última tecla e o ping, e timeout do pacote
        var pingPanel = new StackPanel { Spacing = 8 };
        var pingRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        var debounceBox = new NumberBox
        {
            Header = "Espera depois da última tecla (ms)",
            Value = App.Settings.PingDebounceMs,
            Minimum = 100,
            Maximum = 2000,
            SmallChange = 50,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
            Width = 230
        };
        var pingTimeoutBox = new NumberBox
        {
            Header = "Tempo máximo por pacote (ms)",
            Value = App.Settings.PingTimeoutMs,
            Minimum = 200,
            Maximum = 5000,
            SmallChange = 100,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
            Width = 210
        };
        var savePing = new Button { Content = "Salvar", VerticalAlignment = VerticalAlignment.Bottom };
        savePing.Click += (_, _) =>
        {
            App.Settings.PingDebounceMs = (int)Math.Clamp(
                double.IsNaN(debounceBox.Value) ? 400 : debounceBox.Value, 100, 2000);
            App.Settings.PingTimeoutMs = (int)Math.Clamp(
                double.IsNaN(pingTimeoutBox.Value) ? 1000 : pingTimeoutBox.Value, 200, 5000);
            SettingsService.Save();
        };
        pingRow.Children.Add(debounceBox);
        pingRow.Children.Add(pingTimeoutBox);
        pingRow.Children.Add(savePing);
        pingPanel.Children.Add(pingRow);
        pingPanel.Children.Add(Muted(
            "Vale para campos de IP que declaram ping (ex.: :mkt). Cada consulta admite até 100 pings; " +
            "reabra a ferramenta para reiniciar a contagem."));
        AddBlock("Ping do destino", pingPanel);

        // MKT-004: tamanho global dos ícones das ferramentas, com preview ao vivo
        var iconPanel = new StackPanel { Spacing = 8 };
        var iconCombo = new ComboBox { Width = 220 };
        iconCombo.Items.Add("Pequeno");
        iconCombo.Items.Add("Médio (padrão)");
        iconCombo.Items.Add("Grande");
        iconCombo.SelectedIndex = App.Settings.IconScale switch
        {
            < 0.9 => 0,
            > 1.1 => 2,
            _ => 1
        };

        var iconPreview = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            VerticalAlignment = VerticalAlignment.Center
        };

        void RenderIconPreview()
        {
            iconPreview.Children.Clear();
            var amostra = App.Catalog.Tools.FirstOrDefault(t => !t.IsBroken);
            if (amostra is null) return;

            iconPreview.Children.Add(ToolIcons.Create(amostra, 18, 14));
            iconPreview.Children.Add(new TextBlock
            {
                Text = $"{amostra.Name} — assim fica o ícone nas listas",
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 12.5
            });
        }
        RenderIconPreview();

        iconCombo.SelectionChanged += (_, _) =>
        {
            App.Settings.IconScale = iconCombo.SelectedIndex switch { 0 => 0.8, 2 => 1.3, _ => 1.0 };
            SettingsService.Save();
            RenderIconPreview();       // preview muda no mesmo gesto
            RebuildNav();              // menu lateral reflete na hora
            HudController.Rebuild();   // a busca rápida é recriada na próxima abertura
            AppPaths.Log($"ícones: escala {App.Settings.IconScale:0.0}");
        };

        var iconRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        iconRow.Children.Add(iconCombo);
        iconRow.Children.Add(iconPreview);
        iconPanel.Children.Add(iconRow);
        iconPanel.Children.Add(Muted("Vale para todas as ferramentas: menu lateral, página inicial, busca rápida e aviso de resultado."));
        AddBlock("Ícones", iconPanel);

        // atualizações — UPD-001 (revisado): UM fluxo, um botão. A notificação automática usa o mesmo
        // UpdateFlow, então Configurações e aviso nunca mostram estados diferentes (decisão (A)).
        var updatePanel = new StackPanel { Spacing = 8 };
        var updateVersion = Muted($"Versão instalada: v{UpdateService.CurrentVersion}");
        var updateStatus = Muted("");

        // "o que mudou": as notas vêm do canal de atualização e o texto completo vai no pacote
        var updateNotesText = new TextBlock
        {
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 17
        };
        var updateNotes = new ScrollViewer
        {
            Content = updateNotesText,
            MaxHeight = 190,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Visibility = Visibility.Collapsed,
            Padding = new Thickness(12, 8, 12, 8),
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(22, 255, 255, 255))
        };
        var updateBar = new ProgressBar
        {
            Minimum = 0, Maximum = 100, Value = 0, Width = 320,
            HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed
        };
        var updateRing = new ProgressRing
        {
            IsActive = false,
            Width = 18,
            Height = 18,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed
        };

        var updateRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        var checkNow = new Button
        {
            Content = "Buscar atualizações",
            Style = (Style)Application.Current.Resources["AccentButtonStyle"]
        };
        var whatsNew = new Button { Content = "O que mudou nesta versão" };
        updateRow.Children.Add(checkNow);
        updateRow.Children.Add(updateRing);
        updateRow.Children.Add(whatsNew);

        whatsNew.Click += async (_, _) =>
        {
            var texto = PatchNotes.SectionFor(UpdateService.CurrentVersion)
                        ?? "Não encontrei o PATCHLOG.md ao lado do programa.";
            // UPD-012: markdown de verdade (Markdig) — mesma renderizacao do aviso automatico
            var corpo = new ScrollViewer
            {
                Content = MarkdownView.Render(texto),
                MaxHeight = 420,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            var dialog = new ContentDialog
            {
                Title = $"O que mudou na v{UpdateService.CurrentVersion}",
                Content = corpo,
                CloseButtonText = "Fechar",
                XamlRoot = (Content as FrameworkElement)?.XamlRoot
            };
            try { await dialog.ShowAsync(); } catch (Exception ex) { AppPaths.Log("whatsNew: " + ex.Message); }
        };

        void RenderUpdate(UpdateState state)
        {
            updateStatus.Text = string.IsNullOrWhiteSpace(state.Channel)
                ? state.Message
                : $"{state.Message} (canal {state.Channel})";

            updateRing.IsActive = state.Busy;
            updateRing.Visibility = state.Busy ? Visibility.Visible : Visibility.Collapsed;

            var baixando = state.Stage is UpdateStage.Downloading or UpdateStage.Verifying;
            updateBar.Visibility = baixando ? Visibility.Visible : Visibility.Collapsed;
            updateBar.IsIndeterminate = false;
            if (baixando) updateBar.Value = Math.Round((state.Stage == UpdateStage.Verifying ? 1 : state.Fraction) * 100);

            checkNow.IsEnabled = !state.Busy;
            checkNow.Content = state.Stage switch
            {
                UpdateStage.Checking => "Verificando…",
                UpdateStage.Downloading => $"Baixando… {state.Fraction:P0}",
                UpdateStage.Verifying => "Conferindo…",
                UpdateStage.Ready => "Instalar",
                UpdateStage.Installing => "Instalando…",
                UpdateStage.Downgrade => "Instalar versão anterior…",
                UpdateStage.Failed => "Tentar novamente",
                _ => "Buscar atualizações"
            };

            var notas = UpdateService.LastCheck is { HasUpdate: true } check &&
                        !string.IsNullOrWhiteSpace(check.Notes)
                ? check.Notes!.Trim()
                : null;

            if (notas is not null)
            {
                updateNotesText.Text = $"O que muda na v{UpdateService.LastCheck!.LatestVersion}\n\n{notas}";
                updateNotes.Visibility = Visibility.Visible;
            }
            else
            {
                updateNotes.Visibility = Visibility.Collapsed;
            }
        }

        void StartUpdateFlow() => _ = UpdateFlow.StartAsync();

        // A página é reconstruída a cada navegação: solta o handler da montagem anterior antes de
        // assinar de novo — senão a tela antiga continuaria sendo atualizada (e a nova, não).
        if (_updateFlowHandler is not null) UpdateFlow.Changed -= _updateFlowHandler;
        _updateFlowHandler = RenderUpdate;
        UpdateFlow.Changed += _updateFlowHandler;

        checkNow.Click += async (_, _) =>
        {
            // Botão único (UPD-001 revisado): "Instalar" só age com pacote baixado E conferido.
            if (UpdateFlow.Current.CanInstall)
            {
                UpdateFlow.InstallAndRestart(out _);
                RenderUpdate(UpdateFlow.Current);
                return;
            }

            // UPD-004: voltar de canal não rebaixa sozinho — pergunta uma vez, com a versão na frente.
            if (UpdateFlow.Current.NeedsDowngradeConfirmation)
            {
                var alvo = UpdateFlow.Current.Version ?? "anterior";
                var confirmar = new ContentDialog
                {
                    Title = "Instalar uma versão anterior?",
                    Content = $"O canal escolhido tem a versão {alvo}, mais antiga que a instalada " +
                              $"({UpdateService.CurrentVersion}). Isso reverte o app para a versão do canal.",
                    PrimaryButtonText = $"Instalar {alvo}",
                    CloseButtonText = "Cancelar",
                    DefaultButton = ContentDialogButton.Close,
                    XamlRoot = (Content as FrameworkElement)?.XamlRoot
                };

                ContentDialogResult escolha;
                try { escolha = await confirmar.ShowAsync(); }
                catch (Exception ex)
                {
                    AppPaths.Log("update: confirmação de downgrade falhou — " + ex.Message);
                    escolha = ContentDialogResult.None;
                }

                if (escolha == ContentDialogResult.Primary)
                {
                    AppPaths.Log($"update: rebaixamento confirmado pelo usuário para {alvo}");
                    _ = UpdateFlow.StartAsync(allowDowngrade: true);
                }
                return;
            }

            StartUpdateFlow();
        };

        _runUpdateCheck = StartUpdateFlow;

        var autoCheckToggle = new ToggleSwitch
        {
            Header = "Procurar automaticamente (1x por dia)",
            IsOn = App.Settings.AutoCheckUpdates,
            OnContent = "ligado",
            OffContent = "desligado"
        };
        autoCheckToggle.Toggled += (_, _) =>
        {
            App.Settings.AutoCheckUpdates = autoCheckToggle.IsOn;
            SettingsService.Save();
        };

        // UPD-006: o padrão é instalar e reiniciar sozinho quando o download termina (decisão do 2.4).
        // Quem preferir o passo manual desliga aqui — sem esta opção a única saída seria editar
        // settings.json, e o comportamento automático pareceria imposto.
        var autoInstallToggle = new ToggleSwitch
        {
            Header = "Instalar e reiniciar ao terminar o download",
            IsOn = App.Settings.AutoInstallUpdate,
            OnContent = "ligado",
            OffContent = "desligado"
        };
        autoInstallToggle.Toggled += (_, _) =>
        {
            App.Settings.AutoInstallUpdate = autoInstallToggle.IsOn;
            SettingsService.Save();
            AppPaths.Log($"update: instalação automática = {(autoInstallToggle.IsOn ? "ligada" : "desligada")}");
        };

        updatePanel.Children.Add(updateVersion);
        updatePanel.Children.Add(updateRow);
        updatePanel.Children.Add(updateBar);
        updatePanel.Children.Add(updateStatus);
        updatePanel.Children.Add(updateNotes);
        updatePanel.Children.Add(autoCheckToggle);
        updatePanel.Children.Add(autoInstallToggle);

        // Diagnóstico sem abrir o log: qual canal a consulta usa de fato e de onde ele veio (UPD-004).
        // Declarados ANTES do combo porque o handler de troca os repinta — e um lambda não pode
        // capturar variável ainda não atribuída. Entram no painel depois do combo (ordem visual).
        var canalAtual = UpdateService.EffectiveBranch();
        var canalEmUso = Muted($"Canal em uso: {canalAtual.Name}.");
        var canalEfetivo = Extra($"Canal efetivo: {canalAtual.Name} · origem: {canalAtual.Source}.");

        void PintarCanal()
        {
            var atual = UpdateService.EffectiveBranch();
            canalEmUso.Text = $"Canal em uso: {atual.Name}.";
            if (canalEfetivo is not null) canalEfetivo.Text = $"Canal efetivo: {atual.Name} · origem: {atual.Source}.";
        }

        // Canal seguido pelo atualizador: main = estável (última release), beta = manifesto da branch.
        // Um único caminho de download para as duas: muda só a URL do manifesto; o pacote continua sendo
        // um arquivo só, conferido por SHA-256 antes de instalar.
        var branchCombo = new ComboBox { Header = "Branch de atualização", MinWidth = 240 };
        foreach (var b in UpdateService.BranchesConhecidas) branchCombo.Items.Add(b);
        branchCombo.SelectedItem = UpdateService.BranchesConhecidas.Contains(canalAtual.Name)
            ? canalAtual.Name
            : UpdateService.DefaultBranch;
        branchCombo.SelectionChanged += (_, _) =>
        {
            if (_repintandoCanal) return;   // a própria correção do combo não é uma escolha nova

            var escolhida = branchCombo.SelectedItem as string ?? UpdateService.DefaultBranch;
            if (string.Equals(escolhida, UpdateService.EffectiveBranch().Name, StringComparison.OrdinalIgnoreCase)) return;

            // UPD-004: um gesto grava a escolha (settings.json + config.local.json) e descarta o que era
            // do canal anterior — pacote baixado, "já avisei", resultado da última consulta.
            if (!UpdateService.TrySetChannel(escolhida, out var canal, out var erro))
            {
                AppPaths.Log("atualização: troca de canal recusada — " + erro);
                // UPD-009: recusar não é motivo para reconstruir a página. Só devolve o combo ao canal
                // que continua valendo — o resto da tela (scroll, foco, textos) fica onde está.
                _repintandoCanal = true;
                try { branchCombo.SelectedItem = UpdateService.EffectiveBranch().Name; }
                finally { _repintandoCanal = false; }
                PintarCanal();
                return;
            }

            AppPaths.Log("atualização: branch = " + canal + " (escolha gravada; nada do canal anterior foi mantido)");
            UpdateFlow.Reset();

            // UPD-009: a troca de canal só muda DE TEXTO. Antes daqui saía um RenderSelectedPage(), que
            // limpa o ContentPanel inteiro e força o scroll para o topo (RenderSelectedPage) — a página
            // saltava sozinha e foco/seleção morriam no meio do gesto. Repintar só os rótulos do canal
            // mantém a posição do scroll e o foco no próprio combo.
            PintarCanal();
        };
        updatePanel.Children.Add(branchCombo);
        // UPD-009: porta única do gesto de troca de canal — o modo de teste usa esta mesma ação.
        _trocarCanal = canal => branchCombo.SelectedItem = canal;
        updatePanel.Children.Add(canalEmUso);
        if (canalEfetivo is not null) updatePanel.Children.Add(canalEfetivo);

        AddExtra(updatePanel, "main acompanha a versão estável publicada; beta acompanha o latest.json da branch beta (testes). O download é o mesmo nos dois: um arquivo, conferido por SHA-256 antes de instalar.");

        // CX-GLB-004 / CFG-006: o texto diz o que acontece de verdade (UPD-002: GitHub primário, GitLab
        // só como fallback) e é comentário extra.
        var cadeia = string.Join(" → ", UpdateService.Channels().Select(c => c.Name));
        AddExtra(updatePanel, $"Canais: {cadeia}. O GitHub é o primário; o GitLab só entra se o primário falhar. Configuráveis em config.local.json: {UpdateService.GitHubRepoKey} / {UpdateService.GitLabRepoKey} / {UpdateService.ChannelKey}.");
        // A URL completa de cada tentativa fica no hub.log (e no `--update-channels`): aqui só o atalho.
        AddExtra(updatePanel, "URL consultada em cada tentativa: veja o log.");
        updatePanel.Children.Add(Muted("A troca de versão fecha o app, substitui a pasta do programa e abre de novo. Se a versão nova não abrir, a anterior volta sozinha."));
        AddBlock("Atualizações", updatePanel);
        RenderUpdate(UpdateFlow.SyncFromDisk());

        // SIG-001: assinatura local das ferramentas (satisfaz a política de execução do PowerShell)
        var assinaturaPanel = new StackPanel { Spacing = 8 };
        var assinaturaStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        var assinaturaDetalhe = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 11, Opacity = 0.75 };

        void MostrarAssinatura(AssinaturaEstado? estado)
        {
            var status = estado?.Status ?? "ausente";
            assinaturaStatus.Text = status switch
            {
                "ok" => "ativa",
                "ausente" => "ausente",
                "invalida" => "inválida",
                "politica_bloqueia" => "bloqueada pela política",
                "somente_leitura" => "somente leitura (quem assina é o instalador)",
                _ => status
            } + (estado is null ? "" : $" · {estado.Motivo}");

            var linhas = new List<string>();
            if (estado is not null && estado.Thumbprint.Length > 0)
                linhas.Add($"impressão digital {estado.ThumbprintCurto} · válido até {estado.ValidoAte}");
            if (estado is not null && estado.Politica.Length > 0)
                linhas.Add($"política de execução: {estado.Politica}");
            linhas.Add("Assinatura local satisfaz a política de execução do PowerShell — não é prova de autoria.");
            assinaturaDetalhe.Text = string.Join(Environment.NewLine, linhas);
            assinaturaDetalhe.Visibility = Visibility.Visible;
        }

        MostrarAssinatura(ToolSigning.LerEstado());

        var reassinar = new Button { Content = "Reassinar ferramentas" };
        reassinar.Click += (_, _) =>
        {
            reassinar.IsEnabled = false;
            assinaturaStatus.Text = "assinando os scripts…";
            _ = Task.Run(() =>
            {
                var estado = ToolSigning.Ensure(forcar: true);
                DispatcherQueue.TryEnqueue(() =>
                {
                    MostrarAssinatura(estado);
                    reassinar.IsEnabled = true;
                });
            });
        };

        assinaturaPanel.Children.Add(assinaturaStatus);
        assinaturaPanel.Children.Add(assinaturaDetalhe);
        assinaturaPanel.Children.Add(reassinar);
        // CX-GLB-005: "Assinatura local" é detalhe de implementação — com extras desligados a seção não
        // entra na página. (A assinatura continua acontecendo sozinha no start; o botão é conveniência.)
        if (App.Settings.ShowExtras) AddBlock("Assinatura local", assinaturaPanel);

        // sobre
        var about = new StackPanel { Spacing = 6 };
        var version = typeof(App).Assembly.GetName().Version?.ToString(3) ?? "0.1.0";
        about.Children.Add(Muted($"Analista Hub {version} · Windows App SDK + WinUI 3 · sem administrador"));
        about.Children.Add(Muted("Ferramentas são scripts; o HUB só orquestra entrada, execução e apresentação."));
        var log = new Button { Content = "Abrir log" };
        log.Click += (_, _) => OpenPath(AppPaths.LogFile);
        about.Children.Add(log);
        AddBlock("Sobre", about);
    }
}

/// <summary>Atalho na pasta Inicializar (Task Scheduler com gatilho de boot é negado nesta máquina).</summary>
public static class StartupShortcut
{
    private const string FileName = "Analista Hub.lnk";

    public static string Location =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), FileName);

    public static bool Exists() => File.Exists(Location);

    public static string? Set(bool enable)
    {
        try
        {
            if (!enable)
            {
                if (File.Exists(Location)) File.Delete(Location);
                return null;
            }

            var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "AnalistaHub.exe");
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type is null) return "WScript.Shell indisponível nesta máquina.";
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic shortcut = shell.CreateShortcut(Location);
            shortcut.TargetPath = exe;
            shortcut.WorkingDirectory = Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory;
            if (File.Exists(AppPaths.IconFile)) shortcut.IconLocation = AppPaths.IconFile;
            shortcut.Description = "Analista Hub";
            shortcut.Save();
            return null;
        }
        catch (Exception ex)
        {
            AppPaths.Log("startup shortcut: " + ex.Message);
            return "Não foi possível criar o atalho: " + ex.Message;
        }
    }
}
