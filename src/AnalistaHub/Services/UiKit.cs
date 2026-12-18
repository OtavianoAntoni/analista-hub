using System.Runtime.InteropServices;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace AnalistaHub.Services;

/// <summary>Aparência e posicionamento das janelas flutuantes (HUD e aviso).</summary>
public static class UiKit
{
    public static IntPtr Hwnd(Window window) => WinRT.Interop.WindowNative.GetWindowHandle(window);

    /// <summary>
    /// HWND da janela, ou zero quando o Windows ainda não a criou (janela recém-construída no mesmo
    /// ciclo). Evita NullReferenceException de <see cref="Hwnd"/> em quem só quer medir DPI/posição.
    /// </summary>
    public static IntPtr HwndSafe(Window window)
    {
        try { return Hwnd(window); } catch { return IntPtr.Zero; }
    }

    public static double Scale(Window window)
    {
        var hwnd = HwndSafe(window);
        if (hwnd == IntPtr.Zero) return 1.0;      // janela ainda sem HWND: assume 100 % em vez de explodir
        var dpi = Native.GetDpiForWindow(hwnd);
        return dpi <= 0 ? 1.0 : dpi / 96.0;
    }

    /// <summary>Sem moldura, sempre no topo, fora do Alt+Tab, cantos arredondados e tema escuro.</summary>
    public static void MakeHudWindow(Window window, bool alwaysOnTop = true, bool hideFromAltTab = true)
    {
        try
        {
            var appWindow = window.AppWindow;
            var presenter = OverlappedPresenter.Create();
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = alwaysOnTop;
            appWindow.SetPresenter(presenter);
            if (hideFromAltTab) appWindow.IsShownInSwitchers = false;
            ApplyChrome(window, round: true);
            TrimFrame(window);
        }
        catch (Exception ex) { AppPaths.Log("MakeHudWindow: " + ex.Message); }
    }

    /// <summary>
    /// UI-005 — a "outline branca" em volta da busca rápida e das janelas das ferramentas.
    ///
    /// Não é borda de XAML: o Windows desenha uma moldura clara de 1px (3px a 125%) na área não
    /// cliente de toda janela sem título. No Windows 11 isso se resolve com DWMWA_BORDER_COLOR; no
    /// Windows 10 esse atributo não existe, então a saída é recortar a janela no retângulo do
    /// cliente — a moldura deixa de ser pintada e o conteúdo encosta na borda visível.
    ///
    /// Precisa ser chamado DEPOIS de cada redimensionamento (a região é em pixels da janela).
    /// </summary>
    public static void TrimFrame(Window window)
    {
        try
        {
            var hwnd = Hwnd(window);
            if (!Native.GetWindowRect(hwnd, out var janela)) return;
            if (!Native.GetClientRect(hwnd, out var cliente)) return;
            if (cliente.Right < 16 || cliente.Bottom < 16) return;

            // moldura simétrica: o cliente começa no meio da diferença entre janela e cliente
            var dx = (janela.Right - janela.Left - cliente.Right) / 2;
            var dy = (janela.Bottom - janela.Top - cliente.Bottom) / 2;
            if (dx <= 0 && dy <= 0) return;   // já sem moldura (Windows 11)

            var regiao = Native.CreateRectRgn(dx, dy, dx + cliente.Right, dy + cliente.Bottom);
            if (regiao == IntPtr.Zero) return;
            // SetWindowRgn assume a região em caso de sucesso; só liberamos quando ele recusa
            if (Native.SetWindowRgn(hwnd, regiao, true) == 0) Native.DeleteObject(regiao);
        }
        catch (Exception ex) { AppPaths.Log("TrimFrame: " + ex.Message); }
    }

    /// <summary>Cartão de conteúdo: branco no claro, grafite no escuro.</summary>
    public static Windows.UI.Color Card => EffectiveLight
        ? Windows.UI.Color.FromArgb(255, 255, 255, 255)
        : Windows.UI.Color.FromArgb(255, 0x23, 0x25, 0x2F);

    /// <summary>Traço de cartão/separador.</summary>
    public static Windows.UI.Color CardStroke => EffectiveLight
        ? Windows.UI.Color.FromArgb(31, 0, 0, 0)
        : Windows.UI.Color.FromArgb(51, 255, 255, 255);

    /// <summary>Fundo de página (a janela principal pinta o próprio fundo, não usa Mica).</summary>
    public static Windows.UI.Color Page => EffectiveLight
        ? Windows.UI.Color.FromArgb(255, 0xF7, 0xF8, 0xFA)
        : Windows.UI.Color.FromArgb(255, 0x1B, 0x1D, 0x26);

