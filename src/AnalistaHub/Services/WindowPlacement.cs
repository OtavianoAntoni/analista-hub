using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;

namespace AnalistaHub.Services;

/// <summary>
/// UI-007 — posição dos popups.
///
/// O aviso de resultado (<see cref="Views.ToastHud"/>) e o painel da Consulta SSE
/// (<see cref="Views.ConsultaSseWindow"/>) podem ser arrastados pela barra superior. Regras do
/// dono (15/12/2026):
///   • a janela fica SEMPRE dentro da área de trabalho (prende ao soltar);
///   • a posição só é lembrada entre sessões se a preferência "Lembrar posição das janelas"
///     estiver ligada; desligada, todo popup abre na posição padrão;
///   • a busca rápida (CommandHud) fica de fora — ela nasce centrada a cada invocação.
/// </summary>
public static class WindowPlacement
{
    /// <summary>
    /// Posiciona o popup: restaura a posição lembrada (quando a preferência está ligada e há uma
    /// gravada) ou chama a posição padrão, prende na área de trabalho e, se for o caso, memoriza.
    /// </summary>
    public static void Posicionar(Window janela, string chave, Action posicaoPadrao)
    {
        try
        {
            if (App.Settings.RememberPopupPosition && TentarRestaurar(janela, chave)) return;
            posicaoPadrao();
            Presa(janela);
            if (App.Settings.RememberPopupPosition) Guardar(janela, chave);
        }
        catch (Exception ex) { AppPaths.Log("posição de janela: " + ex.Message); }
    }

    /// <summary>Prende a janela inteira dentro da área de trabalho do monitor em que ela está.</summary>
    public static void Presa(Window janela)
    {
        try
        {
            var app = janela.AppWindow;
            var pos = app.Position;
            var size = app.Size;

            var centro = new Native.POINT { X = pos.X + size.Width / 2, Y = pos.Y + size.Height / 2 };
            var monitor = Native.MonitorFromPoint(centro, Native.MONITOR_DEFAULTTONEAREST);
            var info = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
            if (!Native.GetMonitorInfo(monitor, ref info)) return;

            var area = info.rcWork;
            var x = Math.Clamp(pos.X, area.Left, Math.Max(area.Left, area.Right - size.Width));
            var y = Math.Clamp(pos.Y, area.Top, Math.Max(area.Top, area.Bottom - size.Height));
            if (x != pos.X || y != pos.Y)
                app.Move(new Windows.Graphics.PointInt32(x, y));
        }
        catch (Exception ex) { AppPaths.Log("posição de janela (prender): " + ex.Message); }
    }

    /// <summary>Grava a posição atual — só quando a preferência está ligada.</summary>
    public static void Lembrar(Window janela, string chave)
    {
        if (!App.Settings.RememberPopupPosition) return;
        Guardar(janela, chave);
    }

    private static bool TentarRestaurar(Window janela, string chave)
    {
        if (!App.Settings.PopupPositions.TryGetValue(chave, out var texto)) return false;
        var partes = (texto ?? "").Split(',');
        if (partes.Length != 2 || !int.TryParse(partes[0], out var x) || !int.TryParse(partes[1], out var y))
            return false;

        janela.AppWindow.Move(new Windows.Graphics.PointInt32(x, y));
        Presa(janela);
        AppPaths.Log($"popup «{chave}»: posição lembrada restaurada em {x},{y}");
        return true;
    }

    private static void Guardar(Window janela, string chave)
    {
        var p = janela.AppWindow.Position;
        App.Settings.PopupPositions[chave] = $"{p.X},{p.Y}";
        SettingsService.Save();
    }
}

/// <summary>Arrasto de janela sem moldura pela barra superior (pointer capture + AppWindow.Move).</summary>
public static class JanelaArrasto
{
    public static void Habilitar(Window janela, FrameworkElement alca, string chave)
    {
        var arrastando = false;
        var inicioX = 0;
        var inicioY = 0;
        var cursorX = 0;
        var cursorY = 0;

        alca.PointerPressed += (s, e) =>
        {
            if (!e.GetCurrentPoint(alca).Properties.IsLeftButtonPressed) return;
            try { alca.CapturePointer(e.Pointer); } catch { }
            arrastando = true;
            inicioX = janela.AppWindow.Position.X;
            inicioY = janela.AppWindow.Position.Y;
            Native.GetCursorPos(out var pt);
            cursorX = pt.X;
            cursorY = pt.Y;
            e.Handled = true;
        };

        alca.PointerMoved += (s, e) =>
        {
            if (!arrastando) return;
            Native.GetCursorPos(out var pt);
            // GetCursorPos e AppWindow.Position estão os dois em pixels físicos: a conta vale em
            // qualquer escala de DPI.
            janela.AppWindow.Move(new Windows.Graphics.PointInt32(
                inicioX + (pt.X - cursorX), inicioY + (pt.Y - cursorY)));
            e.Handled = true;
        };

        void Soltar(PointerRoutedEventArgs e)
        {
            if (!arrastando) return;
            arrastando = false;
            try { alca.ReleasePointerCapture(e.Pointer); } catch { }
            WindowPlacement.Presa(janela);
            WindowPlacement.Lembrar(janela, chave);
            e.Handled = true;
        }

        alca.PointerReleased += (s, e) => Soltar(e);
        alca.PointerCaptureLost += (s, e) =>
        {
            if (!arrastando) return;
            arrastando = false;
            WindowPlacement.Presa(janela);
            WindowPlacement.Lembrar(janela, chave);
        };
    }
}
