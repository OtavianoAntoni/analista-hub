using AnalistaHub.Models;

namespace AnalistaHub.Services;

/// <summary>
/// Estado de uma ferramenta para a bolinha de status (R5). Uma única fonte para Início, busca rápida
/// e — depois do merge — a trava de configuração do 2.5.1 (CFG-007). Três checagens independentes
/// divergiriam em menos de um mês; por isso tudo passa por aqui.
/// </summary>
public enum ToolHealth
{
    /// <summary>Cinza: nunca verificado (nenhuma checagem local aplicável e nenhum veredito guardado).</summary>
    Unknown,
    /// <summary>Verde: serviço respondeu e credenciais aceitas — ou a ferramenta não exige nada.</summary>
    Ok,
    /// <summary>Laranja/amarelo: erro que NÃO é de comunicação (arquivo local, credencial faltando/recusada, config incompleta).</summary>
    Local,
    /// <summary>Vermelho: sem comunicação com o serviço.</summary>
    Comm,
    /// <summary>
    /// HOME-004: parte dos serviços respondeu e parte não (frota do VSC com algum servidor fora).
    /// Laranja, como os outros avisos que não são "sem comunicação nenhuma".
    /// </summary>
    Partial,
    /// <summary>Laranja escuro: credencial vencida (AUTH-001) — exige reautenticar.</summary>
    Expired,
    /// <summary>
    /// CFG-008: ferramenta DESATIVADA no menu lateral. Precedência OFF &gt; config incompleta &gt; OK:
    /// é o primeiro estado olhado, antes de qualquer checagem local ou de rede.
    /// </summary>
    Off
}

/// <summary>Fotografia do estado, com a descrição breve que a tela mostra e quando foi medida.</summary>
public sealed record ToolStatusSnapshot(ToolHealth Health, string Reason, string Detail, DateTime When)
{
    public bool Problem => Health is ToolHealth.Local or ToolHealth.Comm or ToolHealth.Expired or ToolHealth.Partial;

    public static ToolStatusSnapshot Unknown { get; } =
        new(ToolHealth.Unknown, "", "Status não verificado", DateTime.MinValue);
}

/// <summary>
/// Decide o estado de cada ferramenta em DUAS camadas, para a bolinha não mentir nem custar rede:
///
///  • <b>local</b> — instantânea e sem rede: manifesto quebrado, script/base ausente, tabela de NMs
///    faltando, credencial incompleta/recusada/vencida. É o que dá laranja na abertura da tela.
///  • <b>rede</b> — sob demanda: só é medida quando o usuário clica na bolinha (ou quando uma
///    execução real/validação prova a comunicação). O veredito fica guardado, então a cor não
///    pisca de cinza para vermelho a cada abertura.
///
/// Ordem de precedência: local &gt; vencida &gt; comunicação &gt; ok &gt; desconhecido.
/// </summary>
public static class ToolStatusService
{
    /// <summary>Disparado quando o estado de uma ferramenta muda (a UI re-pinta só aquela linha).</summary>
    public static event Action<string>? Changed;

    // ---------------------------------------------------------------- leitura

