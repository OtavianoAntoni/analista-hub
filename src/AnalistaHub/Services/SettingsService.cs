using System.Text.Json;
using System.Text.Json.Serialization;
using AnalistaHub.Models;

namespace AnalistaHub.Services;

public sealed class AppSettings
{
    /// <summary>Atalho global, ex.: "Ctrl+Alt+Space".</summary>
    public string Hotkey { get; set; } = "Ctrl+Alt+Space";
    public bool StartWithWindows { get; set; } = false;
    /// <summary>Escuro | Claro | Sistema</summary>
    public string Theme { get; set; } = "Escuro";
    /// <summary>
    /// MKT-004: tamanho global dos ícones das ferramentas (1.0 = padrão). Pequeno 0,8 · Médio 1,0 ·
    /// Grande 1,3. Aplicado em todas as telas por <c>ToolIcons.Create</c>.
    /// </summary>
    public double IconScale { get; set; } = 1.0;
    /// <summary>Pasta extra de manifestos. Vazio = %LOCALAPPDATA%\AnalistaHub\tools.</summary>
    public string ToolsFolder { get; set; } = "";
    public int ToastSeconds { get; set; } = 12;
    public bool KeepHistory { get; set; } = true;
    /// <summary>
    /// CFG-005: mostra os "comentários extras" — textos de ajuda técnica (caminho de arquivo, detalhe de
    /// implementação, dica de bastidor). Desligado é o padrão: a tela fica só com o que o analista
    /// precisa para operar. O catálogo do que é ocultado está no patch request (CFG-005).
    /// </summary>
    public bool ShowExtras { get; set; }
    /// <summary>Modo de saída escolhido por ferramenta (id -> clipboard|type|notify).</summary>
    public Dictionary<string, string> OutputMode { get; set; } = new();
    public Dictionary<string, string> LastInput { get; set; } = new();
    /// <summary>Último resultado conhecido da validação de credencial (id -> "estado|quando|mensagem").</summary>
    public Dictionary<string, string> AuthStatus { get; set; } = new();
    /// <summary>
    /// Último veredito de COMUNICAÇÃO por ferramenta (SQ-008): <c>"ok|quando"</c> ou
    /// <c>"unreachable|quando"</c>. Fica guardado porque a checagem é sob demanda — sem isto a
    /// bolinha voltaria a cinza a cada abertura.
    /// </summary>
    public Dictionary<string, string> ToolNetStatus { get; set; } = new();
    /// <summary>
    /// AUTH-001: instante em que a credencial de cada ferramenta passou a valer (validação aceita pelo
    /// servidor, ou gravação quando nunca foi validada). É a origem do prazo de 150 dias.
    /// </summary>
    public Dictionary<string, string> CredentialSavedAt { get; set; } = new();
    /// <summary>
    /// AUTH-001: maior instante já observado nesta instalação. Comparar o prazo com ele impede que
    /// atrasar o relógio da máquina devolva dias de credencial.
    /// </summary>
    public string ClockHighWaterUtc { get; set; } = "";
    /// <summary>Última página aberta (id da ferramenta ou "home"/"settings"), para reabrir onde parou.</summary>
    public string LastPage { get; set; } = "home";
    /// <summary>Painel da Consulta SSE: mostra NM/OLT/VPN? (botão de alternância "NMs").</summary>
    public bool SseShowNodes { get; set; } = true;

    // ---- preferências de tela (Bloco 5) ----
    /// <summary>HUD: esconder o rodapé "N ferramenta(s)".</summary>
    public bool HideToolCount { get; set; }
    /// <summary>Consulta SSE: cartões montados por busca (padrão 30).</summary>
    public int SseMaxRows { get; set; } = 30;
    /// <summary>Consulta SSE: mostrar "somente cadastro · sem NM" nos cartões sem rede (padrão: oculto).</summary>
    public bool SseShowNoNodes { get; set; }
    /// <summary>Consulta SSE: mostrar a linha "fonte: …" no rodapé (padrão: oculto).</summary>
    public bool SseShowSource { get; set; }
    /// <summary>Consulta: mostrar o resumo da base no cabeçalho.</summary>
    public bool SseShowBaseInfo { get; set; }

