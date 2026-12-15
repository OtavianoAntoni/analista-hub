namespace AnalistaHub.Services;

/// <summary>
/// CFG-008 — visibilidade por ferramenta (chave <c>hub.tools.desativadas</c> no
/// <c>config.local.json</c>, a mesma convenção de lista separada por ';' de
/// <c>sse-rede.candidatos</c>).
///
/// Ferramenta DESATIVADA (OFF):
///   • não é carregada: não entra na busca rápida, no Início nem no menu da bandeja; o catálogo não
///     pede configuração da máquina nem credencial dela (as chaves `${CFG:<id>.*}` dela deixam de
///     aparecer como "faltando"), e a checagem de estado nem é feita;
///   • não é invocada: o caminho único de execução (<see cref="ToolRunner.RunAsync"/>) recusa, e o
///     atalho da ferramenta só avisa "Ferramenta desativada";
///   • a página dela continua acessível pelo menu lateral, com filtro preto 30%, controles
///     desligados e o botão "Reativar".
///
/// Ligar de volta (ON) devolve tudo: a ferramenta volta a carregar e a ser invocável.
/// </summary>
public static class ToolVisibility
{
    /// <summary>Chave no config.local.json. Lista de ids separada por ';' (o mesmo formato de GetList).</summary>
    public const string Chave = "hub.tools.desativadas";

    private static readonly object Gate = new();

    /// <summary>Ids desativados agora (leitura direta do arquivo, sem cache: liga/desliga é raro).</summary>
    public static List<string> Desativadas()
    {
        try { return LocalConfig.GetList(Chave); }
        catch (Exception ex)
        {
            AppPaths.Log("visibilidade: leitura falhou — " + ex.Message);
            return new List<string>();
        }
    }

    public static bool Desativada(string? id) =>
        !string.IsNullOrWhiteSpace(id) &&
        Desativadas().Any(d => string.Equals(d, id, StringComparison.OrdinalIgnoreCase));

    public static int Quantas => Desativadas().Count;

    /// <summary>
    /// CFG-008: a chave é de ferramenta desativada? <c>"mkt-serial.host"</c> → id <c>mkt-serial</c>.
    /// Serve para não cobrar configuração de uma ferramenta que não está carregada.
    /// </summary>
    public static bool ChaveDesativada(string chave)
    {
        var ponto = chave.IndexOf('.');
        return ponto > 0 && Desativada(chave[..ponto]);
    }

    /// <summary>
    /// Liga/desliga uma ferramenta. Grava preservando as outras chaves do config.local.json.
    /// </summary>
    public static bool Definir(string id, bool ligada)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        lock (Gate)
        {
            var lista = Desativadas()
                .Where(d => !string.Equals(d, id, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (!ligada) lista.Add(id);
            lista.Sort(StringComparer.OrdinalIgnoreCase);

            var ok = LocalConfig.Set(Chave, string.Join(";", lista));
            AppPaths.Log($"visibilidade: ferramenta {id} {(ligada ? "ativada" : "desativada")} " +
                         $"({lista.Count} desativada(s)) — " + (ok ? "gravado" : "FALHA ao gravar"));
            return ok;
        }
    }
}
