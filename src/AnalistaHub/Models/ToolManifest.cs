using System.Text.Json.Serialization;
using AnalistaHub.Services;

namespace AnalistaHub.Models;

/// <summary>Campo de entrada declarado pela ferramenta (vira uma caixa de texto na HUD).</summary>
public sealed class ToolInput
{
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
    /// <summary>Argumento passado ao script, ex.: "-Ip".</summary>
    public string Arg { get; set; } = "";
    /// <summary>text | ip | mac | phone</summary>
    public string Type { get; set; } = "text";
    /// <summary>
    /// Campo de IP que pede ping do destino enquanto o analista digita (NET-001, regra R14).
    /// Só vale em <c>type: "ip"</c> — o gate --check-tools recusa o contrário.
    /// </summary>
    public bool Ping { get; set; }
    public bool Required { get; set; }
    /// <summary>Campo vazio = lê o valor da área de transferência.</summary>
    public bool EmptyUsesClipboard { get; set; }
    /// <summary>Campo cujo conteúdo é sensível: vai mascarado para o histórico em disco.</summary>
    public bool Sensitive { get; set; }
    public string Placeholder { get; set; } = "";
    /// <summary>Teclas que este campo consome (contrato SQ-001): "ArrowUp", "ArrowDown", "Tab"…</summary>
    [JsonPropertyName("consumedKeys")]
    public List<string> ConsumedKeys { get; set; } = new();

    /// <summary>Compatibilidade: o campo usa as setas?</summary>
    [JsonIgnore]
    public bool UsesArrows => ConsumedKeys.Any(k =>
        k.Equals("ArrowUp", StringComparison.OrdinalIgnoreCase) ||
        k.Equals("ArrowDown", StringComparison.OrdinalIgnoreCase));

    public string Hint { get; set; } = "";
    public string Example { get; set; } = "";
}

public sealed class ToolOutput
{
    /// <summary>clipboard | type | notify</summary>
    public string Default { get; set; } = "clipboard";
    public List<string> Allowed { get; set; } = new() { "clipboard", "type", "notify" };
    /// <summary>O que o valor representa, ex.: "SN + \"1\"".</summary>
    public string ValueLabel { get; set; } = "";
    /// <summary>Texto extra no aviso de sucesso.</summary>
    public string SuccessLabel { get; set; } = "";

    /// <summary>
    /// MKT-004: não repetir o nome da ferramenta como título do card de resultado — o valor exibido
    /// já diz o que é. Padrão falso: o título continua aparecendo nas outras ferramentas.
    /// </summary>
    public bool HideTitle { get; set; }

    /// <summary>
    /// MKT-004: sufixo do valor que recebe a cor de destaque (no SN da RB, o "1" somado pelo script).
    /// Vazio = nada é destacado.
    /// </summary>
    public string? HighlightSuffix { get; set; }

    /// <summary>
    /// MKT-001: como apresentar o valor "0". Sem este bloco, "0" segue o comportamento antigo.
    /// Com ele, o aviso não copia nada, o valor vira o título (ex.: "SEM SN") e a nota vira a
    /// legenda junto do dado consultado (ex.: "10.0.0.1 · Não registrado").
    /// </summary>
    public ZeroValueOutput? ZeroValue { get; set; }
}

/// <summary>Vocabulário do "sem resultado" declarado pela ferramenta (não hardcode no HUB).</summary>
public sealed class ZeroValueOutput
{
    public string Title { get; set; } = "";
    public string Note { get; set; } = "";
}

public sealed class CredentialField
{
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
    /// <summary>Variável de ambiente entregue ao script (nunca por linha de comando).</summary>
    public string Env { get; set; } = "";
    public bool Secret { get; set; }
    public string Placeholder { get; set; } = "";
}

