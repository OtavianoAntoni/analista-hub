using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;
using WinColor = Windows.UI.Color;

namespace AnalistaHub.Services;

/// <summary>
/// UI-006 — cor de destaque do Windows como token de tema, em toda a interface.
///
/// Regra do patch: toda cor usada para DESTACAR um elemento tem a cor de destaque do Windows como
/// referência; exceções (semânticos, marca, terceiros) ficam registradas em <c>docs/design/theme.md</c>.
///
/// Como funciona:
///   • a família de tokens (accent / accent-hover / accent-pressed / texto-sobre-accent / valor mono)
///     vive em <c>App.xaml</c> como <see cref="SolidColorBrush"/> mutáveis — os elementos já montados
///     seguram a MESMA instância, então trocar <c>Brush.Color</c> repinta a tela viva sem recriar nada;
///   • <see cref="Apply"/> recalcula a família a partir da cor do Windows (UISettings), ajusta o
///     contraste para AA contra o fundo do tema ativo e grava a cor nos brushes;
///   • quem avisa que a cor mudou é o Windows: <see cref="Watch"/> escuta
///     WM_DWMCOLORIZATIONCOLORCHANGED / WM_SETTINGCHANGE / WM_THEMECHANGED na janela principal.
///     Não há timer: o único disparo alternativo é ao ativar a janela (fallback barato).
/// </summary>
public static class AccentTheme
{
    /// <summary>Azul do HUB — reserva para quando o Windows não expõe a cor de destaque.</summary>
    public static readonly WinColor Reserva = WinColor.FromArgb(0xFF, 0x3F, 0xA7, 0xD6);

    /// <summary>Contraste mínimo para o destaque usado como TEXTO (WCAG AA, texto normal).</summary>
    private const double ContrasteAa = 4.5;

    /// <summary>
    /// Redução de saturação do destaque (pedido do dono em 15/12/2026): parte da saturação do
    /// Windows e reduz **7%** dela (HSL, fator 0.93). Antes foi testado um teto fixo de 24%, que
    /// deixou a cor fosca demais — voltou a saturação do sistema e ficou só a redução de 7%.
    /// </summary>
    private const double FatorSaturacao = 0.93;

    private static bool _relogio;
    /// <summary>Quantas instâncias de brush do WinUI foram corrigidas na última aplicação.</summary>
    public static int AchadosWinUI { get; private set; }                 // loga a próxima aplicação
    private static WinColor? _forcada;            // usado só pelo modo de teste (--accent-sim)
    private static string _ultimoResumo = "";

    // ---- brushes do App.xaml (instância única: repintar a cor repinta a tela) ----
    private const string ChaveAccent = "HubAccentBrush";
    private const string ChaveHover = "HubAccentHoverBrush";
    private const string ChavePressed = "HubAccentPressedBrush";
    private const string ChaveTexto = "HubTextOnAccentBrush";
    private const string ChaveMono = "HubMonoValue";

    /// <summary>Windows sem a cor exposta (ou leitura falhou): o HUB fica no azul de reserva.</summary>
    public static bool UsandoReserva { get; private set; }

    /// <summary>Cor do Windows como veio (antes do ajuste de contraste), para log e diagnóstico.</summary>
    public static WinColor CorDoSistema { get; private set; } = Reserva;

    /// <summary>Destaque efetivo (depois do ajuste AA) — o que está nos brushes.</summary>
    public static WinColor CorEfetiva { get; private set; } = Reserva;

    /// <summary>Contraste medido entre <see cref="CorEfetiva"/> e o fundo de cartão do tema ativo.</summary>
    public static double ContrasteEfetivo { get; private set; }

    /// <summary>true quando o ajuste de contraste mexeu na cor do Windows.</summary>
    public static bool Ajustado { get; private set; }

    /// <summary>Cor forçada em teste (--accent-sim "#RRGGBB"). Null = segue o Windows.</summary>
    public static void Forcar(WinColor? cor) => _forcada = cor;

