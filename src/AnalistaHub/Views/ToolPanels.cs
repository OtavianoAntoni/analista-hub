using AnalistaHub.Models;

namespace AnalistaHub.Views;

/// <summary>
/// Porta única para as ferramentas que abrem painel próprio em vez de executar script.
///
/// Hoje são duas naturezas: <c>kind: "dataset"</c> (base local, painel da Consulta SSE) e
/// <c>kind: "panel"</c> (janela nativa do HUB — o VSC Log Monitor, VSC-001). Quem chama (busca
/// rápida, card do Início, atalho da ferramenta, bandeja) não precisa saber qual é qual.
/// </summary>
public static class ToolPanels
{
    /// <summary>Id da ferramenta que abre a janela do VSC.</summary>
    public const string VscToolId = "vsc-log";

    /// <summary>Id da ferramenta que abre a bancada de curvas OTDR (OTDR-001).</summary>
    public const string OtdrToolId = "otdr";

    /// <summary>
    /// Abre o painel da ferramenta, já com <paramref name="value"/> quando a ferramenta aceita um
    /// valor de partida (termo da busca, número do DID).
    /// </summary>
    public static void Open(ToolManifest tool, string? value = null, bool activate = true)
    {
        if (!tool.OpensPanel) return;

        // CFG-007: painel com configuração mínima incompleta não abre — avisa, leva à área que falta
        // e destaca. Quem abre por busca, atalho, menu ou pelo botão da página passa por aqui.
        if (!ConfigGuard.Allow(tool, "painel")) return;

        if (tool.IsPanel)
        {
            if (string.Equals(tool.Id, VscToolId, StringComparison.OrdinalIgnoreCase))
                VscLogController.Open(value, query: !string.IsNullOrWhiteSpace(value), activate: activate);
            else if (string.Equals(tool.Id, OtdrToolId, StringComparison.OrdinalIgnoreCase))
                OtdrController.Open(value, activate: activate);
            else
                Services.AppPaths.Log($"painel: ferramenta {tool.Id} declara kind=panel sem painel implementado");
            return;
        }

        SsePanelController.Open(value);
    }

    /// <summary>Fecha todos os painéis (sair do app, atalho de pânico).</summary>
    public static void HideAll()
    {
        try { SsePanelController.HideAll(); } catch { }
        try { VscLogController.HideAll(); } catch { }
        try { OtdrController.HideAll(); } catch { }
        try { OtdrQuickCheck.HideAll(); } catch { }
    }

    /// <summary>Recria os painéis abertos na troca de tema (os cartões são montados em código).</summary>
    public static void RebuildOnThemeChange()
    {
        try { SsePanelController.Rebuild(); } catch { }
        try { VscLogController.Rebuild(); } catch { }
        try { OtdrController.Rebuild(); } catch { }
    }

    /// <summary>Reaplica o tema nos painéis já abertos.</summary>
    public static void ApplyTheme()
    {
        try { VscLogController.ApplyTheme(); } catch { }
        try { OtdrController.ApplyTheme(); } catch { }
    }

    /// <summary>
    /// Os servidores do VSC mudaram na tela de Configurações: o painel aberto remonta os chips na hora,
    /// sem fechar e reabrir. Chamado por <c>MainWindow</c> depois de gravar a lista.
    /// </summary>
    public static void ReloadFleet()
    {
        try { VscLogController.ReloadFleet(); }
        catch (Exception ex) { Services.AppPaths.Log("painéis: recarga da frota falhou — " + ex.Message); }
    }
}