    /// <summary>Busca rápida: fechar ao clicar fora (padrão ligado — comportamento histórico).</summary>
    public bool HudCloseOnClickOutside { get; set; } = true;

    /// <summary>
    /// UI-007: lembrar a posição arrastada do aviso de resultado e do painel de consulta entre
    /// sessões. Desligado (padrão), cada popup abre na posição padrão.
    /// </summary>
    public bool RememberPopupPosition { get; set; }

    /// <summary>UI-007: chave do popup → "x,y" em pixels físicos da tela (gravado com a opção ligada).</summary>
    public Dictionary<string, string> PopupPositions { get; set; } = new();

    /// <summary>
    /// CFG-004 (2.3): o que o clique ESQUERDO no ícone da bandeja faz — "window" (padrão, abre a
    /// janela principal) ou "search" (abre a busca rápida). Duplo clique espelha esta escolha.
    /// </summary>
    public string TrayLeftClickAction { get; set; } = "window";

    // ---- ping do destino (NET-001, docs/SUBFERRAMENTA-PING.md) ----
    /// <summary>Espera depois da última tecla antes de pingar o IP do campo (ms).</summary>
    public int PingDebounceMs { get; set; } = 400;
    /// <summary>Tempo máximo de cada pacote ICMP (ms).</summary>
    public int PingTimeoutMs { get; set; } = 1000;

    /// <summary>Ferramentas removidas da busca rápida (continuam no menu lateral e na bandeja).</summary>
    public List<string> HiddenTools { get; set; } = new();