    /// <summary>
    /// Lê a cor de destaque do Windows. <c>UISettings</c> é a mesma fonte que o Explorer usa por
    /// baixo; se a leitura falhar (ou vier preta/transparente), cai no registro do DWM e depois no
    /// azul de reserva — e registra no log qual caminho valeu.
    /// </summary>
    public static WinColor LerDoSistema(out bool reserva)
    {
        reserva = false;

        // 1) Registro do DWM primeiro: é onde as Configurações do Windows gravam a cor de destaque e
        //    a leitura é sempre fresca. A instância de UISettings reaproveitada devolvia a cor ANTIGA
        //    depois de WM_DWMCOLORIZATIONCOLORCHANGED — era o motivo de o app não acompanhar a troca.
        try
        {
            using var chave = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\DWM");
            if (chave?.GetValue("AccentColor") is int dw)
            {
                // AccentColor é 0xAABBGGRR
                var cor = WinColor.FromArgb(0xFF, (byte)(dw & 0xFF), (byte)((dw >> 8) & 0xFF),
                    (byte)((dw >> 16) & 0xFF));
                if ((cor.R | cor.G | cor.B) != 0) return cor;
            }
        }
        catch (Exception ex) { AppPaths.Log("acento: registro do DWM falhou — " + ex.Message); }

        // 2) UISettings com instância NOVA a cada leitura (sem cache entre chamadas).
        try
        {
            var ui = new UISettings();
            var c = ui.GetColorValue(UIColorType.Accent);
            if (c.A > 0 && (c.R | c.G | c.B) != 0) return WinColor.FromArgb(0xFF, c.R, c.G, c.B);
        }
        catch (Exception ex) { AppPaths.Log("acento: UISettings falhou — " + ex.Message); }

        reserva = true;
        return Reserva;
    }

    /// <summary>
    /// Conta a família para o tema ativo: cor crua do Windows (ou a forçada), destaque efetivo já
    /// ajustado para AA, cor do texto sobre o destaque e contraste medido contra o cartão.
    /// </summary>
    private static (WinColor Base, WinColor Ajustada, WinColor Sobre, double Contraste, bool Ajustado, bool Reserva)
        Calcular(bool claro)
    {
        var fundo = claro ? Cor(0xFF, 0xF7, 0xF8, 0xFA) : Cor(0xFF, 0x1B, 0x1D, 0x26);
        var cartao = claro ? Cor(0xFF, 0xFF, 0xFF, 0xFF) : Cor(0xFF, 0x23, 0x25, 0x2F);

        WinColor baseCor;
        var reserva = false;
        if (_forcada is { } forcada) baseCor = forcada;
        else baseCor = LerDoSistema(out reserva);

        // Ajuste do dono (15/12/2026): mesma matiz e a saturacao do Windows reduzida em 7%.
        baseCor = ComSaturacaoReduzida(baseCor);

        // AA: o destaque é usado como TEXTO sobre o cartão (títulos de seção) e sobre o fundo da
        // página (valor mono). Ajusta a luminosidade mantendo matiz e saturação; se não houver
        // ajuste possível, aplica a cor escolhida (decisão do dono em 15/12).
        var ajustada = AjustarContraste(baseCor, cartao, ContrasteAa)
                       ?? AjustarContraste(baseCor, fundo, ContrasteAa)
                       ?? baseCor;
        var sobre = Luminancia(ajustada) > 0.45
            ? Cor(0xFF, 0x0D, 0x11, 0x17)
            : Cor(0xFF, 0xFF, 0xFF, 0xFF);
        return (baseCor, ajustada, sobre, Contraste(ajustada, cartao), ajustada != baseCor, reserva);
    }