    /// <summary>
    /// Cores de estado para elementos criados em código. Em XAML vale o ThemeDictionaries; aqui a
    /// escolha é explícita porque não há SetResourceReference no WinUI 3.
    /// </summary>
    public static Windows.UI.Color Ok => EffectiveLight
        ? Windows.UI.Color.FromArgb(255, 0x1B, 0x6B, 0x3A)
        : Windows.UI.Color.FromArgb(255, 0x6C, 0xD6, 0x8A);

    public static Windows.UI.Color Warn => EffectiveLight
        ? Windows.UI.Color.FromArgb(255, 0x8A, 0x5A, 0x00)
        : Windows.UI.Color.FromArgb(255, 0xE8, 0xB8, 0x4B);

    public static Windows.UI.Color Bad => EffectiveLight
        ? Windows.UI.Color.FromArgb(255, 0xB4, 0x23, 0x2C)
        : Windows.UI.Color.FromArgb(255, 0xE8, 0x7A, 0x7A);

    /// <summary>
    /// MKT-004: cor de destaque do sufixo do valor (o "1" do SN). Laranja com contraste AA nos dois
    /// temas — no claro escurece, no escuro clareia.
    /// </summary>
    public static Windows.UI.Color Suffix => EffectiveLight
        ? Windows.UI.Color.FromArgb(255, 0xA8, 0x53, 0x00)
        : Windows.UI.Color.FromArgb(255, 0xF5, 0xA6, 0x23);

    public static Windows.UI.Color Unknown => EffectiveLight
        ? Windows.UI.Color.FromArgb(255, 0x55, 0x55, 0x55)
        : Windows.UI.Color.FromArgb(255, 0x8A, 0x8A, 0x8A);

    public static Windows.UI.Color DimText => EffectiveLight
        ? Windows.UI.Color.FromArgb(170, 0, 0, 0)
        : Windows.UI.Color.FromArgb(170, 255, 255, 255);

    public static Windows.UI.Color SubtleStroke => EffectiveLight
        ? Windows.UI.Color.FromArgb(60, 0, 0, 0)
        : Windows.UI.Color.FromArgb(60, 255, 255, 255);

    /// <summary>
    /// Tema efetivo do app: a preferência das Configurações, com "Sistema" resolvido pela
    /// configuração do Windows (AppsUseLightTheme).
    /// </summary>
    public static bool EffectiveLight => EffectiveTheme == ElementTheme.Light;

    public static ElementTheme EffectiveTheme => App.Settings.Theme switch
    {
        "Claro" => ElementTheme.Light,
        "Escuro" => ElementTheme.Dark,
        _ => SystemIsLight() ? ElementTheme.Light : ElementTheme.Dark
    };