    /// <summary>Atalho global por ferramenta: id da ferramenta → combinação (ex.: "Ctrl+Alt+J").</summary>
    public Dictionary<string, string> ToolHotkeys { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// O que o atalho da ferramenta faz ao ser acionado (CFG-003): id → "consult" | "ask".
    /// Ausente = "ask" (aguardar input), que é o comportamento menos surpreendente.
    /// </summary>
    public Dictionary<string, string> ShortcutBehavior { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // ---- curvas OTDR (OTDR-002) ----
    /// <summary>Colunas visíveis na tabela do painel OTDR (chaves de <c>OtdrSor.Columns</c>). Vazio = padrão.</summary>
    public List<string> OtdrColumns { get; set; } = new();

    /// <summary>true = o DTS do arquivo é UTC e vira hora desta máquina; false = mostra como o OTDR gravou.</summary>
    public bool OtdrClockUtc { get; set; } = true;

    /// <summary>Última pasta aberta no painel OTDR.</summary>
    public string OtdrLastFolder { get; set; } = "";

    /// <summary>
    /// OTDR-006: o usuário ligou o HUB como leitor de <c>.sor</c> (candidato no registro do
    /// usuário). O registro é reescrito a cada abertura do HUB — o update troca a pasta (UPD-013).
    /// </summary>
    public bool OtdrLeitorPadrao { get; set; } = false;

    // ---- VSC Log Monitor (VSC-005) ----
    /// <summary>
    /// Teto, em horas, de uma sessão de "Escutar" no VSC Log Monitor (VSC-005). Ao completar, a
    /// escuta para sozinha e avisa. 0 = sem limite.
    /// </summary>
    public double VscListenMaxHours { get; set; } = 2;

    // ---- atualizações ----
    /// <summary>Procurar atualização sozinho, no máximo uma vez por dia.</summary>
    public bool AutoCheckUpdates { get; set; } = true;
    /// <summary>
    /// UPD-006: o download concluído instala e reinicia sozinho, sem passar pelo botão. É a decisão
    /// de produto do 2.4 (consultas são rápidas, reabrir é barato); desligar aqui devolve o passo
    /// manual "Instalar e reiniciar".
    /// </summary>
    public bool AutoInstallUpdate { get; set; } = true;
    /// <summary>ISO-8601 UTC da última verificação (inclusive a automática).</summary>
    public string LastUpdateCheckUtc { get; set; } = "";
    /// <summary>Canal alternativo; vazio = releases do repositório oficial.</summary>
    public string UpdateFeedUrl { get; set; } = "";
    /// <summary>
    /// Canal seguido pelo atualizador, escolhido em Configurações → Atualizações (UPD-004):
    /// <c>main</c> = versão estável (manifesto da última release), qualquer outra (ex.: <c>beta</c>) =
    /// manifesto <c>latest.json</c> publicado naquela branch. Vazio = nunca escolhido, e aí vale
    /// <c>updater.channel</c> / <c>updater.branch</c> do <c>config.local.json</c>; sem nada, <c>main</c>.
    /// </summary>
    public string UpdateBranch { get; set; } = "";
    /// <summary>Versão já avisada por aviso flutuante — evita repetir o mesmo aviso todo dia.</summary>
    public string NotifiedUpdateVersion { get; set; } = "";
    /// <summary>Versão baixada e extraída, esperando reinício para trocar a pasta.</summary>
    public string PendingUpdateVersion { get; set; } = "";
    /// <summary>
    /// UPD-003: última versão cujo "o que mudou" resumido já foi mostrado automaticamente.
    /// Igual à versão em execução = não abre de novo (decisão: só no 1º início após atualizar).
    /// </summary>
    public string PublicChangelogSeenVersion { get; set; } = "";
}

public static class AppPaths
{
    /// <summary>Variável de ambiente que liga o modo de teste. Ver docs/MODO-DE-TESTE.md.</summary>
    public const string VariavelModoDeTeste = "ANALISTAHUB_TESTE";

    /// <summary>
    /// Modo de teste: instância paralela à do analista, com pasta de dados própria, sem atalho global
    /// e sem ícone de bandeja. Existe para uma sessão de agente provar a UI por captura de janela
    /// (PrintWindow) sem mexer na instalação, nas preferências e na sessão de quem está trabalhando.
    /// </summary>
    public static bool ModoDeTeste { get; } = LerModoDeTeste();

    /// <summary>
    /// Modo de teste com as janelas NA TELA: para o dono provar com a mão um gesto que não dá para
    /// automatizar (arrastar um arquivo do Explorer, por exemplo). Continua sendo instância de
    /// teste — mutex próprio, pasta de dados própria, sem bandeja e sem atalho global.
    /// </summary>
    public static bool ModoDeTesteNaTela =>
        ModoDeTeste && Environment.GetEnvironmentVariable("ANALISTAHUB_TESTE_TELA")?.Trim() == "1";

    private static bool LerModoDeTeste()
    {
        var valor = Environment.GetEnvironmentVariable(VariavelModoDeTeste);
        if (string.IsNullOrWhiteSpace(valor)) return false;
        return valor.Trim() is "1" or "true" or "True" or "sim" or "SIM";
    }

    public static string DataDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        ModoDeTeste ? "AnalistaHub-teste" : "AnalistaHub");

    public static string ToolsDir => Path.Combine(DataDir, "tools");
    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static string HistoryFile => Path.Combine(DataDir, "historico.jsonl");
    public static string BuiltinToolsDir => Path.Combine(AppContext.BaseDirectory, "tools");
    public static string IconFile => Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
    public static string LogFile => Path.Combine(DataDir, "hub.log");
    /// <summary>Pacotes baixados e o script que troca a pasta do programa.</summary>
    public static string UpdateDir => Path.Combine(DataDir, "update");

    public static void Ensure()
    {
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(ToolsDir);
    }

    private static readonly object LogGate = new();
    private static bool _logDirOk;
    /// <summary>Acima disso o hub.log vira hub.log.1 (uma geração): antes crescia sem limite.</summary>
    private const long LogMaxBytes = 5 * 1024 * 1024;

    public static void Log(string msg)
    {
        try
        {
            // Um gate só: AppendAllText de duas threads ao mesmo tempo dá IOException (arquivo em
            // uso) e a linha se perdia no catch.
            lock (LogGate)
            {
                if (!_logDirOk) { Ensure(); _logDirOk = true; }
                var info = new FileInfo(LogFile);
                if (info.Exists && info.Length > LogMaxBytes)
                    File.Move(LogFile, LogFile + ".1", overwrite: true);
                File.AppendAllText(LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {msg}{Environment.NewLine}");
            }
        }
        catch { _logDirOk = false; /* log nunca derruba o app */ }
    }
}

public static class SettingsService
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    public static AppSettings Current { get; private set; } = new();

    public static void Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
            {
                var json = File.ReadAllText(AppPaths.SettingsFile);
                Current = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();

                // CFG-002: gatilho de ferramenta saiu do produto (2.2.1). Um settings.json de versão
                // anterior ainda traz "TriggerOverrides": o campo desconhecido é ignorado — a config
                // carrega sem erro — e o aviso fica no log. A próxima gravação já limpa o arquivo.
                AvisarGatilhosLegados(json);
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("settings load falhou: " + ex.Message);
            Current = new AppSettings();
        }
        if (string.IsNullOrWhiteSpace(Current.ToolsFolder)) Current.ToolsFolder = AppPaths.ToolsDir;
    }