    /// <summary>
    /// Recalcula a família de tokens para o tema ativo e grava nos brushes. Idempotente: se cor,
    /// tema e contraste não mudaram, não toca em nada (é o que permite chamar em foco de janela).
    /// </summary>
    public static void Apply(string origem = "")
    {
        try
        {
            var claro = UiKit.EffectiveLight;
            var (baseCor, ajustada, sobre, contraste, ajustado, reserva) = Calcular(claro);
            CorDoSistema = baseCor;
            CorEfetiva = ajustada;
            Ajustado = ajustado;
            UsandoReserva = reserva;
            ContrasteEfetivo = contraste;

            if (Application.Current is null) return;   // CLI: sem XAML, o cálculo já valeu

            var hover = Derivar(ajustada, claro ? -0.10 : +0.12);
            var pressed = Derivar(ajustada, claro ? -0.20 : +0.22);

            var resumo = $"#{CorHex(baseCor)}/tema={(claro ? "claro" : "escuro")}/aa={contraste:0.00}" +
                     $"/ajustada={(ajustado ? "#" + CorHex(ajustada) : "nao")}" +
                     $"/sat={ParaHsl(baseCor).S:0.00}";

            SetBrush(ChaveAccent, ajustada);
            SetBrush(ChaveHover, hover);
            SetBrush(ChavePressed, pressed);
            SetBrush(ChaveTexto, sobre);
            SetBrush(ChaveMono, ajustada);

            // UI-006 (cobertura): as MESMAS cores nas chaves que os controles do WinUI usam — sem
            // isto, ToggleSwitch, botão de destaque, seleção de lista e foco do TextBox ficam na
            // cor crua do Windows enquanto títulos e ícones seguem a família do HUB.
            var apagada = ComAlfa(ajustada, 0x66);
            SetBrush("AccentFillColorDefaultBrush", ajustada);
            SetBrush("AccentFillColorSecondaryBrush", hover);
            SetBrush("AccentFillColorTertiaryBrush", pressed);
            SetBrush("AccentFillColorDisabledBrush", apagada);
            SetBrush("AccentFillColorSelectedTextBackgroundBrush", ajustada);
            SetBrush("AccentTextFillColorPrimaryBrush", ajustada);
            SetBrush("AccentTextFillColorSecondaryBrush", hover);
            SetBrush("AccentTextFillColorTertiaryBrush", pressed);
            SetBrush("AccentTextFillColorDisabledBrush", apagada);
            SetBrush("SystemControlHighlightAccentBrush", ajustada);
            SetBrush("SystemControlHighlightListAccentLowBrush", ComAlfa(ajustada, 0x99));
            SetBrush("SystemControlHighlightListAccentMediumBrush", ComAlfa(ajustada, 0xCC));

            foreach (var chaveCor in new[]
                     {
                         "SystemAccentColor", "SystemAccentColorLight1", "SystemAccentColorLight2",
                         "SystemAccentColorLight3", "SystemAccentColorDark1", "SystemAccentColorDark2",
                         "SystemAccentColorDark3"
                     })
                Application.Current.Resources[chaveCor] = ajustada;

            // As chaves de cor acima resolvem bem na CRIAÇÃO do controle, mas o ThemeResource que
            // aponta para elas não reavalia depois — então os controles já montados (toggle, botão de
            // destaque, seleção de lista, foco do TextBox) ficavam na cor antiga. Aqui achamos as
            // INSTÂNCIAS de brush do dicionário do WinUI e trocamos a cor delas: quem já segura a
            // instância repinta vivo, igual aos tokens do HUB.
            AplicarNosBrushesDoWinUI(ajustada, hover, pressed, apagada);

            if (_relogio || resumo != _ultimoResumo)
            {
                _relogio = false;
                _ultimoResumo = resumo;
                AppPaths.Log($"acento: origem={(origem.Length > 0 ? origem : "?")} — {resumo}" +
                             $"{(UsandoReserva ? " (reserva: Windows não expôs a cor)" : "")}");
            }
        }
        catch (Exception ex) { AppPaths.Log("acento: Apply falhou — " + ex.Message); }
    }