/// <summary>
/// Como o HUB confirma, junto ao serviço, se as credenciais digitadas valem.
/// Sem este bloco a ferramenta não tem como validar senha — o estado fica "não verificado".
/// </summary>
public sealed class CredentialValidation
{
    public string Url { get; set; } = "";
    /// <summary>POST | GET</summary>
    public string Method { get; set; } = "POST";
    public string ContentType { get; set; } = "application/json";
    /// <summary>Corpo com marcadores {user} e {passwd} (só para POST).</summary>
    public string BodyTemplate { get; set; } = "";
    /// <summary>Caminho no JSON de resposta que indica sucesso, ex.: "st" ou "data.ok".</summary>
    public string OkJsonPath { get; set; } = "";
    /// <summary>Valor (em texto) que significa credencial aceita.</summary>
    public string OkEquals { get; set; } = "true";
    /// <summary>Caminho no JSON com a mensagem do servidor (opcional).</summary>
    public string MessagePath { get; set; } = "";
    public int TimeoutSeconds { get; set; } = 8;
}

public sealed class CredentialRequirement
{
    public string Label { get; set; } = "";
    public List<CredentialField> Fields { get; set; } = new();
    /// <summary>De onde as credenciais vinham antes (só informativo; o HUB não exige arquivo).</summary>
    public string LegacyFile { get; set; } = "";
    public CredentialValidation? Validation { get; set; }
}

public sealed class NetworkRequirement
{
    public string Label { get; set; } = "";
    public string Host { get; set; } = "";
    public int Port { get; set; }

    /// <summary>
    /// Mostra o botão "Testar conexão" (TCP) na página da ferramenta. `false` no manifesto quando a
    /// ferramenta já testa a conexão no próprio fluxo — evita dois botões com o mesmo nome (CX-MKT-008).
    /// </summary>
    public bool Probe { get; set; } = true;

    /// <summary>
    /// Chave do config.local.json de onde o host veio (ex.: "mkt-serial.host"). Preenchida pelo
    /// catálogo ANTES de resolver <c>${CFG:...}</c>; a página da ferramenta usa para editar o host
    /// sem depender do id. Vazia = host fixo no manifesto, sem editor na UI.
    /// </summary>
    [JsonIgnore]
    public string HostConfigKey { get; set; } = "";
}

/// <summary>
/// CFG-007: configuração mínima para a ferramenta funcionar. Quando falta, a abertura é negada, o
/// usuário é levado à página da ferramenta e a área indicada é destacada.
///
/// A chave é do <c>config.local.json</c> (ex.: <c>vsc-log.vscs</c>); o teste de "está preenchida" é
/// do <see cref="Services.ConfigGate"/>, que conhece as chaves cuja leitura é indireta (a frota do
/// VSC também aceita a chave antiga <c>vsc-log.host</c>).
/// </summary>
public sealed class RequiredConfig
{
    /// <summary>Chave do config.local.json que precisa estar preenchida.</summary>
    public string Key { get; set; } = "";

    /// <summary>
    /// Nome da área na página da ferramenta — é o texto que a mensagem cita e a chave que o destaque
    /// procura na tela (título do bloco ou rótulo do campo).
    /// </summary>
    public string Section { get; set; } = "";
}

