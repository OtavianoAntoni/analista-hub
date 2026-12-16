using System.Diagnostics;
using System.Text;
using AnalistaHub.Models;

namespace AnalistaHub.Services;

public sealed record RunResult(
    bool Ok,
    string Value,
    string Detail,
    string RawStdout,
    string RawStderr,
    int ExitCode,
    TimeSpan Elapsed,
    bool TimedOut)
{
    /// <summary>
    /// Legenda do aviso de sucesso. "0" é resposta — não erro — e precisa de contexto: usa a
    /// explicação que o script devolveu ("10.0.0.1 sem SN") ou o rótulo declarado no manifesto.
    /// Sem isso o aviso mostrava um "0" solto, sem dizer o que aquilo significava (NET-004).
    /// </summary>
    public string SuccessSubtitle(ToolManifest tool, string fallback)
    {
        if (Value.Trim() != "0") return fallback;
        if (!string.IsNullOrWhiteSpace(Detail)) return Detail.Trim();
        return string.IsNullOrWhiteSpace(tool.Output.SuccessLabel) ? fallback : tool.Output.SuccessLabel;
    }

    /// <summary>
    /// MKT-001: "0" com vocabulário declarado no manifesto (`output.zeroValue`). Nesse caso o aviso
    /// mostra o título da ferramenta e NÃO copia nem digita — o clipboard anterior fica intacto.
    /// </summary>
    public bool IsZeroComNota(ToolManifest tool) =>
        Value.Trim() == "0" && !string.IsNullOrWhiteSpace(tool.Output.ZeroValue?.Title);

    /// <summary>Legenda do "sem resultado": dado consultado + nota (ex.: "10.0.0.1 · Não registrado").</summary>
    public string ZeroSubtitle(ToolManifest tool, IReadOnlyDictionary<string, string>? inputs = null)
    {
        var nota = tool.Output.ZeroValue?.Note ?? "";
        var entrada = inputs?.Values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim() ?? "";
        return entrada.Length > 0 && nota.Length > 0 ? $"{entrada} · {nota}" : nota;
    }
}