    /// <summary>
    /// Conta os gatilhos que ficaram no settings.json de uma versão anterior e registra no log.
    /// Não é erro: é migração silenciosa, com rastro para quem for investigar depois.
    /// </summary>
    private static void AvisarGatilhosLegados(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (!string.Equals(prop.Name, "TriggerOverrides", StringComparison.OrdinalIgnoreCase)) continue;

                var quantidade = prop.Value.ValueKind == JsonValueKind.Object ? prop.Value.EnumerateObject().Count() : 0;
                AppPaths.Log($"migração 2.2.1: {quantidade} gatilho(s) de ferramenta ignorado(s) " +
                             "(o conceito foi removido; a próxima gravação limpa o settings.json)");
            }
        }
        catch { /* arquivo ilegível já é tratado pelo Load */ }
    }

    /// <summary>
    /// Grava as preferências de forma ATÔMICA: escreve um temporário e troca de uma vez. Se algo
    /// falhar no meio (arquivo travado por antivírus, disco cheio), o settings.json antigo continua
    /// íntegro em vez de virar um arquivo truncado — que faria o app voltar aos padrões.
    /// </summary>
    public static void Save()
    {
        var tmp = AppPaths.SettingsFile + ".tmp";
        try
        {
            AppPaths.Ensure();
            File.WriteAllText(tmp, JsonSerializer.Serialize(Current, Options));
            File.Move(tmp, AppPaths.SettingsFile, overwrite: true);
        }
        catch (Exception ex)
        {
            AppPaths.Log("settings save falhou: " + ex.Message);
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }

    /// <summary>Lê o que está gravado no disco agora (não mexe no estado em memória).</summary>
    public static AppSettings? ReadFromDisk()
    {
        try
        {
            if (!File.Exists(AppPaths.SettingsFile)) return null;
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppPaths.SettingsFile));
        }
        catch (Exception ex)
        {
            AppPaths.Log("settings leitura do disco falhou: " + ex.Message);
            return null;
        }
    }

    public static string OutputModeFor(string toolId, string fallback) =>
        Current.OutputMode.TryGetValue(toolId, out var v) && !string.IsNullOrWhiteSpace(v) ? v : fallback;

    /// <summary>
    /// Comportamento do atalho da ferramenta (CFG-003). Padrão "ask" — abrir pedindo o valor é menos
    /// surpreendente do que consultar o que estiver na área de transferência.
    /// </summary>
    public static string ShortcutBehaviorFor(string toolId) =>
        Current.ShortcutBehavior.TryGetValue(toolId, out var v) && !string.IsNullOrWhiteSpace(v)
            ? NormalizeShortcutBehavior(v)
            : "ask";

    public static void SetShortcutBehavior(string toolId, string behavior)
    {
        Current.ShortcutBehavior[toolId] = NormalizeShortcutBehavior(behavior);
        Save();
    }

    private static string NormalizeShortcutBehavior(string? behavior) =>
        string.Equals((behavior ?? "").Trim(), "consult", StringComparison.OrdinalIgnoreCase) ? "consult" : "ask";

    /// <summary>
    /// Ação do clique esquerdo na bandeja (CFG-004): "window" (padrão) ou "search".
    /// Qualquer valor desconhecido volta ao padrão — nunca deixa o clique sem ação.
    /// </summary>
    public static string TrayLeftClickActionFor() =>
        string.Equals(Current.TrayLeftClickAction?.Trim(), "search", StringComparison.OrdinalIgnoreCase)
            ? "search"
            : "window";
}