    /// <summary>Força o log da próxima aplicação (mudança que veio do Windows).</summary>
    public static void LogarProxima() => _relogio = true;

    /// <summary>Diagnóstico para o CLI (--accent): o que está valendo agora, em JSON.</summary>
    public static string Diagnostico()
    {
        var claro = UiKit.EffectiveLight;
        var (baseCor, ajustada, sobre, contraste, ajustado, reserva) = Calcular(claro);
        var cartao = claro ? Cor(0xFF, 0xFF, 0xFF, 0xFF) : Cor(0xFF, 0x23, 0x25, 0x2F);
        return JsonSerializer.Serialize(new
        {
            tema = claro ? "claro" : "escuro",
            preferencia = App.Settings.Theme,
            sistema = "#" + CorHex(baseCor),
            efetiva = "#" + CorHex(ajustada),
            reserva,
            ajustada = ajustado,
            contraste = Math.Round(contraste, 2),
            contraste_sistema = Math.Round(Contraste(baseCor, cartao), 2),
            alvo_aa = ContrasteAa,
            fator_saturacao = FatorSaturacao,
            brushes_winui_corrigidos = AchadosWinUI,
            saturacao_efetiva = Math.Round(ParaHsl(ajustada).S, 3),
            texto_sobre_accent = "#" + CorHex(sobre),
            forcada = _forcada is { } f ? "#" + CorHex(f) : null
        }, new JsonSerializerOptions { WriteIndented = true });
    }

    // ------------------------------------------------------------------ cor

    public static WinColor Cor(byte a, byte r, byte g, byte b) => WinColor.FromArgb(a, r, g, b);

    public static string CorHex(WinColor c) => $"{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>Lê "#RRGGBB" / "#AARRGGBB".</summary>
    public static bool TryParse(string? texto, out WinColor cor)
    {
        cor = Reserva;
        var t = (texto ?? "").Trim().TrimStart('#');
        if (t.Length == 6) t = "FF" + t;
        if (t.Length != 8 || !uint.TryParse(t, System.Globalization.NumberStyles.HexNumber, null, out var v))
            return false;
        cor = WinColor.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }

