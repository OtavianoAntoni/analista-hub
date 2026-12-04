using AnalistaHub.Models;
using AnalistaHub.Services;

namespace AnalistaHub.Views;

/// <summary>
/// CFG-007 — o lado visível da trava de configuração: nega, avisa, redireciona e destaca.
///
/// Todos os pontos de entrada (busca rápida, atalho da ferramenta, menu da bandeja, botão da página
/// e card do Início) passam por aqui, então a regra é a mesma em qualquer caminho — inclusive o
/// registro no log, que é o rastro de auditoria do bloqueio (ferramenta + motivo + origem).
/// </summary>
public static class ConfigGuard
{
    /// <summary>
    /// Devolve <c>true</c> quando a ferramenta pode abrir. Quando falta configuração, registra o
    /// bloqueio, mostra o aviso, leva o usuário à área certa e destaca o campo — e devolve
    /// <c>false</c>, sem executar nada.
    /// </summary>
    public static bool Allow(ToolManifest tool, string origem)
    {
        if (!ConfigGate.Bloqueia(tool, out var faltando)) return true;

        var motivo = string.Join(" · ", faltando.Select(f => $"{f.Key} (área «{f.Section}»)"));
        AppPaths.Log($"config: abertura de «{tool.Id}» bloqueada em {origem} — falta {motivo}");

        ToastController.ShowFailure(tool, "Configuração incompleta",
            ConfigGate.Mensagem(tool, faltando) + " Abri a tela no lugar de abrir a ferramenta.");

        App.GoToToolConfig(tool, faltando[0].Section);
        return false;
    }
}