/// <summary>
/// Executa o script de uma ferramenta.
/// Contrato novo: -Mode hub devolve JSON {status,value,detail,meta}.
/// Contrato legado: -Mode type devolve o valor no stdout; stdout vazio = falha,
/// e o detalhe é lido do log do próprio script.
/// </summary>
public static class ToolRunner
{
    public static async Task<RunResult> RunAsync(
        ToolManifest tool,
        IReadOnlyDictionary<string, string> inputs,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();

        // SQ-004: mensagem completa e acionável. Antes, script vazio devolvia
        // "Script da ferramenta não encontrado:" + caminho vazio — texto truncado que não dizia
        // nem qual ferramenta era, nem o que fazer.
        if (string.IsNullOrWhiteSpace(tool.Script))
            return new RunResult(false, "",
                $"A ferramenta «{tool.Name}» ({tool.Id}) não declara script no manifesto.\n" +
                (tool.IsDataset
                    ? "Ela consulta uma base local: abra pelo painel da ferramenta, não pela execução.\n"
                    : "Declare \"script\" com o nome do arquivo que mora em tools/.\n") +
                $"Manifesto: {tool.SourcePath}",
                "", "", -1, sw.Elapsed, false);

        if (!tool.ScriptExists)
            return new RunResult(false, "",
                $"Script da ferramenta não encontrado:\n{tool.ExpandedScript}\n" +
                $"Manifesto: {tool.SourcePath}\n" +
                $"Origem do manifesto: {(tool.FromUserFolder ? "pasta do usuário" : "instalação (pasta do aplicativo)")}\n" +
                $"Pasta de ferramentas: {AppPaths.BuiltinToolsDir}\n" +
                "Rode AnalistaHub.exe --check-tools e confira o nome do arquivo em tools/." +
                ToolCatalog.DicaScriptAusente(),
                "", "", -1, sw.Elapsed, false);

        // CFG-008: ferramenta desativada não é invocada por caminho nenhum. Mesmo lugar do bloqueio
        // de credencial vencida: aqui é o caminho único de execução.
        if (ToolVisibility.Desativada(tool.Id))
            return new RunResult(false, "",
                "Ferramenta desativada — ligue de novo no botão ao lado dela, no menu lateral.",
                "", "", -1, sw.Elapsed, false);

        // AUTH-001: credencial vencida bloqueia a ferramenta até reautenticar. Fica aqui porque este
        // é o caminho único de execução (busca rápida, Início, atalho, painel) — bloquear em cada
        // chamador deixaria um caminho aberto.
        if (CredentialAge.Expired(tool) is { } vencida)
            return new RunResult(false, "",
                $"{vencida.Reason} — {vencida.Detail}\n" +
                $"Abra a página da ferramenta e salve a senha de novo para renovar a validade.",
                "", "", -1, sw.Elapsed, false);

        // Configuração da máquina incompleta: recusar com a CAUSA é melhor do que rodar e devolver
        // "erro de comunicação" (NET-003). Acontece quando o config.local.json foi apagado ou
        // veio vazio de outra máquina.
        if (tool.Network is { } rede && string.IsNullOrWhiteSpace(rede.Host))
            return new RunResult(false, "",
                $"Endereço do serviço não configurado ({tool.Id}.host).\n" +
                $"Abra Configurações → Configuração local e preencha:\n{LocalConfig.FilePath}",
                "", "", -1, sw.Elapsed, false);

        // NET-004: marca quantas linhas o log do script já tinha. A mensagem de erro só pode citar o
        // que ESTA execução escreveu — antes ela lia o fim de um log acumulado e podia mostrar a
        // última linha de uma consulta anterior (apareceu "IP 255.255.255.252 sem SN" para um IP que
        // o analista nunca digitou).
        var logLinesBefore = CountLogLines(tool.ExpandedLogFile);

        var psi = BuildStartInfo(tool, inputs);

        using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) stdout.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) stderr.AppendLine(e.Data); };

        try
        {
            if (!process.Start())
                return new RunResult(false, "", "Não foi possível iniciar o script.", "", "", -1, sw.Elapsed, false);

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            var timeout = TimeSpan.FromSeconds(Math.Max(3, tool.TimeoutSeconds));
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeout);

            try
            {
                await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                var wasTimeout = !ct.IsCancellationRequested;
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
                sw.Stop();
                return new RunResult(false, "",
                    wasTimeout ? $"Tempo esgotado ({timeout.TotalSeconds:0} s)." : "Consulta cancelada.",
                    stdout.ToString(), stderr.ToString(), -2, sw.Elapsed, wasTimeout);
            }

            sw.Stop();
            var raw = stdout.ToString().TrimEnd('\r', '\n');
            var err = stderr.ToString().TrimEnd('\r', '\n');

            if (TryParseHubJson(raw, out var json))
            {
                return new RunResult(
                    Ok: json.Ok,
                    Value: json.Value,
                    // NET-004: o detail de um resultado OK explica o valor ("<IP> sem SN"); sem ele o
                    // "0" aparecia sozinho no aviso, sem dizer o que significava.
                    Detail: json.Detail,
                    RawStdout: raw, RawStderr: err,
                    ExitCode: process.ExitCode, Elapsed: sw.Elapsed, TimedOut: false);
            }

            // contrato legado: stdout é o valor — a não ser que combine com um padrão de erro
            // declarado no manifesto (scripts antigos escrevem a falha no stdout e saem com 0)
            if (process.ExitCode == 0 && raw.Length > 0)
            {
                if (LooksLikeError(tool, raw))
                {
                    var errorDetail = tool.LegacyErrorPopup
                        ? raw.Trim() + Environment.NewLine + "(o aviso próprio do script também foi exibido)"
                        : raw.Trim();
                    return new RunResult(false, "", errorDetail, raw, err, process.ExitCode, sw.Elapsed, false);
                }
                // uma execução bem-sucedida prova que o serviço respondeu: alimenta a bolinha (SQ-008)
                ToolStatusService.MarkRunOk(tool);
                return new RunResult(true, raw.Trim(), "", raw, err, process.ExitCode, sw.Elapsed, false);
            }

            var detail = DescribeLegacyFailure(tool, raw, err, process.ExitCode, logLinesBefore);
            if (detail.StartsWith("Usuário ou senha recusados", StringComparison.Ordinal))
                CredentialValidator.MarkRefused(tool.Id, detail);
            return new RunResult(false, "", detail, raw, err, process.ExitCode, sw.Elapsed, false);
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new RunResult(false, "", $"Falha ao executar o script:\n{ex.Message}", stdout.ToString(), stderr.ToString(), -1, sw.Elapsed, false);
        }
    }

    private static ProcessStartInfo BuildStartInfo(ToolManifest tool, IReadOnlyDictionary<string, string> inputs)
    {
        var script = tool.ExpandedScript;
        var scriptDir = Path.GetDirectoryName(script) ?? AppContext.BaseDirectory;

        var psi = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = scriptDir
        };

        var interpreter = (tool.Interpreter ?? "powershell").Trim().ToLowerInvariant();
        switch (interpreter)
        {
            case "powershell":
            case "pwsh":
            {
                psi.FileName = interpreter == "pwsh"
                    ? "pwsh.exe"
                    : Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

                psi.ArgumentList.Add("-NoProfile");
                psi.ArgumentList.Add("-ExecutionPolicy");
                psi.ArgumentList.Add("Bypass");
                psi.ArgumentList.Add("-STA");

                // -Command (e não -File) para forçar saída em UTF-8: fabricante/MAC com acento
                var sb = new StringBuilder();
                sb.Append("[Console]::OutputEncoding=[System.Text.Encoding]::UTF8; ");
                sb.Append("& ").Append(PsQuote(script));
                foreach (var arg in tool.ModeArgs.Where(a => !string.IsNullOrWhiteSpace(a)))
                    sb.Append(' ').Append(PsToken(arg));
                foreach (var field in tool.Inputs)
                {
                    if (string.IsNullOrWhiteSpace(field.Arg)) continue;
                    if (!inputs.TryGetValue(field.Key, out var value) || string.IsNullOrWhiteSpace(value)) continue;
                    sb.Append(' ').Append(PsToken(field.Arg)).Append(' ').Append(PsQuote(value));
                }
                psi.ArgumentList.Add("-Command");
                psi.ArgumentList.Add(sb.ToString());
                break;
            }
            case "python":
            {
                psi.FileName = "python.exe";
                psi.ArgumentList.Add(script);
                foreach (var arg in tool.ModeArgs.Where(a => !string.IsNullOrWhiteSpace(a))) psi.ArgumentList.Add(arg);
                foreach (var field in tool.Inputs)
                {
                    if (string.IsNullOrWhiteSpace(field.Arg)) continue;
                    if (!inputs.TryGetValue(field.Key, out var value) || string.IsNullOrWhiteSpace(value)) continue;
                    psi.ArgumentList.Add(field.Arg);
                    psi.ArgumentList.Add(value);
                }
                break;
            }
            default:
            {
                psi.FileName = script;
                foreach (var arg in tool.ModeArgs.Where(a => !string.IsNullOrWhiteSpace(a))) psi.ArgumentList.Add(arg);
                foreach (var field in tool.Inputs)
                {
                    if (string.IsNullOrWhiteSpace(field.Arg)) continue;
                    if (!inputs.TryGetValue(field.Key, out var value) || string.IsNullOrWhiteSpace(value)) continue;
                    psi.ArgumentList.Add(field.Arg);
                    psi.ArgumentList.Add(value);
                }
                break;
            }
        }

        // credenciais: vão por variável de ambiente do processo filho (nunca na linha de comando,
        // que aparece em listagem de processos e em log)
        if (tool.Credentials is not null)
        {
            foreach (var field in tool.Credentials.Fields)
            {
                if (string.IsNullOrWhiteSpace(field.Env)) continue;
                var value = CredentialStore.Get(tool.Id, field.Key);
                if (!string.IsNullOrWhiteSpace(value)) psi.Environment[field.Env] = value;
            }
        }

        // Endereço do serviço resolvido no config.local.json vai por ambiente: o script não carrega
        // IP nem hostname (o repositório é público). Vazio = a ferramenta avisa o que falta.
        if (tool.Network is { } rede)
        {
            psi.Environment["ANALISTAHUB_HOST"] = rede.Host ?? "";
            psi.Environment["ANALISTAHUB_PORT"] = rede.Port > 0 ? rede.Port.ToString() : "";
        }

        return psi;
    }

    /// <summary>
    /// Literal entre aspas simples do PowerShell. O tokenizador do PowerShell trata como aspa simples
    /// não só a ASCII (') mas também ‘ ’ ‚ ‛ (U+2018–U+201B): sem dobrar essas também, um valor vindo
    /// da área de transferência como <c>x’; comando; ’</c> fechava a string e executava o comando.
    /// Mesma regra de <c>CodeGeneration.EscapeSingleQuotedStringContent</c> do próprio PowerShell.
    /// </summary>
    private static string PsQuote(string s)
    {
        var sb = new StringBuilder((s?.Length ?? 0) + 2);
        sb.Append('\'');
        foreach (var c in s ?? "")
        {
            if (c is '\0') continue;
            if (c is '\'' or '‘' or '’' or '‚' or '‛') sb.Append(c);
            sb.Append(c);
        }
        sb.Append('\'');
        return sb.ToString();
    }

    private static bool LooksLikeError(ToolManifest tool, string stdout)
    {
        foreach (var pattern in tool.StdoutErrorPatterns)
        {
            if (string.IsNullOrWhiteSpace(pattern)) continue;
            try
            {
                if (System.Text.RegularExpressions.Regex.IsMatch(stdout, pattern,
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase |
                        System.Text.RegularExpressions.RegexOptions.Multiline))
                    return true;
            }
            catch { }
        }
        return false;
    }

    /// <summary>
    /// Nome de parâmetro (-Mode) NÃO pode ir entre aspas: com aspas o PowerShell o trata
    /// como valor posicional e o script recusa o argumento. Só os valores são citados.
    /// </summary>
    private static string PsToken(string s)
    {
        var t = s ?? "";
        if (t.Length > 1 && t[0] == '-' && t.Skip(1).All(char.IsLetterOrDigit)) return t;
        return PsQuote(t);
    }

    private sealed record HubJson(bool Ok, string Value, string Detail);

    private static bool TryParseHubJson(string raw, out HubJson result)
    {
        result = new HubJson(false, "", "");
        if (string.IsNullOrWhiteSpace(raw) || !raw.TrimStart().StartsWith("{")) return false;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (!root.TryGetProperty("status", out var statusEl)) return false;
            var status = statusEl.GetString() ?? "";
            var value = root.TryGetProperty("value", out var v) ? (v.GetString() ?? "") : "";
            var detail = root.TryGetProperty("detail", out var d) ? (d.GetString() ?? "") : "";
            result = new HubJson(string.Equals(status, "ok", StringComparison.OrdinalIgnoreCase), value, detail);
            return true;
        }
        catch { return false; }
    }

    /// <summary>Quantas linhas o log do script tem agora (-1 quando o arquivo não existe).</summary>
    private static int CountLogLines(string log)
    {
        if (string.IsNullOrWhiteSpace(log) || !File.Exists(log)) return -1;
        try { return File.ReadLines(log).Count(); }
        catch { return -1; }
    }

    /// <summary>
    /// O script antigo não devolve a mensagem no stdout: ela vai para o log dele
    /// (%TEMP%\mkt_serial.log) e/ou stderr. Lê o fim do log para não perder o motivo.
    ///
    /// NET-004: só as linhas escritas por ESTA execução entram no recorte (<paramref name="logLinesBefore"/>
    /// é a contagem de linhas antes do processo começar). Sem isso a mensagem citava a última linha de
    /// uma consulta anterior — texto de outro IP, sem relação com o que o analista pediu.
    /// </summary>
    private static string DescribeLegacyFailure(ToolManifest tool, string raw, string err, int exitCode,
        int logLinesBefore)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(raw)) parts.Add(raw.Trim());
        if (!string.IsNullOrWhiteSpace(err)) parts.Add(err.Trim());

        var log = tool.ExpandedLogFile;
        if (!string.IsNullOrWhiteSpace(log) && File.Exists(log))
        {
            try
            {
                var linhas = File.ReadLines(log);
                if (logLinesBefore > 0) linhas = linhas.Skip(logLinesBefore);
                var tail = linhas.Where(l => !string.IsNullOrWhiteSpace(l)).TakeLast(8).ToList();

                // login recusado é o caso mais comum e o mais confuso: o log traz só JSON
                var authLine = tail.LastOrDefault(IsAuthFailure);
                if (authLine is not null)
                    return "Usuário ou senha recusados pelo inventário.\n" +
                           "Confira as credenciais na aba da ferramenta (Configurações e credenciais).";

                var meaningful = tail.LastOrDefault(l => LooksLikeDiagnostic(l));
                if (meaningful is not null)
                {
                    var idx = meaningful.IndexOf(' ', meaningful.IndexOf(' ') + 1); // tira data/hora
                    parts.Add(idx > 0 ? meaningful[(idx + 1)..].Trim() : meaningful.Trim());
                }
            }
            catch { }
        }

        if (parts.Count == 0) parts.Add($"O script terminou com código {exitCode} sem devolver valor.");
        if (tool.LegacyErrorPopup)
            parts.Add("(o aviso próprio do script também foi exibido)");

        return string.Join(Environment.NewLine, parts.Distinct());
    }

    private static bool IsAuthFailure(string line) =>
        line.Contains("auth_failed", StringComparison.OrdinalIgnoreCase) ||
        (line.Contains("AUTH", StringComparison.OrdinalIgnoreCase) &&
         (line.Contains("recus", StringComparison.OrdinalIgnoreCase) ||
          line.Contains("inesperada", StringComparison.OrdinalIgnoreCase) ||
          line.Contains("falhou", StringComparison.OrdinalIgnoreCase)));

    private static bool LooksLikeDiagnostic(string line)
    {
        string[] tokens =
        {
            "falhou", "erro", "inesperada", "recusad", "negad",
            // NET-004: "sem sn" saiu daqui — "não achei o SN" é RESPOSTA (valor 0), não falha.
            // Mantê-lo fazia uma linha antiga do log virar mensagem de erro de uma consulta nova.
            "indisponivel", "invalido", "invalida", "nao encontrada", "expirado"
        };
        return tokens.Any(t => line.Contains(t, StringComparison.OrdinalIgnoreCase));
    }
}
