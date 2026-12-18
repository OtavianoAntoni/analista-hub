using System.Text.Json;
using System.Text.RegularExpressions;
using AnalistaHub.Models;

namespace AnalistaHub.Services;

/// <summary>
/// Carrega os manifestos de ferramentas: pasta do usuário sobrepõe a embutida (mesmo id).
/// Manifesto inválido não derruba o app — vira uma entrada "com problema".
/// </summary>
public sealed class ToolCatalog
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public List<ToolManifest> Tools { get; } = new();

    /// <summary>
    /// Verdadeiro no CI (`--skip-scripts`): os scripts das ferramentas vivem na máquina do analista,
    /// não no repositório. Sem isso todo manifesto viraria "com problema" no runner e o gate de
    /// publicação bloquearia o build por um motivo que não existe lá.
    /// </summary>
    public static bool IgnoreMissingScripts { get; set; }

    public static ToolCatalog Load()
    {
        var catalog = new ToolCatalog();
        var byId = new Dictionary<string, ToolManifest>(StringComparer.OrdinalIgnoreCase);
        var embutidos = new Dictionary<string, ToolManifest>(StringComparer.OrdinalIgnoreCase);

        // 1º a embutida, 2º a do usuário (sobrescreve)
        foreach (var (dir, fromUser) in new[]
                 {
                     (AppPaths.BuiltinToolsDir, false),
                     (SettingsService.Current.ToolsFolder, true)
                 })
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;
            foreach (var file in Directory.EnumerateFiles(dir, "*.json").OrderBy(f => f))
            {
                var tool = Parse(file, fromUser);
                if (tool is null) continue;
                if (string.IsNullOrWhiteSpace(tool.Id))
                {
                    catalog.Tools.Add(tool);
                    continue;
                }

                if (!fromUser)
                {
                    if (byId.ContainsKey(tool.Id)) continue; // já veio de pasta mais prioritária
                    byId[tool.Id] = tool;
                    embutidos[tool.Id] = tool;
                    continue;
                }

                // PKG-003: manifesto da pasta do usuário quebrado (tipicamente sem o script ao lado)
                // não pode derrubar a ferramenta que a instalação entregou íntegra. Fica o embutido,
                // com aviso explícito do que aconteceu e de onde veio.
                if (tool.IsBroken && embutidos.TryGetValue(tool.Id, out var embutido) && !embutido.IsBroken)
                {
                    // só o primeiro motivo, sem a dica de "o que fazer": aqui a ferramenta funciona
                    var motivo = tool.LoadError ?? "";
                    var corte = motivo.IndexOf(" — ", StringComparison.Ordinal);
                    if (corte > 0) motivo = motivo[..corte];

                    embutido.LoadWarning =
                        $"ignorei o manifesto da pasta do usuário ({tool.SourcePath}): {motivo}. " +
                        $"Usei o manifesto instalado ({embutido.SourcePath}).";
                    byId[tool.Id] = embutido;
                    continue;
                }

                byId[tool.Id] = tool;
            }
        }

        catalog.Tools.InsertRange(0, byId.Values
            .OrderBy(t => t.IsBroken ? 1 : 0)
            .ThenBy(t => t.Category, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase));

        return catalog;
    }

    /// <summary>
    /// Troca ${CFG:chave} pelos valores da configuração local (endereço de serviço, url de validação,
    /// exemplos e placeholders). Chave ausente entra em <see cref="LocalConfig.Faltando"/> e o gate
    /// avisa — a ferramenta continua listada, sem estourar.
    /// </summary>
    private static readonly Regex CfgPlaceholder =
        new(@"\$\{CFG:([^}]+)\}", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static void AplicarConfigLocal(ToolManifest tool)
    {
        if (tool.Network is not null)
        {
            // Guarda a chave ANTES de resolver: a página da ferramenta usa isto para saber qual chave
            // editar, sem precisar de if por id.
            var bruto = tool.Network.Host ?? "";
            var match = CfgPlaceholder.Match(bruto);
            tool.Network.HostConfigKey = match.Success ? match.Groups[1].Value.Trim() : "";

            tool.Network.Label = LocalConfig.Resolve(tool.Network.Label);
            tool.Network.Host = LocalConfig.Resolve(tool.Network.Host);
        }

        if (tool.Credentials?.Validation is { } validation)
            validation.Url = LocalConfig.Resolve(validation.Url);

        tool.Examples = LocalConfig.ResolveAll(tool.Examples);

        foreach (var input in tool.Inputs)
        {
            input.Placeholder = LocalConfig.Resolve(input.Placeholder);
            input.Hint = LocalConfig.Resolve(input.Hint);
        }

        if (tool.Credentials is not null)
        {
            tool.Credentials.LegacyFile = LocalConfig.Resolve(tool.Credentials.LegacyFile);
            foreach (var field in tool.Credentials.Fields)
                field.Placeholder = LocalConfig.Resolve(field.Placeholder);
        }
    }

    private static ToolManifest? Parse(string file, bool fromUser)
    {
        try
        {
            var json = File.ReadAllText(file);
            var tool = JsonSerializer.Deserialize<ToolManifest>(json, Options);
            if (tool is null) return Broken(file, fromUser, "manifesto vazio");
            tool.SourcePath = file;
            tool.FromUserFolder = fromUser;

            // Artefatos de runtime que nascem em tools/ (cache de token, cache de OUI, log em JSON)
            // não são manifestos: ignorar em silêncio. Sem isso eles aparecem como "ferramenta com
            // problema" na tela — foi o que aconteceu ao trazer os scripts para dentro do repo.
            var declarado = json.Contains("\"id\"", StringComparison.OrdinalIgnoreCase);
            if (!declarado &&
                string.IsNullOrWhiteSpace(tool.Id) &&
                string.IsNullOrWhiteSpace(tool.Name) &&
                string.IsNullOrWhiteSpace(tool.Script))
                return null;

            // Identificador de infraestrutura não mora no manifesto versionado: o que vier como
            // ${CFG:chave} é resolvido aqui, uma vez, pelo config.local.json da máquina.
            AplicarConfigLocal(tool);

            var problems = new List<string>();
            if (string.IsNullOrWhiteSpace(tool.Id)) problems.Add("sem \"id\"");
            if (string.IsNullOrWhiteSpace(tool.Name)) problems.Add("sem \"name\"");
            if (tool.IsPanel)
            {
                // VSC-001: painel é janela implementada no app — não declara script nem base local.
                // Sem esta exceção o manifesto entraria como "sem script" e a ferramenta sumiria.
            }
            else if (tool.IsDataset)
            {
                if (string.IsNullOrWhiteSpace(tool.Dataset)) problems.Add("tipo dataset sem \"dataset\"");
                else if (!tool.DatasetExists) problems.Add($"base não encontrada: {tool.ExpandedDataset}");
            }
            else if (string.IsNullOrWhiteSpace(tool.Script)) problems.Add("sem \"script\"");
            else
            {
                // Regra R9: o script mora ao lado do manifesto. Caminho absoluto ou em pasta de outro
                // programa não é publicado — e o motivo aparece na tela, não um "não encontrado" seco.
                var localProblem = ScriptLocationProblem(tool);
                if (localProblem is not null) problems.Add(localProblem);
                else if (!tool.ScriptExists && !IgnoreMissingScripts) problems.Add($"script não encontrado: {tool.ExpandedScript}{DicaScriptAusente()}");
            }

            if (problems.Count > 0) tool.LoadError = string.Join("; ", problems);
            return tool;
        }
        catch (Exception ex)
        {
            return Broken(file, fromUser, ex.Message);
        }
    }

    /// <summary>Regra R9 (docs/REGRAS-DE-FERRAMENTA.md): script ao lado do manifesto, sem caminho.</summary>
    private static string? ScriptLocationProblem(ToolManifest tool)
    {
        if (tool.Script.Contains("espanso", StringComparison.OrdinalIgnoreCase))
            return "script aponta para a pasta do Espanso — use o arquivo ao lado do manifesto";

        if (Path.IsPathRooted(tool.Script))
            return "script com caminho absoluto — use só o nome do arquivo (ele mora em tools/)";

        var scriptDir = Path.GetDirectoryName(tool.ExpandedScript);
        var manifestDir = Path.GetDirectoryName(tool.SourcePath);

        // PKG-003: comparar caminho NORMALIZADO. AppContext.BaseDirectory pode vir na forma 8.3
        // (C:\Users\ANTONI~1.NET\...) enquanto Path.GetFullPath do script devolve a forma longa — a
        // comparação textual reprovava ferramenta que estava no lugar certo. Apareceu no teste do
        // instalador em %TEMP%; GetFullPath nos dois lados resolve sem tocar em disco.
        if (!string.IsNullOrWhiteSpace(scriptDir)) scriptDir = Path.GetFullPath(scriptDir);
        if (!string.IsNullOrWhiteSpace(manifestDir)) manifestDir = Path.GetFullPath(manifestDir);

        if (!string.IsNullOrWhiteSpace(scriptDir) && !string.IsNullOrWhiteSpace(manifestDir) &&
            !string.Equals(scriptDir, manifestDir, StringComparison.OrdinalIgnoreCase))
            return "script fora da pasta da ferramenta: " + tool.ExpandedScript;

        return null;
    }

    /// <summary>
    /// PKG-003 / T1.10: "script não encontrado" seco manda o analista procurar um arquivo que ele não
    /// vai achar sozinho. A mensagem já diz o que fazer e separa os dois casos:
    ///   • GPO proíbe scripts PowerShell → reinstalar e assinar não resolvem, é o TI;
    ///   • sem bloqueio de GPO → a instalação não trouxe o arquivo ou um agente de endpoint o removeu.
    /// </summary>
    internal static string DicaScriptAusente()
    {
        var (nome, deGpo, bloqueia) = ToolSigning.Politica();
        if (bloqueia)
            return $" — esta máquina bloqueia scripts PowerShell (política {nome}{(deGpo ? " por GPO" : "")}): " +
                   "reinstalar não resolve, peça liberação ao TI";

        return " — o arquivo não está nesta pasta: a instalação não o trouxe ou um antivírus/política " +
               "de endpoint o removeu. Rode \"AnalistaHub.exe --check-tools\" e envie a saída ao suporte";
    }

    private static ToolManifest Broken(string file, bool fromUser, string reason) => new()
    {
        Id = Path.GetFileNameWithoutExtension(file),
        Name = Path.GetFileNameWithoutExtension(file),
        Category = "Com problema",
        Description = "Manifesto inválido.",
        SourcePath = file,
        FromUserFolder = fromUser,
        LoadError = reason
    };

    public ToolManifest? Find(string id) =>
        Tools.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Busca por nome ou palavras da descrição (sem acento/caixa).</summary>
    public IEnumerable<ToolManifest> Search(string query)
    {
        var usable = Tools.Where(t => !t.IsBroken).ToList();

        // HOME-003: a reordenação do menu lateral reflete na busca rápida — empate de pontuação e
        // consulta vazia seguem a ordem gravada em hub.tools.ordem (ferramenta fora da lista vai ao fim)
        var ordem = LocalConfig.GetList("hub.tools.ordem");
        int Posicao(ToolManifest t)
        {
            var i = ordem.FindIndex(id => string.Equals(id, t.Id, StringComparison.OrdinalIgnoreCase));
            return i < 0 ? int.MaxValue : i;
        }

        if (string.IsNullOrWhiteSpace(query))
            return usable.OrderBy(Posicao).ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).Take(50);

        var q = Text.Fold(query.Trim());
        return usable
            .Select(t => (tool: t, score: Score(t, q)))
            .Where(x => x.score > 0)
            .OrderByDescending(x => x.score)
            .ThenBy(x => Posicao(x.tool))
            .ThenBy(x => x.tool.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(x => x.tool)
            .Take(50);
    }

    /// <summary>
    /// Pontuação da busca. CFG-002: o gatilho de ferramenta (:mkt) não existe mais — a invocação é
    /// pelo nome, pela categoria e pela descrição (ou pelo atalho de teclado da ferramenta).
    /// </summary>
    private static int Score(ToolManifest t, string q)
    {
        if (q.Length == 0) return 1;
        var name = Text.Fold(t.Name);
        var desc = Text.Fold(t.Description + " " + t.Category + " " + t.LongDescription);

        if (name.Equals(q, StringComparison.Ordinal)) return 100;
        if (name.StartsWith(q, StringComparison.Ordinal)) return 80;
        if (name.Contains(q, StringComparison.Ordinal)) return 60;
        if (desc.Contains(q, StringComparison.Ordinal)) return 30;

        // busca por palavras soltas: todas precisam aparecer em algum lugar
        var parts = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 1 && parts.All(p => name.Contains(p) || desc.Contains(p)))
            return 20;
        return 0;
    }
}

public static class Text
{
    /// <summary>Minúsculas e sem acento, para busca tolerante.</summary>
    public static string Fold(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (var ch in s.Normalize(System.Text.NormalizationForm.FormD))
        {
            var cat = System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString().Normalize(System.Text.NormalizationForm.FormC);
    }
}
