using AnalistaHub.Models;

namespace AnalistaHub.Services;

/// <summary>
/// CFG-007 — porta única de "a ferramenta pode abrir nesta máquina?".
///
/// A exigência é declarada no manifesto (<c>requiredConfig</c>) e a regra é UMA: nega a abertura,
/// leva o usuário à área que preenche e destaca essa área. Implementar por ferramenta duplicaria a
/// lógica e desalinharia a experiência entre elas.
///
/// O teste de "está preenchida" é: a chave do <c>config.local.json</c> tem valor. As chaves cuja
/// leitura é indireta ficam no mapa <see cref="Prontas"/> — hoje só a frota do VSC, que também aceita
/// a chave antiga <c>vsc-log.host</c>: olhar só <c>vsc-log.vscs</c> bloquearia quem já configurou a
/// ferramenta do jeito anterior (falso positivo).
/// </summary>
public static class ConfigGate
{
    /// <summary>O que falta: a chave e a área da tela que a preenche.</summary>
    public sealed record Gap(string Key, string Section);

    private static readonly Dictionary<string, Func<bool>> Prontas = new(StringComparer.OrdinalIgnoreCase)
    {
        // a mesma leitura que o painel usa (config.local.json → vsc-log.vscs, com o legado vsc-log.host)
        ["vsc-log.vscs"] = () => VscLog.Fleet().Count > 0
    };

    /// <summary>Chaves exigidas pela ferramenta que estão sem valor nesta máquina.</summary>
    public static IReadOnlyList<Gap> Faltando(ToolManifest tool)
    {
        var faltas = new List<Gap>();
        foreach (var exigencia in tool.RequiredConfig)
        {
            if (string.IsNullOrWhiteSpace(exigencia.Key)) continue;

            var pronta = Prontas.TryGetValue(exigencia.Key, out var teste)
                ? teste()
                : LocalConfig.Get(exigencia.Key).Trim().Length > 0;

            if (!pronta)
                faltas.Add(new Gap(exigencia.Key,
                    string.IsNullOrWhiteSpace(exigencia.Section) ? exigencia.Key : exigencia.Section.Trim()));
        }
        return faltas;
    }

    /// <summary>Bloqueia quando falta alguma exigência; devolve o que falta para a mensagem.</summary>
    public static bool Bloqueia(ToolManifest tool, out IReadOnlyList<Gap> faltando) =>
        (faltando = Faltando(tool)).Count > 0;

    /// <summary>Frase única para a tela e para o log: diz o que falta e onde preencher.</summary>
    public static string Mensagem(ToolManifest tool, IReadOnlyList<Gap> faltando)
    {
        var areas = faltando.Select(f => $"«{f.Section}»").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return $"Antes de abrir «{tool.Name}», configure {string.Join(" e ", areas)}.";
    }
}