    /// <summary>Luminância relativa (WCAG 2.x).</summary>
    public static double Luminancia(WinColor c)
    {
        static double Canal(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Canal(c.R) + 0.7152 * Canal(c.G) + 0.0722 * Canal(c.B);
    }

    /// <summary>Razão de contraste WCAG entre duas cores (1 = igual, 21 = preto × branco).</summary>
    public static double Contraste(WinColor a, WinColor b)
    {
        var la = Luminancia(a);
        var lb = Luminancia(b);
        var claro = Math.Max(la, lb);
        var escuro = Math.Min(la, lb);
        return (claro + 0.05) / (escuro + 0.05);
    }

    /// <summary>
    /// Devolve uma variação da cor que alcance <paramref name="alvo"/> de contraste contra o fundo,
    /// mexendo só na luminosidade (matiz e saturação preservados). Null quando nem o extremo alcança.
    /// </summary>
    public static WinColor? AjustarContraste(WinColor cor, WinColor fundo, double alvo)
    {
        if (Contraste(cor, fundo) >= alvo) return cor;

        var (h, s, l) = ParaHsl(cor);
        var escurecer = Luminancia(fundo) > 0.5;          // fundo claro → escurece o destaque
        for (var passo = 1; passo <= 100; passo++)
        {
            var fator = passo / 100.0;
            var nl = escurecer ? l * (1 - fator) : l + (1 - l) * fator;
            var candidata = DeHsl(h, s, Math.Clamp(nl, 0, 1));
            if (Contraste(candidata, fundo) >= alvo) return candidata;
        }
        return null;
    }

    /// <summary>Mesma cor com outra opacidade.</summary>
    private static WinColor ComAlfa(WinColor cor, byte alfa) => WinColor.FromArgb(alfa, cor.R, cor.G, cor.B);

    /// <summary>Mesma cor com a saturação reduzida em 7% (<see cref="FatorSaturacao"/>), em HSL.</summary>
    private static WinColor ComSaturacaoReduzida(WinColor cor)
    {
        var (h, s, l) = ParaHsl(cor);
        return DeHsl(h, Math.Clamp(s * FatorSaturacao, 0, 1), l);
    }

    /// <summary>Variação de luminosidade (delta entre -1 e +1) preservando matiz/saturação.</summary>
    private static WinColor Derivar(WinColor cor, double delta)
    {
        var (h, s, l) = ParaHsl(cor);
        var nl = delta < 0 ? l * (1 + delta) : l + (1 - l) * delta;
        return DeHsl(h, s, Math.Clamp(nl, 0, 1));
    }

    private static (double H, double S, double L) ParaHsl(WinColor c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var l = (max + min) / 2;
        if (max - min < 1e-9) return (0, 0, l);

        var d = max - min;
        var s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        double h;
        if (max == r) h = ((g - b) / d + (g < b ? 6 : 0)) / 6;
        else if (max == g) h = ((b - r) / d + 2) / 6;
        else h = ((r - g) / d + 4) / 6;
        return (h, s, l);
    }

    private static WinColor DeHsl(double h, double s, double l)
    {
        if (s <= 1e-9) { var v = (byte)Math.Round(l * 255); return WinColor.FromArgb(0xFF, v, v, v); }
        var q = l < 0.5 ? l * (1 + s) : l + s - l * s;
        var p = 2 * l - q;

        static byte Byte(double t, double p, double q)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            double v;
            if (t < 1.0 / 6) v = p + (q - p) * 6 * t;
            else if (t < 1.0 / 2) v = q;
            else if (t < 2.0 / 3) v = p + (q - p) * (2.0 / 3 - t) * 6;
            else v = p;
            return (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
        }
        return WinColor.FromArgb(0xFF, Byte(h + 1.0 / 3, p, q), Byte(h, p, q), Byte(h - 1.0 / 3, p, q));
    }

    // ------------------------------------------------------------------ cobertura do WinUI

    private static readonly (string Chave, int Tipo)[] ChavesWinUI =
    {
        // tipo: 0 = default, 1 = hover/secondary, 2 = pressed/tertiary, 3 = disabled, 4 = 0x99, 5 = 0xCC
        ("AccentFillColorDefaultBrush", 0),
        ("AccentFillColorSecondaryBrush", 1),
        ("AccentFillColorTertiaryBrush", 2),
        ("AccentFillColorDisabledBrush", 3),
        ("AccentFillColorSelectedTextBackgroundBrush", 0),
        ("AccentTextFillColorPrimaryBrush", 0),
        ("AccentTextFillColorSecondaryBrush", 1),
        ("AccentTextFillColorTertiaryBrush", 2),
        ("AccentTextFillColorDisabledBrush", 3),
        ("SystemControlHighlightAccentBrush", 0),
        ("SystemControlHighlightListAccentLowBrush", 4),
        ("SystemControlHighlightListAccentMediumBrush", 5)
    };

    private const string ChaveFocoTexto = "TextControlElevationBorderFocusedBrush";

    /// <summary>
    /// Corrige as instâncias de brush do dicionário do WinUI (que não são as do HUB): os controles
    /// nativos usam os aliases do framework (ToggleSwitchFillOn → AccentFillColorDefaultBrush etc.),
    /// resolvidos uma única vez na criação do template.
    /// </summary>
    private static void AplicarNosBrushesDoWinUI(WinColor ajustada, WinColor hover, WinColor pressed, WinColor apagada)
    {
        try
        {
            var res = Application.Current?.Resources;
            if (res is null) return;

            var valores = new[] { ajustada, hover, pressed, apagada, ComAlfa(ajustada, 0x99), ComAlfa(ajustada, 0xCC) };
            var achados = 0;

            void Visitar(ResourceDictionary d, int nivel)
            {
                if (d is null || nivel > 4) return;

                foreach (var (chave, tipo) in ChavesWinUI)
                {
                    if (d.TryGetValue(chave, out var v) && v is SolidColorBrush b)
                    {
                        b.Color = valores[tipo];
                        achados++;
                    }
                }

                if (d.TryGetValue(ChaveFocoTexto, out var foco) && foco is LinearGradientBrush gradiente)
                {
                    foreach (var parada in gradiente.GradientStops)
                        if (Math.Abs(parada.Offset - 1.0) < 0.001) parada.Color = ajustada;
                    achados++;
                }

                foreach (var tema in d.ThemeDictionaries.Values)
                    if (tema is ResourceDictionary td) Visitar(td, nivel + 1);

                foreach (var mesclado in d.MergedDictionaries)
                    Visitar(mesclado, nivel + 1);
            }

            foreach (var mesclado in res.MergedDictionaries)
                Visitar(mesclado, 0);

            AchadosWinUI = achados;
        }
        catch (Exception ex) { AppPaths.Log("acento: cobertura do WinUI falhou — " + ex.Message); }
    }

    // ------------------------------------------------------------------ recursos

    private static void SetBrush(string chave, WinColor cor)
    {
        var res = Application.Current!.Resources;
        if (res.TryGetValue(chave, out var valor) && valor is SolidColorBrush brush)
            brush.Color = cor;
        else
            res[chave] = new SolidColorBrush(cor);
    }

    // ------------------------------------------------------------------ evento do Windows

    /// <summary>
    /// Pendura o observador na janela principal: WM_DWMCOLORIZATIONCOLORCHANGED (o aviso real de
    /// mudança de destaque), WM_SETTINGCHANGE e WM_THEMECHANGED. Sem timer, sem polling.
    /// </summary>
    public static AccentWatcher Watch(Window janela) => new(janela);
}

/// <summary>Subclass da janela que escuta a mudança de cor de destaque (ver <see cref="AccentTheme"/>).</summary>
public sealed class AccentWatcher : IDisposable
{
    private const int SubclassId = 0xACC;
    private readonly IntPtr _hwnd;
    private readonly Native.SubclassProc _proc;   // referência viva: o GC não pode coletar