    /// <summary>Estado agora, SEM tocar na rede. É o que as telas usam ao abrir.</summary>
    public static ToolStatusSnapshot Get(ToolManifest tool)
    {
        // CFG-008: OFF primeiro — nem checagem local, nem credencial, nem veredito de rede.
        if (ToolVisibility.Desativada(tool.Id))
            return new ToolStatusSnapshot(ToolHealth.Off, "Ferramenta desativada",
                "Ativada pelo botão no menu lateral (ou em Reativar na página)", DateTime.Now);

        // HOME-004: frota do VSC vazia → cinza "sem config" (o clique leva à configuração, CFG-007)
        if (EhVscLog(tool) && VscLog.Fleet().Count == 0)
            return new ToolStatusSnapshot(ToolHealth.Unknown, "Sem config",
                "Nenhum servidor do VSC cadastrado — clique para abrir a configuração", DateTime.Now);

        var local = LocalProblem(tool);
        if (local is not null) return local;

        // HOME-004: o dot do vsc-log agrega a disponibilidade de TODOS os servidores da frota
        if (EhVscLog(tool) && VscLog.Fleet().Count > 0 && VscLog.Disponibilidade != VscLog.FleetAvailability.Desconhecida)
        {
            var total = VscLog.Fleet().Count;
            var quando = VscLog.DisponibilidadeQuando;
            switch (VscLog.Disponibilidade)
            {
                case VscLog.FleetAvailability.TodosOk:
                    return new ToolStatusSnapshot(ToolHealth.Ok, "",
                        $"Todos os {total} servidor(es) do VSC responderam", quando);
                case VscLog.FleetAvailability.AlgumFalhou:
                    return new ToolStatusSnapshot(ToolHealth.Partial, "Algum servidor do VSC não respondeu",
                        "Só uma parte da frota respondeu — veja os pontos em Configurações → VSC Log Monitor", quando);
                case VscLog.FleetAvailability.TodosFalharam:
                    return new ToolStatusSnapshot(ToolHealth.Comm, "Nenhum servidor do VSC respondeu",
                        "Verifique a VPN e a rede; clique para testar de novo", quando);
            }
        }

        var expired = CredentialAge.Expired(tool);
        if (expired is not null) return expired;

        var auth = CredentialValidator.LastKnown(tool.Id);
        if (auth.State == AuthState.Refused)
            return new ToolStatusSnapshot(ToolHealth.Local,
                "Credenciais recusadas pelo serviço", auth.Message, auth.When);

        var (ok, when) = ReadNetwork(tool.Id);
        if (ok == false)
        {
            var alvo = tool.Network is null ? "o serviço" : $"{tool.Network.Host}:{tool.Network.Port}";
            return new ToolStatusSnapshot(ToolHealth.Comm,
                $"Sem resposta de {alvo}", "Verifique a VPN e a rede; clique para testar de novo", when);
        }

        if (ok == true)
            return new ToolStatusSnapshot(ToolHealth.Ok, "",
                auth.State == AuthState.Ok ? "Serviço respondeu · credenciais aceitas" : "Serviço respondeu", when);

        // validação de credencial aceita já prova comunicação com o serviço
        if (auth.State == AuthState.Ok)
            return new ToolStatusSnapshot(ToolHealth.Ok, "", "Credenciais aceitas pelo serviço", auth.When);

        return ToolStatusSnapshot.Unknown;
    }

    /// <summary>
    /// Checagem sob demanda (clique na bolinha): mede a comunicação agora, guarda o veredito e
    /// devolve o estado já atualizado. Não faz nada de rede quando já existe problema local —
    /// não adianta testar o serviço de uma ferramenta cujo script não está no disco.
    /// </summary>
    public static async Task<ToolStatusSnapshot> CheckAsync(ToolManifest tool, CancellationToken ct = default)
    {
        if (ToolVisibility.Desativada(tool.Id))
            return Get(tool);

        var local = LocalProblem(tool) ?? CredentialAge.Expired(tool);
        if (local is not null)
        {
            AppPaths.Log($"status: «{tool.Id}» não testa rede — {local.Reason.ToLowerInvariant()}");
            return local;
        }

        if (tool.Network is not null)
        {
            var ok = await Probes.CheckTcpAsync(tool.Network.Host, tool.Network.Port, 2500, ct);
            WriteNetwork(tool.Id, ok);
            AppPaths.Log($"status: «{tool.Id}» {tool.Network.Host}:{tool.Network.Port} → {(ok ? "respondeu" : "sem resposta")}");
        }

        Notify(tool.Id);
        return Get(tool);
    }

    // ---------------------------------------------------------------- escrita

    /// <summary>Uma execução bem-sucedida prova que o serviço respondeu (sem precisar de TCP extra).</summary>
    public static void MarkRunOk(ToolManifest tool)
    {
        if (tool.Network is null) return;
        var (ok, _) = ReadNetwork(tool.Id);
        if (ok == true) return;
        WriteNetwork(tool.Id, true);
        Notify(tool.Id);
    }

