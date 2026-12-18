namespace AnalistaHub.Services;

/// <summary>
/// Lê o PATCHLOG.md que acompanha o aplicativo (vai dentro do pacote). Serve para o usuário ver
/// "o que mudou" sem abrir o repositório: tanto na versão que está instalada quanto nas notas que
/// vêm no canal de atualização.
/// </summary>
public static class PatchNotes
{
    private static string Arquivo => Path.Combine(AppContext.BaseDirectory, "PATCHLOG.md");

    /// <summary>
    /// Changelog para o usuário final (UPD-003): linguagem de quem usa, sem ID interno nem nome de
    /// arquivo. Vai no pacote ao lado do PATCHLOG técnico.
    /// </summary>
    private static string ArquivoPublico => Path.Combine(AppContext.BaseDirectory, "CHANGELOG_PUBLIC.md");

    /// <summary>Seção da versão pedida ("2.1" casa com cabeçalho "## 2.1 — data" e com "2.1.0").</summary>
    public static string? SectionFor(string version) => Secao(version, Todas());

    /// <summary>
    /// Seção do changelog público. Null quando o pacote não trouxe o arquivo — quem chama decide o
    /// fallback (mostrar o texto técnico ou não abrir o aviso).
    /// </summary>
    public static string? PublicSectionFor(string version) => Secao(version, Publicas());

    private static string? Secao(string version, List<(string Version, string Body)> secoes)
    {
        if (secoes.Count == 0) return null;

        if (!string.IsNullOrWhiteSpace(version))
        {
            // 1) cabeçalho idêntico, sufixo incluso (2.5.6-beta.2 tem a sua própria seção)
            foreach (var s in secoes)
                if (string.Equals(s.Version, version, StringComparison.OrdinalIgnoreCase))
                    return s.Body.Length > 0 ? s.Body : null;

            // 2) mesmo número-base: versão instalada sem sufixo × cabeçalho com pré-release
            // (2.5.5 instalada × 2.5.5-beta.1 no changelog) — para o changelog são a mesma versão.
            static string Base(string v) { var i = v.IndexOf('-'); return i > 0 ? v[..i] : v; }
            var alvo = Base(version);
            foreach (var s in secoes)
            {
                var sv = Base(s.Version);
                if (sv == version || sv == alvo ||
                    alvo.StartsWith(sv + ".", StringComparison.Ordinal) ||
                    sv.StartsWith(alvo + ".", StringComparison.Ordinal))
                    return s.Body.Length > 0 ? s.Body : null;
            }
        }

        return secoes[0].Body.Length > 0 ? secoes[0].Body : null;
    }

    /// <summary>Todas as seções, da mais nova para a mais antiga.</summary>
    public static List<(string Version, string Body)> Todas() => Ler(Arquivo);

    /// <summary>Seções do changelog público (linguagem de usuário final).</summary>
    public static List<(string Version, string Body)> Publicas() => Ler(ArquivoPublico);

    private static List<(string Version, string Body)> Ler(string arquivo)
    {
        var lista = new List<(string, string)>();
        try
        {
            if (!File.Exists(arquivo)) return lista;

            string? versao = null;
            var corpo = new List<string>();

            void Fechar()
            {
                if (versao is not null)
                    lista.Add((versao, string.Join(Environment.NewLine, corpo).Trim()));
                corpo.Clear();
            }

            foreach (var linha in File.ReadAllLines(arquivo))
            {
                if (linha.StartsWith("## ", StringComparison.Ordinal))
                {
                    Fechar();
                    var titulo = linha[3..].Trim();
                    var token = titulo.Split(' ', '\t')[0];
                    versao = token.Length > 0 && char.IsDigit(token[0]) ? token : null;
                    continue;
                }
                if (versao is not null) corpo.Add(linha);
            }
            Fechar();
        }
        catch (Exception ex)
        {
            AppPaths.Log("PatchNotes: " + ex.Message);
        }
        return lista;
    }
}