/// <summary>
/// Manifesto de uma ferramenta. É o contrato que as próximas sessões preenchem:
/// uma ferramenta nova entra copiando um .json, sem recompilar o HUB.
/// </summary>
public sealed class ToolManifest
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Category { get; set; } = "Geral";
    public string Description { get; set; } = "";
    public string LongDescription { get; set; } = "";
    /// <summary>
    /// Ícone da ferramenta (regra R10), em duas formas:
    ///   <c>"material:router"</c> — nome na fonte do Google empacotada com o app (padrão);
    ///   <c>"\uE968"</c>          — glifo do sistema (Segoe MDL2/Fluent), forma legada;
    ///   <c>"nome.ico"</c>        — arquivo de imagem ao lado do manifesto.
    /// Trocar o ícone é editar esta linha: nenhum código muda.
    /// </summary>
    public string Icon { get; set; } = "\uE8A7";
    /// <summary>script (executa um programa) | dataset (consulta uma base local) | panel (janela própria no HUB).</summary>
    public string Kind { get; set; } = "script";
    /// <summary>Base local da ferramenta do tipo dataset, relativa à pasta do app ou absoluta.</summary>
    public string Dataset { get; set; } = "";
    public string Script { get; set; } = "";
    /// <summary>powershell | pwsh | python | direct</summary>
    public string Interpreter { get; set; } = "powershell";
    public List<string> ModeArgs { get; set; } = new() { "-Mode", "type" };
    public List<ToolInput> Inputs { get; set; } = new();
    public ToolOutput Output { get; set; } = new();
    public CredentialRequirement? Credentials { get; set; }
    public NetworkRequirement? Network { get; set; }
    /// <summary>
    /// CFG-007: o que precisa estar configurado nesta máquina para a ferramenta abrir. Sem o bloco,
    /// nenhuma exigência é feita (o comportamento das ferramentas que já existiam não muda).
    /// </summary>
    public List<RequiredConfig> RequiredConfig { get; set; } = new();
    public int TimeoutSeconds { get; set; } = 12;
    public string LogFile { get; set; } = "";
    public List<string> Examples { get; set; } = new();
    public string Notes { get; set; } = "";
    /// <summary>O script antigo abre o próprio popup quando falha (duplicidade conhecida).</summary>
    public bool LegacyErrorPopup { get; set; }

    /// <summary>
    /// Contrato legado: o script pode escrever a MENSAGEM DE ERRO no stdout e sair com 0
    /// (mac_vendor.ps1 faz isso no -Mode type). Cada padrão aqui marca esse texto como falha,
    /// em vez de virar "valor" na área de transferência.
    /// </summary>
    public List<string> StdoutErrorPatterns { get; set; } = new();

    [JsonIgnore] public string SourcePath { get; set; } = "";
    [JsonIgnore] public bool FromUserFolder { get; set; }
    [JsonIgnore] public string? LoadError { get; set; }
    [JsonIgnore] public bool IsBroken => LoadError is not null;

    /// <summary>
    /// Aviso não fatal do carregamento (PKG-003): o manifesto da pasta do usuário estava quebrado e o
    /// instalado foi usado no lugar. Aparece no --check-tools e na tela — sem isso a substituição é
    /// silenciosa e o usuário não entende por que a edição dele não valeu.
    /// </summary>
    [JsonIgnore] public string? LoadWarning { get; set; }

    /// <summary>
    /// Caminho do script, resolvido nesta ordem:
    ///   1. variáveis de ambiente expandidas (%TEMP%, %APPDATA%…), quando o caminho é absoluto;
    ///   2. caminho relativo à pasta do próprio manifesto (regra do projeto: script mora em tools/).
    /// Regra: script de ferramenta vive junto do manifesto. Caminho absoluto só é aceito em
    /// manifesto da pasta do usuário, e o gate --check-tools sinaliza.
    /// </summary>
    [JsonIgnore]
    public string ExpandedScript
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Script)) return "";

            var raw = Environment.ExpandEnvironmentVariables(Script.Replace('/', '\\'));
            if (Path.IsPathRooted(raw)) return raw;

            var baseDir = string.IsNullOrWhiteSpace(SourcePath)
                ? AppContext.BaseDirectory
                : Path.GetDirectoryName(SourcePath) ?? AppContext.BaseDirectory;

            return Path.GetFullPath(Path.Combine(baseDir, raw));
        }
    }

    [JsonIgnore]
    public string ExpandedLogFile =>
        string.IsNullOrWhiteSpace(LogFile) ? "" : Environment.ExpandEnvironmentVariables(LogFile.Replace('/', '\\'));

    [JsonIgnore]
    public bool ScriptExists => !string.IsNullOrWhiteSpace(ExpandedScript) && System.IO.File.Exists(ExpandedScript);

    /// <summary>Ferramenta que consulta uma base local: não executa processo nenhum.</summary>
    [JsonIgnore]
    public bool IsDataset => string.Equals(Kind, "dataset", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Ferramenta que abre uma janela própria do HUB (VSC-001). Não executa script nem tem base local:
    /// o painel é código do app, e a interface de invocação continua a mesma (nome/descrição/atalho).
    /// </summary>
    [JsonIgnore]
    public bool IsPanel => string.Equals(Kind, "panel", StringComparison.OrdinalIgnoreCase);

    /// <summary>Abre um painel (base local ou janela própria) em vez de executar um script.</summary>
    [JsonIgnore]
    public bool OpensPanel => IsDataset || IsPanel;

    [JsonIgnore]
    public string ExpandedDataset =>
        string.IsNullOrWhiteSpace(Dataset)
            ? ""
            : Path.IsPathRooted(Dataset)
                ? Dataset
                : Path.Combine(AppContext.BaseDirectory, Dataset.Replace('/', '\\'));

    [JsonIgnore]
    public bool DatasetExists => !string.IsNullOrWhiteSpace(ExpandedDataset) && System.IO.File.Exists(ExpandedDataset);

    /// <summary>
    /// Ícone por arquivo (.ico/.png) que mora ao lado do manifesto (regra R10). Trocar o ícone de
    /// uma ferramenta = colocar o arquivo em tools/ e apontar aqui; nenhum código muda.
    /// </summary>
    [JsonIgnore]
    public bool IconIsFile =>
        !string.IsNullOrWhiteSpace(Icon) &&
        (Icon.EndsWith(".ico", StringComparison.OrdinalIgnoreCase) ||
         Icon.EndsWith(".png", StringComparison.OrdinalIgnoreCase));

    /// <summary>Arquivo de ícone resolvido ao lado do manifesto.</summary>
    [JsonIgnore]
    public string ExpandedIconFile
    {
        get
        {
            if (!IconIsFile) return "";

            var raw = Icon.Replace('/', '\\');
            if (Path.IsPathRooted(raw)) return raw;

            var baseDir = string.IsNullOrWhiteSpace(SourcePath)
                ? AppContext.BaseDirectory
                : Path.GetDirectoryName(SourcePath) ?? AppContext.BaseDirectory;

            return Path.GetFullPath(Path.Combine(baseDir, raw));
        }
    }

    [JsonIgnore] public bool IconFileExists => IconIsFile && File.Exists(ExpandedIconFile);

    /// <summary>Ícone pedido pelo nome na fonte do Google: <c>"material:router"</c>.</summary>
    [JsonIgnore] public bool IconIsMaterial => MaterialIcons.TemPrefixo(Icon);

    /// <summary>Nome do ícone Material, sem o prefixo ("material:router" → "router").</summary>
    [JsonIgnore] public string IconMaterialName => MaterialIcons.Nome(Icon);

    /// <summary>Glifo pronto para desenhar. Ícone Material resolve pelo mapa da fonte.</summary>
    [JsonIgnore]
    public string IconGlyph
    {
        get
        {
            if (IconIsFile) return MaterialIcons.GlifoReserva;
            if (IconIsMaterial) return MaterialIcons.Glifo(IconMaterialName);
            return string.IsNullOrEmpty(Icon) ? MaterialIcons.GlifoReserva : Icon;
        }
    }

    /// <summary>
    /// Rótulo do histórico: os valores na ordem dos campos, com os campos marcados
    /// <c>sensitive</c> mascarados (o histórico é gravado em disco, em texto puro).
    /// </summary>
    public string HistoryLabel(IReadOnlyDictionary<string, string> inputs)
    {
        var parts = new List<string>();
        foreach (var campo in Inputs)
        {
            if (!inputs.TryGetValue(campo.Key, out var valor) || string.IsNullOrWhiteSpace(valor)) continue;
            parts.Add(FieldValidation.VisibleValue(campo, valor));
        }
        return string.Join(" · ", parts);
    }
}