    public static bool SystemIsLight()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var valor = key?.GetValue("AppsUseLightTheme");
            return valor is int i && i != 0;
        }
        catch { return false; }
    }

    /// <summary>
    /// Aplica o tema na raiz da janela. Precisa rodar ANTES de Activate: aplicar depois pisca.
    /// </summary>
    public static void ApplyTheme(FrameworkElement? root)
    {
        if (root is null) return;
        try
        {
            var tema = EffectiveTheme;
            root.RequestedTheme = tema;
            AppPaths.Log($"tema aplicado: {(tema == ElementTheme.Light ? "claro" : "escuro")} " +
                         $"(preferência \"{App.Settings.Theme}\")");
        }
        catch (Exception ex) { AppPaths.Log("ApplyTheme: " + ex.Message); }
    }

    /// <summary>
    /// Barra de título / moldura da janela no tom do tema. No escuro mantém a moldura escura do
    /// Windows 11; no claro desliga o modo escuro da moldura.
    /// </summary>
    public static void ApplyChrome(Window window, bool round)
    {
        try
        {
            var hwnd = Hwnd(window);
            var escuro = EffectiveLight ? 0 : 1;
            Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref escuro, sizeof(int));
            if (round)
            {
                var pref = Native.DWMWCP_ROUND;
                Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
            }
        }
        catch { }
    }

    /// <summary>
    /// OTDR-001 / VSC-003 — identidade da janela no Windows: barra de título, Alt+Tab e barra de
    /// tarefas leem o mesmo AppWindow, então ícone e título são definidos juntos aqui. O título é
    /// curto (sem o prefixo "Analista Hub —"); o cabeçalho interno da janela não é tocado (VSC-002).
    /// </summary>
    public static void ApplyWindowIdentity(Window window, string title)
    {
        window.Title = title;
        try
        {
            var icon = AppPaths.IconFile;
            if (System.IO.File.Exists(icon)) window.AppWindow.SetIcon(icon);
        }
        catch (Exception ex) { AppPaths.Log("UiKit.ApplyWindowIdentity: " + ex.Message); }
    }

    /// <summary>Mantido para chamadas antigas: moldura escura fixa.</summary>
    public static void ApplyDarkChrome(Window window, bool round)
    {
        try
        {
            var hwnd = Hwnd(window);
            var dark = 1;
            Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
            if (round)
            {
                var pref = Native.DWMWCP_ROUND;
                Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
            }
        }
        catch { }
    }

    public static void TryMica(Window window)
    {
        try { window.SystemBackdrop = new MicaBackdrop { Kind = MicaKind.BaseAlt }; }
        catch (Exception ex) { AppPaths.Log("mica indisponível: " + ex.Message); }
    }

    /// <summary>
    /// Força a janela a receber o foco. Sem isso o Windows mantém o foco no app anterior
    /// (trava de foreground) e o que o usuário digita cai no lugar errado.
    /// </summary>
    public static void ForceForeground(Window window)
    {
        try
        {
            var hwnd = Hwnd(window);
            var foreground = Native.GetForegroundWindow();
            if (foreground == hwnd) return;

            var foregroundThread = Native.GetWindowThreadProcessId(foreground, out _);
            var currentThread = Native.GetCurrentThreadId();
            var attached = foregroundThread != 0 && foregroundThread != currentThread &&
                           Native.AttachThreadInput(currentThread, foregroundThread, true);
            bool setOk;
            try
            {
                Native.BringWindowToTop(hwnd);
                setOk = Native.SetForegroundWindow(hwnd);
                Native.SetFocus(hwnd);
            }
            finally
            {
                if (attached) Native.AttachThreadInput(currentThread, foregroundThread, false);
            }

            var after = Native.GetForegroundWindow();
            if (after != hwnd)
            {
                // último recurso: força a janela para frente e para o topo
                Native.SwitchToThisWindow(hwnd, true);
                Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0,
                    Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                after = Native.GetForegroundWindow();
            }

            AppPaths.Log($"ForceForeground: hud={hwnd} antes={foreground} setfg={setOk} attach={attached} depois={after} ok={after == hwnd}");
        }
        catch (Exception ex) { AppPaths.Log("ForceForeground: " + ex.Message); }
    }

    public static (int Left, int Top, int Right, int Bottom) WorkAreaAtCursor()
    {
        Native.GetCursorPos(out var pt);
        var monitor = Native.MonitorFromPoint(pt, Native.MONITOR_DEFAULTTONEAREST);
        var info = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
        if (Native.GetMonitorInfo(monitor, ref info))
        {
            AppPaths.Log($"WorkAreaAtCursor: {info.rcWork.Right - info.rcWork.Left}x{info.rcWork.Bottom - info.rcWork.Top}");
            return (info.rcWork.Left, info.rcWork.Top, info.rcWork.Right, info.rcWork.Bottom);
        }
        AppPaths.Log("WorkAreaAtCursor: GetMonitorInfo falhou — usando 1920x1080");
        return (0, 0, 1920, 1080);
    }

    /// <summary>HUD: centrada na horizontal, ~12 % do topo do monitor onde está o cursor.</summary>
    public static void PlaceHud(Window window, double widthDip, double heightDip)
    {
        var scale = Scale(window);
        var (left, top, right, bottom) = WorkAreaAtCursor();
        var w = (int)Math.Round(widthDip * scale);
        var h = (int)Math.Round(heightDip * scale);
        var x = left + Math.Max(0, (right - left - w) / 2);
        var y = top + (int)Math.Round((bottom - top) * 0.12);
        window.AppWindow.MoveAndResize(new RectInt32(x, y, w, h));
        TrimFrame(window);
    }

    public static void PlaceHud(Window window, double widthDip, double heightDip, int x, int y)
    {
        var scale = Scale(window);
        window.AppWindow.MoveAndResize(new RectInt32(x, y,
            (int)Math.Round(widthDip * scale), (int)Math.Round(heightDip * scale)));
        TrimFrame(window);
    }

    /// <summary>Aviso: perto do cursor, preso à área útil do monitor.</summary>
    public static void PlaceNearCursor(Window window, double widthDip, double heightDip)
    {
        var scale = Scale(window);
        var (left, top, right, bottom) = WorkAreaAtCursor();
        Native.GetCursorPos(out var pt);

        var w = (int)Math.Round(widthDip * scale);
        var h = (int)Math.Round(heightDip * scale);
        var x = Math.Min(pt.X + 18, right - w - 8);
        var y = Math.Min(pt.Y + 18, bottom - h - 8);
        x = Math.Max(x, left + 8);
        y = Math.Max(y, top + 8);
        window.AppWindow.MoveAndResize(new RectInt32(x, y, w, h));
        TrimFrame(window);
    }

    public static void PlaceBottomRight(Window window, double widthDip, double heightDip)
    {
        var scale = Scale(window);
        var (left, top, right, bottom) = WorkAreaAtCursor();
        var w = (int)Math.Round(widthDip * scale);
        var h = (int)Math.Round(heightDip * scale);
        window.AppWindow.MoveAndResize(new RectInt32(right - w - 16, bottom - h - 16, w, h));
    }
}