    /// <summary>Avisa a UI que o estado desta ferramenta deve ser relido.</summary>
    public static void Notify(string toolId)
    {
        try { Changed?.Invoke(toolId); }
        catch (Exception ex) { AppPaths.Log("ToolStatus.Changed: " + ex.Message); }
    }

    // ---------------------------------------------------------------- camada local

    private static ToolStatusSnapshot? LocalProblem(ToolManifest tool)
    {
        if (tool.IsBroken)
            return new ToolStatusSnapshot(ToolHealth.Local, "Manifesto com problema",
                tool.LoadError ?? "o manifesto não pôde ser lido", DateTime.Now);

        // PKG-005/PKG-003: o sintoma do antivírus é exatamente este — manifesto no disco, script não.
        // Ferramenta de painel (kind: panel) não declara script: não entra nesta checagem.
        if (!tool.OpensPanel && !tool.ScriptExists)
            return new ToolStatusSnapshot(ToolHealth.Local, "Script da ferramenta não encontrado",
                tool.ExpandedScript, DateTime.Now);

        if (tool.IsDataset)
        {
            if (!string.IsNullOrWhiteSpace(tool.Dataset) && !tool.DatasetExists)
                return new ToolStatusSnapshot(ToolHealth.Local, "Base de dados ausente",
                    tool.ExpandedDataset, DateTime.Now);

            // Consulta SSE: o estado que importa é a lista de NMs (sse-rede.local.json). Sem ela a
            // ferramenta funciona, mas só com sigla/UF — é o laranja "Sem tabela NM" do SQ-008.
            if (EhConsultaSse(tool) && !SseCatalog.Current.RedeLocalCarregada)
                return new ToolStatusSnapshot(ToolHealth.Local, "Sem tabela NM",
                    SseCatalog.Current.RedeAviso.Length > 0
                        ? SseCatalog.Current.RedeAviso
                        : "Importe o sse-rede.local.json na página da ferramenta", DateTime.Now);
        }

        // AUTH-001 vem ANTES de "credenciais incompletas": credencial vencida é a causa que o usuário
        // precisa ver e resolver. Dizer "faltando Senha" quando o que venceu foi a credencial inteira
        // mandaria a pessoa digitar a senha de novo sem entender por quê.
        if (CredentialAge.Expired(tool) is { } vencida) return vencida;

        // CFG-007: exigência declarada no manifesto (chave do config.local.json) sem valor nesta
        // máquina — a ferramenta não abre; a bolinha fica laranja e o clique leva à área que falta.
        if (ConfigGate.Bloqueia(tool, out var faltando))
            return new ToolStatusSnapshot(ToolHealth.Local, "Configuração incompleta",
                ConfigGate.Mensagem(tool, faltando), DateTime.Now);

        if (tool.Credentials is not null && tool.Credentials.Fields.Count > 0)
        {
            var creds = Probes.CheckCredentials(tool);
            if (!creds.Complete)
                return new ToolStatusSnapshot(ToolHealth.Local, "Credenciais incompletas",
                    "faltando " + string.Join(", ", creds.Missing), DateTime.Now);
        }

        return null;
    }

    private static bool EhConsultaSse(ToolManifest tool) =>
        string.Equals(tool.Id, "consulta-sse", StringComparison.OrdinalIgnoreCase);

    private static bool EhVscLog(ToolManifest tool) =>
        string.Equals(tool.Id, "vsc-log", StringComparison.OrdinalIgnoreCase);

    // ---------------------------------------------------------------- veredito de rede persistido

    private static (bool? ok, DateTime when) ReadNetwork(string toolId)
    {
        if (!SettingsService.Current.ToolNetStatus.TryGetValue(toolId, out var raw) || string.IsNullOrWhiteSpace(raw))
            return (null, DateTime.MinValue);

        var partes = raw.Split('|');
        DateTime.TryParse(partes.Length > 1 ? partes[1] : "", out var when);
        return (partes[0] switch { "ok" => true, "unreachable" => false, _ => (bool?)null }, when);
    }

    private static void WriteNetwork(string toolId, bool ok)
    {
        SettingsService.Current.ToolNetStatus[toolId] = $"{(ok ? "ok" : "unreachable")}|{DateTime.Now:o}";
        SettingsService.Save();
    }
}
