using AnalistaHub.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.System;

namespace AnalistaHub.Views;

/// <summary>
/// OTDR-008 — checagem rápida: mostra <b>só o horário</b> das curvas e se foram medidas nas últimas
/// 48 h, com o horário do computador como referência (decisão registrada: aceitar e avisar que a
/// base é o relógio local). Botão <c>abrir OTDR</c> sem cor de destaque (exceção explícita ao UI-006).
/// </summary>
public sealed partial class OtdrQuickCheck : Window
{
    private const double WidthDip = 440;
    private const double HeightDip = 300;

    private readonly List<OtdrSor.Trace> _traces = new();
    private bool _abrindoOtdr;

    public OtdrQuickCheck()
    {
        InitializeComponent();
        UiKit.ApplyWindowIdentity(this, AppPaths.ModoDeTeste ? "Checagem rápida OTDR (teste)" : "Checagem rápida OTDR");

        try
        {
            var presenter = OverlappedPresenter.Create();
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = true;
            AppWindow.SetPresenter(presenter);
        }
        catch (Exception ex) { AppPaths.Log("OtdrQuickCheck: presenter — " + ex.Message); }

        UiKit.TryMica(this);
        UiKit.ApplyTheme(RootGrid);
        UiKit.ApplyChrome(this, round: true);

        CloseButton.Click += (_, _) => HidePanel();
        OpenOtdrButton.Click += (_, _) => AbrirOtdr();
        Closed += (_, _) =>
        {
            _panel = null;
            AppPaths.Log("OtdrQuickCheck: popup fechado");
        };
        // Esc fecha (o clique fora fecha pelo Deactivated, abaixo)
        var esc = new KeyboardAccelerator { Key = VirtualKey.Escape };
        esc.Invoked += (_, args) => { HidePanel(); args.Handled = true; };
        RootGrid.KeyboardAccelerators.Add(esc);
        // clique fora fecha: o WinUI avisa a perda de ativação pelo Activated com estado Deactivated
        Activated += (_, args) =>
        {
            if (args.WindowActivationState == WindowActivationState.Deactivated && !_abrindoOtdr) HidePanel();
        };
    }

    /// <summary>Atualiza o conteúdo com as curvas lidas do caminho.</summary>
    public void Mostrar(string caminho, bool activate)
    {
        _traces.Clear();
        EntriesPanel.Children.Clear();

        List<OtdrSor.Trace> lidas;
        try
        {
            var arquivos = OtdrSor.ExpandPaths(new List<string> { caminho });
            lidas = new List<OtdrSor.Trace>();
            foreach (var f in arquivos)
            {
                try { lidas.AddRange(OtdrSor.ReadFile(f)); }
                catch (Exception ex) { AppPaths.Log($"OtdrQuickCheck: {f} — {ex.Message}"); }
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("OtdrQuickCheck.Mostrar: " + ex.Message);
            lidas = new List<OtdrSor.Trace>();
        }

        _traces.AddRange(lidas);
        TitleText.Text = lidas.Count == 1 ? "Checagem rápida" : $"Checagem rápida · {lidas.Count} curvas";
        OpenOtdrButton.IsEnabled = lidas.Count > 0;

        var classificacao = new List<string>();
        if (lidas.Count == 0)
        {
            EntriesPanel.Children.Add(new TextBlock
            {
                Text = "Não foi possível ler a curva deste arquivo.",
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Foreground = new SolidColorBrush(UiKit.Bad)
            });
        }
        else
        {
            var agora = DateTime.Now;
            foreach (var t in lidas)
            {
                var hora = HoraLocal(t);
                var recente = hora is DateTime h && (agora - h) <= TimeSpan.FromHours(48);
                classificacao.Add($"{(recente ? "verde" : "vermelho")} {hora:dd/MM/yyyy HH:mm:ss}");
                var bloco = new StackPanel { Spacing = 2 };
                bloco.Children.Add(new TextBlock
                {
                    Text = hora is DateTime dt ? dt.ToString("dd/MM/yyyy HH:mm:ss") : "data não gravada na curva",
                    FontSize = 20,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(hora is null ? UiKit.DimText : (recente ? UiKit.Ok : UiKit.Bad))
                });
                bloco.Children.Add(new TextBlock
                {
                    Text = t.FileName + (t.CurvesInFile > 1 ? $" · curva {t.IndexInFile} de {t.CurvesInFile}" : ""),
                    FontSize = 11.5,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = new SolidColorBrush(UiKit.DimText)
                });
                EntriesPanel.Children.Add(bloco);
            }
        }

        PresentPanel(activate);
        AppPaths.Log($"OtdrQuickCheck: {lidas.Count} curva(s) de «{caminho}» · {string.Join(" | ", classificacao)}");
    }

    /// <summary>Horário da medição no relógio desta máquina (DTS é UTC pela norma).</summary>
    private static DateTime? HoraLocal(OtdrSor.Trace t)
    {
        if (t.DtsRaw is not uint dts) return null;
        try
        {
            var offset = DateTimeOffset.FromUnixTimeSeconds(dts);
            return SettingsService.Current.OtdrClockUtc ? offset.LocalDateTime : offset.UtcDateTime;
        }
        catch { return null; }
    }

    private void AbrirOtdr()
    {
        var alvo = _traces.FirstOrDefault();
        if (alvo is null) return;
        _abrindoOtdr = true;
        AppPaths.Log($"OtdrQuickCheck: abrir OTDR para {alvo.Path}");
        HidePanel();
        try { OtdrController.Open(alvo.Path, activate: true); }
        catch (Exception ex) { AppPaths.Log("OtdrQuickCheck.AbrirOtdr: " + ex.Message); }
        _abrindoOtdr = false;
    }

    private void PresentPanel(bool activate)
    {
        PlaceWindow();
        AppWindow.Show();
        PlaceWindow();
        if (activate)
        {
            Activate();
            UiKit.ForceForeground(this);
        }
    }

    private void PlaceWindow()
    {
        try
        {
            var scale = UiKit.Scale(this);
            var (left, top, right, bottom) = UiKit.WorkAreaAtCursor();
            var w = (int)Math.Round(WidthDip * scale);
            var h = (int)Math.Round(HeightDip * scale);
            var x = left + Math.Max(0, (right - left - w) / 2);
            var y = top + Math.Max(0, (bottom - top - h) / 2);
            if (AppPaths.ModoDeTeste && !AppPaths.ModoDeTesteNaTela) { x = -32000; y = -32000; }
            AppWindow.Move(new PointInt32(x, y));
            AppWindow.ResizeClient(new SizeInt32(w, h));
        }
        catch (Exception ex) { AppPaths.Log("OtdrQuickCheck.PlaceWindow: " + ex.Message); }
    }

    public void HidePanel()
    {
        try { AppWindow.Hide(); }
        catch (Exception ex) { AppPaths.Log("OtdrQuickCheck.HidePanel: " + ex.Message); }
    }

    public static void HideAll()
    {
        try { _panel?.HidePanel(); } catch { }
    }

    private static OtdrQuickCheck? _panel;

    /// <summary>Ponto de entrada único (usado pela associação de arquivo e por `--otdr-check`).</summary>
    public static void Open(string caminho, bool activate)
    {
        try
        {
            _panel ??= new OtdrQuickCheck();
            _panel.Mostrar(caminho, activate);
        }
        catch (Exception ex) { AppPaths.Log("OtdrQuickCheck.Open: " + ex); }
    }
}