    public AccentWatcher(Window janela)
    {
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(janela);
        _proc = WndProc;
        Native.SetWindowSubclass(_hwnd, _proc, (UIntPtr)SubclassId, IntPtr.Zero);
    }

    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr id, IntPtr data)
    {
        if (msg is Native.WM_DWMCOLORIZATIONCOLORCHANGED or Native.WM_SETTINGCHANGE or Native.WM_THEMECHANGED)
        {
            var qual = msg switch
            {
                Native.WM_DWMCOLORIZATIONCOLORCHANGED => "WM_DWMCOLORIZATIONCOLORCHANGED",
                Native.WM_SETTINGCHANGE => "WM_SETTINGCHANGE",
                _ => "WM_THEMECHANGED"
            };
            try
            {
                AccentTheme.LogarProxima();
                var win = App.MainWin;
                if (win is not null)
                    win.DispatcherQueue.TryEnqueue(() => AccentTheme.Apply(qual));
            }
            catch (Exception ex) { AppPaths.Log("acento: evento " + qual + " — " + ex.Message); }
        }
        // DefSubclassProc (não DefWindowProc): a corrente de subclasses desta janela também leva o
        // WM_HOTKEY para o HotkeyService.
        return Native.DefSubclassProc(hWnd, msg, wParam, lParam);
    }

    public void Dispose() => Native.RemoveWindowSubclass(_hwnd, _proc, (UIntPtr)SubclassId);
}
