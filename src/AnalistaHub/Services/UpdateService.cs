using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AnalistaHub.Services;

/// <summary>
/// Canal de atualização. O app lê um manifesto publicado junto de cada release do GitHub e, se a
/// versão de lá for maior que a instalada, baixa o pacote .zip, confere o SHA-256, extrai para
/// %LOCALAPPDATA%\AnalistaHub\update\&lt;versao&gt;\payload e troca a pasta do programa (renomeia a
/// antiga, move a nova, reabre; se o app novo não subir, volta a antiga).
///
/// Por que manifesto e não a API do GitHub: o endereço
/// https://github.com/&lt;owner&gt;/&lt;repo&gt;/releases/latest/download/latest.json é um link direto
/// para um arquivo da última release — não passa pela API (sem limite de 60 requisições por hora
/// por IP) e continua valendo se o repositório ficar público depois. Repositório privado exige
/// token, e token não vai embutido em aplicativo distribuído.
/// </summary>
public static class UpdateService
{
    /// <summary>Canal primário embutido — sobrescrevível por <c>updater.github-repo</c>.</summary>
    public const string DefaultGitHubRepo = "https://github.com/OtavianoAntoni/analista-hub";

    /// <summary>Canal de fallback embutido — aceita GitLab self-hosted no <c>config.local.json</c>.</summary>
    public const string DefaultGitLabRepo = "https://gitlab.com/otavianoantoni/analista-hub";

    /// <summary>Chaves de configuração local (mesmo padrão de <c>MKT-002</c>: default no build, override na máquina).</summary>
    public const string GitHubRepoKey = "updater.github-repo";
    public const string GitLabRepoKey = "updater.gitlab-repo";
    /// <summary>
    /// Canal escolhido, espelhado em <c>config.local.json</c> para ficar verificável no arquivo
    /// (UPD-004). É o mesmo valor que a tela grava em <c>settings.json</c>.
    /// </summary>
    public const string ChannelKey = "updater.channel";
    /// <summary>
    /// Chave antiga do canal (até a 2.4.1). Continua sendo lida quando <see cref="ChannelKey"/> não
    /// existe, para a configuração de quem já usava não ser ignorada; a tela grava só a chave nova.
    /// </summary>
    public const string BranchKey = "updater.branch";

    public const string DefaultBranch = "main";

    /// <summary>
    /// Canal efetivo e de onde ele veio — o log precisa disso para explicar por que a consulta foi
    /// para uma URL e não para outra (UPD-004/UPD-005).
    /// </summary>
    public sealed record BranchInfo(string Name, string Source, string? Recusado = null);

    /// <summary>Canal efetivo (só o nome).</summary>
    public static string Branch() => EffectiveBranch().Name;

    /// <summary>
    /// Resolve o canal nesta ordem (UPD-004): escolha da tela (<c>settings.json</c>) →
    /// <c>updater.channel</c> → <c>updater.branch</c> (chave antiga) → <c>main</c>.
    ///
    /// A escolha da tela vale SEMPRE. Antes era o contrário: o <c>config.local.json</c> vinha primeiro e
    /// o <c>config.example.json</c> versionado traz <c>"updater.branch": "main"</c> — quem copiou o modelo
    /// trocava o canal na tela e o app continuava consultando <c>main</c>, em runtime e depois de
    /// reiniciar. O valor de uma chave só é aceito se for um nome de branch válido: ele entra numa URL e
    /// não pode virar caminho.
    /// </summary>
    public static BranchInfo EffectiveBranch()
    {
        var daTela = LerCanal(SettingsService.Current.UpdateBranch, "Configurações");
        if (daTela is not null) return daTela;

        var doCanal = LerCanal(LocalConfig.Get(ChannelKey), LocalConfig.FilePath + " (" + ChannelKey + ")");
        if (doCanal is not null) return doCanal;

        var doLegado = LerCanal(LocalConfig.Get(BranchKey), LocalConfig.FilePath + " (" + BranchKey + ", chave antiga)");
        if (doLegado is not null) return doLegado;

        return new BranchInfo(DefaultBranch, "padrão");
    }

    /// <summary>Nome vazio = não escolhido (null). Nome inválido = cai em <c>main</c>, com o motivo no registro.</summary>
    private static BranchInfo? LerCanal(string? bruto, string origem)
    {
        var nome = (bruto ?? "").Trim().ToLowerInvariant();
        if (nome.Length == 0) return null;

        var invalido = nome.Length > 64 || nome.StartsWith('-') || nome.EndsWith('-') || nome.Contains("..");
        if (!invalido)
            foreach (var c in nome)
                if (!char.IsAsciiLetterOrDigit(c) && c is not ('.' or '-' or '_'))
                {
                    invalido = true;
                    break;
                }

        return invalido
            ? new BranchInfo(DefaultBranch, origem + " — valor inválido ignorado", bruto)
            : new BranchInfo(nome, origem);
    }

    /// <summary>Branches oferecidas na tela (o config.local.json aceita qualquer outra).</summary>
    public static IReadOnlyList<string> BranchesConhecidas { get; } = new[] { "main", "beta" };

    /// <summary>Endereço do manifesto no canal primário embutido.</summary>
    public const string DefaultFeedUrl = DefaultGitHubRepo + "/releases/latest/download/latest.json";

    /// <summary>Variável de ambiente que troca o canal (usada nos testes, com servidor local).</summary>
    public const string FeedEnvVar = "ANALISTAHUB_UPDATE_FEED";

    /// <summary>
    /// Só para teste: cadeia inteira separada por ';'. Existe para provar o fallback sem editar o
    /// <c>config.local.json</c> da máquina de quem trabalha.
    /// </summary>
    public const string ChannelsEnvVar = "ANALISTAHUB_UPDATE_CHANNELS";

    public const string AssetKey = "win-x64";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    /// <summary>Última verificação desta sessão (a tela de Configurações mostra isso sem reconsultar).</summary>
    public static UpdateCheck? LastCheck { get; set; }

    public static string CurrentVersion => VersaoEmbutida();

    /// <summary>
    /// Versão embutida no executável, <b>com</b> o sufixo de pré-release (ex.: <c>2.5.6-beta.2</c>).
    ///
    /// Antes só o <c>AssemblyVersion</c> (3 partes) era lido, então duas betas do mesmo número —
    /// <c>2.5.6-beta.1</c> e <c>2.5.6-beta.2</c> — respondiam "2.5.6" e o atualizador não via
    /// diferença entre elas. O metadado de build (<c>+hash</c>) sai fora: ele muda a cada commit e
    /// não faz parte da versão comparada.
    /// </summary>
    public static string VersaoEmbutida()
    {
        var asm = typeof(App).Assembly;
        try
        {
            var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(info))
            {
                var mais = info.IndexOf('+');
                var v = (mais > 0 ? info[..mais] : info).Trim();
                if (v.Length > 0) return v;
            }
        }
        catch { /* cai na AssemblyVersion */ }
        return asm.GetName().Version?.ToString(3) ?? "0.0.0";
    }

    /// <summary>Canal efetivo (o primeiro da cadeia) — usado em telas e diagnóstico.</summary>
    public static string FeedUrl => Channels()[0].FeedUrl;

    /// <summary>
    /// Cadeia de canais: o primeiro que resolver a release vale. Ordem:
    /// ambiente (teste) → URL única das Configurações (legado) → GitHub → GitLab.
    /// Cada canal aceita URL de repositório OU URL de manifesto/pasta.
    /// </summary>
    public static IReadOnlyList<UpdateChannel> Channels()
    {
        var cadeia = Environment.GetEnvironmentVariable(ChannelsEnvVar);
        if (!string.IsNullOrWhiteSpace(cadeia))
            return cadeia.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select((feed, i) => new UpdateChannel($"canal {i + 1}", feed))
                .ToArray();

        var env = Environment.GetEnvironmentVariable(FeedEnvVar);
        if (!string.IsNullOrWhiteSpace(env))
            return new[] { new UpdateChannel("ambiente", env.Trim()) };

        var configured = SettingsService.Current.UpdateFeedUrl;
        if (!string.IsNullOrWhiteSpace(configured))
            return new[] { new UpdateChannel("configurado", configured.Trim()) };

        var branch = EffectiveBranch();
        var sufixo = string.Equals(branch.Name, DefaultBranch, StringComparison.OrdinalIgnoreCase) ? "" : " · " + branch.Name;

        return new[]
        {
            new UpdateChannel("GitHub" + sufixo,
                FeedFor(LocalConfig.Get(GitHubRepoKey), DefaultGitHubRepo, gitlab: false, branch.Name), "GitHub"),
            new UpdateChannel("GitLab" + sufixo,
                FeedFor(LocalConfig.Get(GitLabRepoKey), DefaultGitLabRepo, gitlab: true, branch.Name), "GitLab")
        };
    }

    /// <summary>
    /// Grava no <c>hub.log</c> o canal escolhido, de onde ele veio e a URL completa de cada provedor
    /// (UPD-004/UPD-005). É o que permite responder "por que consultou essa URL?" sem depender de
    /// reproduzir o problema na tela.
    /// </summary>
    public static void LogContext()
    {
        var branch = EffectiveBranch();
        AppPaths.Log($"update: canal «{branch.Name}» — origem: {branch.Source}" +
                     (string.IsNullOrWhiteSpace(branch.Recusado) ? "" : $" (valor recusado «{branch.Recusado}»)"));

        if (!string.IsNullOrWhiteSpace(SettingsService.Current.UpdateFeedUrl))
            AppPaths.Log("update: endereço fixo em settings.json (UpdateFeedUrl) — enquanto ele existir, " +
                         "o canal escolhido na tela não é consultado");

        foreach (var canal in Channels())
            AppPaths.Log($"update: consulta «{canal.Name}» ({canal.Provider}) — {canal.FeedUrl}");
    }

    /// <summary>
    /// Troca o canal em UM gesto (UPD-004): grava a escolha em <c>settings.json</c> e o espelho em
    /// <c>config.local.json</c>, e invalida o que era do canal anterior. Nome inválido não é aplicado.
    /// </summary>
    public static bool TrySetChannel(string? escolha, out string canal, out string erro)
    {
        canal = "";
        erro = "";

        var info = LerCanal(escolha, "Configurações");
        if (info is null)
        {
            erro = "informe o canal: " + string.Join(" ou ", BranchesConhecidas);
            return false;
        }

        if (!string.IsNullOrWhiteSpace(info.Recusado))
        {
            erro = $"canal inválido «{info.Recusado}»: use letras, dígitos, ponto, hífen ou sublinhado";
            return false;
        }

        var anterior = EffectiveBranch().Name;
        canal = info.Name;

        SettingsService.Current.UpdateBranch = info.Name;
        ResetChannelState();                       // nada do canal antigo sobrevive à troca
        SettingsService.Save();

        var gravou = LocalConfig.Set(ChannelKey, info.Name);
        AppPaths.Log($"update: canal trocado de «{anterior}» para «{info.Name}»" +
                     (gravou ? "" : " — config.local.json não pôde ser gravado (a escolha vale por settings.json)"));
        LogContext();
        return true;
    }

    /// <summary>
    /// Canal novo, estado velho não vale: descarta pacote baixado do canal anterior, a marca de "já
    /// avisei" e o resultado em memória. Sem isso o app ofereceria instalar um pacote do outro canal
    /// (comportamento híbrido depois da troca).
    /// </summary>
    public static void ResetChannelState()
    {
        try
        {
            if (Directory.Exists(AppPaths.UpdateDir))
                foreach (var dir in Directory.GetDirectories(AppPaths.UpdateDir))
                {
                    try { Directory.Delete(dir, true); }
                    catch (Exception ex) { AppPaths.Log($"update: não consegui apagar {dir} — {ex.Message}"); }
                }
        }
        catch (Exception ex) { AppPaths.Log("update: limpeza do canal falhou — " + ex.Message); }

        SettingsService.Current.PendingUpdateVersion = "";
        SettingsService.Current.NotifiedUpdateVersion = "";
        LastCheck = null;
    }

    /// <summary>
    /// Três formas aceitas: (a) manifesto/pasta — termina em <c>.json</c>, <c>file://</c>, UNC ou unidade;
    /// (b) repositório → monta o endereço do manifesto; (c) vazio → default embutido.
    /// Branch <c>main</c> usa a última release publicada; qualquer outra branch usa o
    /// <c>latest.json</c> versionado naquela branch (mesmo formato, mesma verificação de SHA-256 —
    /// não existe segundo caminho de download). O MESMO canal vale para GitHub e GitLab (UPD-002).
    /// </summary>
    private static string FeedFor(string configured, string fallbackRepo, bool gitlab, string branch)
    {
        var raw = string.IsNullOrWhiteSpace(configured) ? fallbackRepo : configured.Trim();
        if (LooksLikeFeed(raw)) return raw;

        var repo = raw.TrimEnd('/');

        if (!string.Equals(branch, DefaultBranch, StringComparison.OrdinalIgnoreCase))
        {
            return gitlab
                ? repo + "/-/raw/" + branch + "/latest.json"
                : repo + "/raw/" + branch + "/latest.json";
        }

        // GitLab: permalink da última release (funciona em self-hosted, sem API e sem token)
        return gitlab
            ? repo + "/-/releases/permalink/latest/downloads/latest.json"
            : repo + "/releases/latest/download/latest.json";
    }

    private static bool LooksLikeFeed(string value) =>
        value.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
        value.StartsWith("file://", StringComparison.OrdinalIgnoreCase) ||
        value.StartsWith(@"\\", StringComparison.Ordinal) ||
        (value.Length >= 3 && char.IsLetter(value[0]) && value[1] == ':' &&
         (value[2] == '\\' || value[2] == '/'));

    public static bool CheckDue(TimeSpan interval)
    {
        var raw = SettingsService.Current.LastUpdateCheckUtc;
        if (!DateTimeOffset.TryParse(raw, out var last)) return true;
        return DateTimeOffset.UtcNow - last >= interval;
    }

    // ---------------------------------------------------------------- verificação

    public static async Task<UpdateCheck> CheckAsync(CancellationToken ct = default)
    {
        var current = CurrentVersion;
        var now = DateTimeOffset.UtcNow;
        var canais = Channels();
        var falhas = new List<string>();

        // UPD-004: antes de sair para a rede, o log guarda canal escolhido, origem e as URLs.
        LogContext();

        // UPD-002: cada canal é tentado em ordem; o primeiro que resolver a release vale. "Falha" é
        // rede/DNS/timeout, 4xx-5xx (429 incluso), manifesto inválido ou pacote sem hash publicado.
        for (var i = 0; i < canais.Count; i++)
        {
            var canal = canais[i];
            var (resultado, motivo) = await TryCheckChannelAsync(canal, current, now, ct);

            if (resultado is not null)
            {
                if (falhas.Count > 0)
                    AppPaths.Log($"update: release resolvida no canal de fallback «{canal.Name}»");
                return resultado;
            }

            falhas.Add($"{canal.Name}: {motivo}");
            AppPaths.Log($"update: canal «{canal.Name}» falhou — {motivo}" +
                         (i < canais.Count - 1 ? "; tentando o próximo" : ""));
        }

        return new UpdateCheck
        {
            Ok = false, CurrentVersion = current, CheckedAtUtc = now, Channel = null,
            Error = "Não foi possível verificar atualizações. " + string.Join(" · ", falhas)
        };
    }

    /// <summary>Uma tentativa em um canal. Resultado nulo = falha, com o motivo para o log e a tela.</summary>
    private static async Task<(UpdateCheck? Result, string? Motivo)> TryCheckChannelAsync(
        UpdateChannel canal, string current, DateTimeOffset now, CancellationToken ct)
    {
        try
        {
            var feed = canal.FeedUrl;
            string json;

            // UPD-005: a URL completa de cada tentativa fica no log — inclusive quando dá certo.
            AppPaths.Log($"update: GET «{canal.Name}» — {feed}");

            // Canal em pasta (share de rede, %LOCALAPPDATA%, unidade mapeada): nada precisa ser
            // público. É o caminho natural em rede corporativa — o CI/analista copia a pasta lá.
            if (TryResolveLocal(feed, out var feedPath))
            {
                if (!File.Exists(feedPath)) return (null, $"canal não existe em {feedPath}");
                json = await File.ReadAllTextAsync(feedPath, ct);
            }
            else
            {
                if (!IsAllowedRemote(feed))
                    return (null, "canal recusado: só HTTPS (HTTP puro permite trocar o pacote no caminho)");

                using var http = CreateClient();
                using var resp = await http.GetAsync(feed, HttpCompletionOption.ResponseHeadersRead, ct);

                // Dois 404 diferentes: manifesto que não existe no canal (path/branch errado ou pipeline
                // que não publicou) × canal válido sem versão publicada. A mensagem diz qual é o caso.
                if (resp.StatusCode == HttpStatusCode.NotFound)
                    return (null, $"HTTP 404 em {feed} — nenhum manifesto publicado nesse canal " +
                                  "(confira se a branch existe e se o pipeline grava o latest.json nela)");
                if (resp.StatusCode == HttpStatusCode.Unauthorized || resp.StatusCode == HttpStatusCode.Forbidden)
                    return (null, $"acesso recusado (HTTP {(int)resp.StatusCode}) em {feed} — repositório privado exige token");
                if ((int)resp.StatusCode == 429)
                    return (null, $"limite de requisições (HTTP 429) em {feed}");
                if (!resp.IsSuccessStatusCode)
                    return (null, $"HTTP {(int)resp.StatusCode} em {feed}");

                json = await resp.Content.ReadAsStringAsync(ct);
            }

            var manifest = JsonSerializer.Deserialize<UpdateManifest>(json, JsonOptions);
            if (manifest is null || string.IsNullOrWhiteSpace(manifest.Version))
                return (null, $"manifesto inválido em {feed} (sem campo \"version\")");

            var latest = Rotulo(manifest.Version);
            var comparacao = CompareVersions(manifest.Version, current);

            // Pré-release só vale no canal que a publica (beta/rc); no main ela esconderia a estável.
            var estavel = string.Equals(EffectiveBranch().Name, DefaultBranch, StringComparison.OrdinalIgnoreCase);
            if (estavel && IsPreRelease(manifest.Version))
                return (null, $"manifesto publica pré-release {manifest.Version.Trim()} — o canal main só instala versão estável");

            if (comparacao == 0)
                return (new UpdateCheck
                {
                    Ok = true, Channel = canal.Name, ChannelFeed = feed, CurrentVersion = current,
                    LatestVersion = latest, CheckedAtUtc = now,
                    Message = $"Você está na versão mais recente ({current}) — canal {canal.Name}."
                }, null);

            var asset = PickAsset(manifest);
            if (asset is null)
                return (null, $"versão {latest} publicada em {feed} sem pacote para {AssetKey}");

            if (string.IsNullOrWhiteSpace(asset.Sha256))
                return (null, $"versão {latest} publicada em {feed} sem SHA-256 — download recusado por segurança");

            // UPD-004: trocar beta → main não pode rebaixar em silêncio. O pacote vai junto para a tela
            // poder oferecer a instalação da versão anterior com confirmação explícita.
            if (comparacao < 0)
            {
                AppPaths.Log($"update: canal «{canal.Name}» publica {latest}, anterior à instalada {current} — rebaixamento bloqueado");
                return (new UpdateCheck
                {
                    Ok = true, Channel = canal.Name, ChannelFeed = feed, CurrentVersion = current,
                    LatestVersion = latest, Notes = manifest.Notes, Asset = asset, Downgrade = true,
                    CheckedAtUtc = now,
                    Message = $"O canal {canal.Name} tem a versão {latest}, anterior à instalada ({current}). " +
                              "Não rebaixo sozinho: confirme na tela se quiser voltar."
                }, null);
            }

            AppPaths.Log($"update: canal «{canal.Name}» — versão {latest} disponível (instalada {current})");
            return (new UpdateCheck
            {
                Ok = true, Channel = canal.Name, ChannelFeed = feed, CurrentVersion = current,
                LatestVersion = latest, Notes = manifest.Notes, Asset = asset, CheckedAtUtc = now,
                Message = $"Atualização disponível: {latest}."
            }, null);
        }
        catch (Exception ex)
        {
            AppPaths.Log($"update check «{canal.Name}» falhou: " + ex.Message);
            return (null, ex.Message);
        }
    }

    private static UpdateAsset? PickAsset(UpdateManifest manifest)
    {
        if (manifest.Assets.TryGetValue(AssetKey, out var exact) && !string.IsNullOrWhiteSpace(exact.Url))
            return exact;
        // tolerância: manifesto antigo sem chave por arquitetura
        foreach (var pair in manifest.Assets)
            if (!string.IsNullOrWhiteSpace(pair.Value.Url)) return pair.Value;
        return null;
    }

    // ---------------------------------------------------------------- download

    /// <summary>
    /// Baixa o pacote, confere o SHA-256 e extrai. Devolve a pasta com o app novo.
    /// <paramref name="onStage"/> recebe o nome da etapa em curso ("baixando", "conferindo",
    /// "extraindo") — UPD-006: é o que permite ao log do atualizador registrar cada transição.
    /// </summary>
    public static async Task<string> DownloadAsync(UpdateCheck check, IProgress<double>? progress = null,
        CancellationToken ct = default, Action<string>? onStage = null)
    {
        var asset = check.Asset ?? throw new InvalidOperationException("Nenhum pacote para baixar.");
        var version = Rotulo(check.LatestVersion ?? "");
        var versionDir = Path.Combine(AppPaths.UpdateDir, version);
        var zipPath = Path.Combine(versionDir, "package.zip");
        var payloadDir = Path.Combine(versionDir, "payload");

        Directory.CreateDirectory(versionDir);
        progress?.Report(0);
        onStage?.Invoke("baixando");

        var hashOk = File.Exists(zipPath) && string.Equals(Sha256Of(zipPath), asset.Sha256,
            StringComparison.OrdinalIgnoreCase);

        if (!hashOk)
        {
            if (File.Exists(zipPath)) File.Delete(zipPath);

            // UPD-002: a URL relativa do manifesto é resolvida contra o canal que a publicou,
            // não contra um canal global — com fallback, os dois podem divergir.
            var location = ResolveAssetLocation(asset.Url, check.ChannelFeed);
            AppPaths.Log($"update: baixando do canal «{check.Channel ?? "?"}» — {location}");
            if (TryResolveLocal(location, out var assetPath))
            {
                if (!File.Exists(assetPath))
                    throw new FileNotFoundException("Pacote não encontrado no canal: " + assetPath);
                File.Copy(assetPath, zipPath, overwrite: true);
                progress?.Report(0.85);
            }
            else
            {
                if (!IsAllowedRemote(location))
                    throw new InvalidDataException("Pacote recusado: o endereço não é HTTPS — " + location);

                using var http = CreateClient();

                // UPD-011: baixa com RETOMADA (Range) e confere o tamanho. O caso de campo do 2.4.3
                // não foi truncamento: o manifesto carregava o tamanho de outra publicação e o
                // arquivo publicado era outro. Por isso o log guarda URL, código HTTP, headers e
                // bytes, e a mensagem distingue "faltou byte" de "o manifesto não é deste arquivo".
                const int maxTentativas = 4;
                long obtido = 0;
                for (var tentativa = 1; ; tentativa++)
                {
                    var config = $"{tentativa}/{maxTentativas}";
                    long progressoAntes = 0;
                    try
                    {
                        using var req = new HttpRequestMessage(HttpMethod.Get, location);
                        if (obtido > 0) req.Headers.Range = new RangeHeaderValue(obtido, null);

                        using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);

                        // 416: o que já está em disco é o arquivo inteiro (nada mais a pedir).
                        if (resp.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable) break;
                        resp.EnsureSuccessStatusCode();

                        // Se o servidor ignorar o Range e devolver 200 com o arquivo todo, recomeça do
                        // zero em vez de anexar o arquivo inteiro ao pedaço que já estava em disco.
                        var anexar = resp.StatusCode == HttpStatusCode.PartialContent && obtido > 0;
                        if (!anexar) obtido = 0;
                        progressoAntes = obtido;

                        var bytesResposta = resp.Content.Headers.ContentLength;
                        var total = bytesResposta is { } contentLength
                            ? obtido + contentLength
                            : (asset.Size > 0 ? asset.Size : 0);
                        var encoding = resp.Content.Headers.ContentEncoding.Count > 0
                            ? string.Join(",", resp.Content.Headers.ContentEncoding)
                            : "(nenhum)";

                        AppPaths.Log($"update: download {config} — HTTP {(int)resp.StatusCode} " +
                                     $"Content-Length={(bytesResposta?.ToString() ?? "(ausente)")} Content-Encoding={encoding} " +
                                     $"ja_no_disco={obtido} manifesto={asset.Size} url={location}");

                        await using (var source = await resp.Content.ReadAsStreamAsync(ct))
                        await using (var target = new FileStream(zipPath,
                            anexar ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None))
                        {
                            var buffer = new byte[81920];
                            int n;
                            while ((n = await source.ReadAsync(buffer, ct)) > 0)
                            {
                                await target.WriteAsync(buffer.AsMemory(0, n), ct);
                                obtido += n;
                                if (total > 0) progress?.Report(0.85 * Math.Min(1.0, (double)obtido / total));
                            }
                        }
                    }
                    catch (Exception ex) when (tentativa < maxTentativas && !ct.IsCancellationRequested)
                    {
                        // Conexão que cai no meio do corpo chega como exceção (com Content-Length
                        // anunciado): guarda o que já está em disco e retoma com Range.
                        AppPaths.Log($"update: download {config} interrompido — {ex.Message} " +
                                     $"(bytes_no_arquivo={obtido}) — retomando com Range");
                        await Task.Delay(400, ct);
                        continue;
                    }

                    AppPaths.Log($"update: download {config} terminou — bytes_no_arquivo={obtido} " +
                                 $"manifesto={asset.Size} url={location}");

                    if (asset.Size <= 0 || obtido >= asset.Size) break;
                    if (tentativa >= maxTentativas) break;
                    // Nada a mais para pedir (servidor entregou 0 byte a mais): insistir só
                    // gastaria tempo — o manifesto é de outro arquivo. Sai para a conferência.
                    if (obtido == progressoAntes && !ct.IsCancellationRequested) break;
                    // ficou curto: a próxima volta pede só o restante, com Range
                }

                if (asset.Size > 0 && obtido != asset.Size)
                {
                    var obtidoMb = (double)obtido / 1048576;
                    var alvoMb = (double)asset.Size / 1048576;
                    throw new InvalidDataException(
                        $"Download interrompido em {obtidoMb:0.0}/{alvoMb:0.0} MB — o arquivo publicado tem " +
                        $"{obtido} bytes e o manifesto pede {asset.Size} bytes. Se o arquivo estiver completo, " +
                        "o manifesto é de outra publicação (releia o canal).");
                }
            }

            var actual = Sha256Of(zipPath);
            if (!string.Equals(actual, asset.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(zipPath); } catch { }
                throw new InvalidDataException(
                    $"SHA-256 do pacote não confere (esperado {asset.Sha256}, recebido {actual}). Download descartado.");
            }
        }

        // Daqui até o fim não é mais rede: é conferência do pacote em disco e extração. São etapas
        // distintas no log (UPD-006) mesmo quando o zip já estava baixado e só faltava extrair.
        onStage?.Invoke("conferindo");
        progress?.Report(0.9);
        onStage?.Invoke("extraindo");
        if (Directory.Exists(payloadDir)) Directory.Delete(payloadDir, true);
        Directory.CreateDirectory(payloadDir);
        ZipFile.ExtractToDirectory(zipPath, payloadDir, overwriteFiles: true);
        progress?.Report(0.97);

        var payloadExeDir = FindPayloadRoot(payloadDir);
        if (payloadExeDir is null)
            throw new InvalidDataException("Pacote inválido: AnalistaHub.exe não encontrado dentro do .zip.");

        SettingsService.Current.PendingUpdateVersion = version;
        SettingsService.Save();
        progress?.Report(1.0);
        AppPaths.Log($"update: pacote {version} pronto em {payloadExeDir}");
        return payloadExeDir;
    }

    /// <summary>Aceita zip com o conteúdo na raiz ou dentro de uma única pasta.</summary>
    private static string? FindPayloadRoot(string payloadDir)
    {
        if (File.Exists(Path.Combine(payloadDir, "AnalistaHub.exe"))) return payloadDir;
        foreach (var dir in Directory.GetDirectories(payloadDir))
            if (File.Exists(Path.Combine(dir, "AnalistaHub.exe"))) return dir;
        return null;
    }

    public static string? PendingPayloadDir()
    {
        var version = SettingsService.Current.PendingUpdateVersion;
        if (string.IsNullOrWhiteSpace(version)) return null;
        var payload = Path.Combine(AppPaths.UpdateDir, version, "payload");
        var root = Directory.Exists(payload) ? FindPayloadRoot(payload) : null;
        return root;
    }

    // ---------------------------------------------------------------- aplicação

    public static string InstallDir =>
        (Environment.ProcessPath is not null
            ? Path.GetDirectoryName(Environment.ProcessPath)!
            : AppContext.BaseDirectory).TrimEnd('\\', '/');

    /// <summary>UPD-013: arquivo-sinal mantido durante a troca de pasta (apply-update.cmd).</summary>
    public static string LockPath => Path.Combine(AppPaths.UpdateDir, "aplicando.lock");

    /// <summary>
    /// UPD-013 — há troca de pasta em andamento? Enquanto o sinal existir, o app não pode relançar
    /// a si mesmo nem abrir instância nova: o processo vivo trava os arquivos da pasta e a cópia
    /// falha no meio (foi assim que a 2.5.3 deixou a instalação com metade de cada versão).
    /// Um sinal órfão (script morto) expira em 15 min para não impedir o app de abrir para sempre.
    /// </summary>
    public static bool UpdateEmAndamento()
    {
        try
        {
            if (!File.Exists(LockPath)) return false;
            return DateTime.Now - File.GetLastWriteTime(LockPath) < TimeSpan.FromMinutes(15);
        }
        catch { return false; }
    }

    /// <summary>
    /// Agenda a troca da pasta: grava apply-update.cmd, dispara desanexado e o chamador encerra o app.
    /// O script espera este processo sair, renomeia a pasta atual, move a nova, reabre e — se o app
    /// novo não subir — devolve a pasta antiga.
    /// </summary>
    public static bool ApplyAndRestart(string payloadDir, out string error)
    {
        error = "";
        try
        {
            if (!File.Exists(Path.Combine(payloadDir, "AnalistaHub.exe")))
            {
                error = "O pacote baixado não contém AnalistaHub.exe.";
                return false;
            }

            var install = InstallDir;
            if (install.Contains(@"\bin\Debug\", StringComparison.OrdinalIgnoreCase) ||
                install.Contains(@"\bin\Release\", StringComparison.OrdinalIgnoreCase))
            {
                error = "Atualização automática não se aplica rodando de pasta de build. Use dist\\AnalistaHub.";
                return false;
            }

            if (!IsWritable(install))
            {
                error = $"A pasta do programa não é gravável ({install}). Peça ao instalador para atualizar.";
                return false;
            }

            Directory.CreateDirectory(AppPaths.UpdateDir);
            var script = Path.Combine(AppPaths.UpdateDir, "apply-update.cmd");
            var pid = Environment.ProcessId;
            var exe = Path.Combine(install, "AnalistaHub.exe");
            File.WriteAllBytes(script, Encoding.UTF8.GetBytes(BuildApplyScript(pid, payloadDir, install, exe)));

            // UPD-013: marca que há troca de pasta em curso. Enquanto o lock existir, esta instância (ou
            // outra que abra) NÃO relança o app — o relanço no meio da troca trava os arquivos e o
            // robocopy falha, deixando a pasta com metade de cada versão (invariável: pasta mista).
            try { File.WriteAllText(LockPath, $"{pid}|{DateTime.Now:o}|{install}"); }
            catch (Exception ex) { AppPaths.Log("update: lock da troca não gravado — " + ex.Message); }

            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"\"{script}\"\"",
                WorkingDirectory = Path.GetTempPath(),
                CreateNoWindow = true,
                UseShellExecute = false
            };
            try { Process.Start(psi); }
            catch
            {
                try { File.Delete(LockPath); } catch { }
                throw;
            }
            AppPaths.Log($"update: aplicação agendada (pid={pid}, origem={payloadDir}, destino={install})");
            return true;
        }
        catch (Exception ex)
        {
            error = "Não foi possível agendar a atualização: " + ex.Message;
            AppPaths.Log("update apply: " + ex);
            return false;
        }
    }

    /// <summary>
    /// UPD-013 (diagnóstico/teste): o apply-update.cmd que seria agendado para este payload e esta
    /// pasta de instalação, sem agendar nada. Usado por build/test-upd013-apply.py para exercitar a
    /// troca de pasta num sandbox (o script real só roda contra a instalação de verdade).
    /// </summary>
    public static string ScriptForDiagnostico(string payloadDir, string installDir) =>
        BuildApplyScript(Environment.ProcessId, payloadDir, installDir,
            Path.Combine(installDir, "AnalistaHub.exe"));

    private static string BuildApplyScript(int pid, string payload, string install, string exe)
    {
        var log = Path.Combine(AppPaths.UpdateDir, "apply.log");
        var versionDir = Directory.GetParent(payload)?.FullName ?? payload;
        // CRLF explícito: cmd.exe com LF engole a última linha do bloco.
        // TODO comando externo vai por caminho absoluto (%SYS%): se o PATH do usuário tiver um
        // "find" ou "tasklist" diferente (Git/MSYS, por exemplo), a sonda falharia e o rollback
        // apagaria uma instalação boa. Custou uma tarde de diagnóstico.
        return string.Join("\r\n", new[]
        {
            "@echo off",
            "setlocal EnableExtensions",
            "set \"SYS=%SystemRoot%\\System32\"",
            "set \"TASKLIST=%SYS%\\tasklist.exe\"",
            "set \"FINDSTR=%SYS%\\findstr.exe\"",
            "set \"PING=%SYS%\\PING.EXE\"",
            $"set \"PID={pid}\"",
            $"set \"SRC={Cmd(payload)}\"",
            $"set \"DST={Cmd(install)}\"",
            $"set \"EXE={Cmd(exe)}\"",
            $"set \"LOG={Cmd(log)}\"",
            $"set \"UPD={Cmd(versionDir)}\"",
            $"set \"LOCK={Cmd(Path.Combine(AppPaths.UpdateDir, "aplicando.lock"))}\"",
            "echo [%DATE% %TIME%] inicio aplicar atualizacao >> \"%LOG%\"",
            "echo trocando> \"%LOCK%\"",
            "set /a N=0",
            ":wait",
            "\"%TASKLIST%\" /FI \"PID eq %PID%\" /NH 2>nul | \"%FINDSTR%\" /C:\" %PID% \" >nul",
            "if errorlevel 1 goto swap",
            "set /a N+=1",
            "if %N% GEQ 180 goto swap",
            "\"%PING%\" -n 2 127.0.0.1 >nul",
            "goto wait",
            ":swap",
            "echo [%DATE% %TIME%] processo saiu; tentando trocar a pasta >> \"%LOG%\"",
            "set \"BAK=%DST%.old\"",
            "set /a N=0",
            ":trymove",
            "rem UPD-013: o rename da pasta E o portao. Se algum processo (inclusive uma instancia do app",
            "rem ressuscitada por atalho/bandeja/vigia) ainda usa arquivo dentro de DST, o move falha e a",
            "rem gente NAO toca na pasta. Nunca mais espelhar por cima de pasta viva: foi assim que a 2.5.3",
            "rem deixou a instalacao com metade de cada versao (16/12/2026).",
            "if exist \"%BAK%\" rd /s /q \"%BAK%\" >> \"%LOG%\" 2>&1",
            "move \"%DST%\" \"%BAK%\" >> \"%LOG%\" 2>&1",
            "if not errorlevel 1 goto moved",
            "set /a N+=1",
            "if %N% GEQ 60 goto busy",
            "\"%PING%\" -n 2 127.0.0.1 >nul",
            "goto trymove",
            ":moved",
            "move \"%SRC%\" \"%DST%\" >> \"%LOG%\" 2>&1",
            "if errorlevel 1 goto rollback",
            "goto launch",
            ":busy",
            "echo [%DATE% %TIME%] pasta em uso ha 60s - atualizacao NAO aplicada, pasta intacta >> \"%LOG%\"",
            "if exist \"%LOCK%\" del /q \"%LOCK%\" >> \"%LOG%\" 2>&1",
            "exit /b 4",
            ":launch",
            "rem o lock sai ANTES de abrir o app novo (senao ele se recusa a subir)",
            "if exist \"%LOCK%\" del /q \"%LOCK%\" >> \"%LOG%\" 2>&1",
            "start \"\" /d \"%DST%\" \"%EXE%\"",
            "set /a N=0",
            ":probe",
            "\"%PING%\" -n 3 127.0.0.1 >nul",
            "\"%TASKLIST%\" /FI \"IMAGENAME eq AnalistaHub.exe\" /NH 2>nul > \"%TEMP%\\analistahub-probe.txt\"",
            "\"%FINDSTR%\" /I \"AnalistaHub.exe\" \"%TEMP%\\analistahub-probe.txt\" >nul",
            "if not errorlevel 1 goto ok",
            "set /a N+=1",
            "if %N% LSS 30 goto probe",
            "echo [%DATE% %TIME%] app novo nao subiu em 60s; voltando >> \"%LOG%\"",
            "\"%FINDSTR%\" /I \"AnalistaHub\" \"%TEMP%\\analistahub-probe.txt\" >> \"%LOG%\" 2>&1",
            "goto rollback",
            ":ok",
            "echo [%DATE% %TIME%] atualizacao concluida >> \"%LOG%\"",
            "if exist \"%BAK%\" rd /s /q \"%BAK%\" >> \"%LOG%\" 2>&1",
            "rd /s /q \"%UPD%\" >> \"%LOG%\" 2>&1",
            "exit /b 0",
            ":rollback",
            "rem a pasta nova so entra depois do rename: aqui DST normalmente nem existe",
            "if exist \"%DST%\" rd /s /q \"%DST%\" >> \"%LOG%\" 2>&1",
            "if exist \"%DST%\" goto rbfailed",
            "if exist \"%BAK%\" move \"%BAK%\" \"%DST%\" >> \"%LOG%\" 2>&1",
            "if not exist \"%DST%\\AnalistaHub.exe\" goto rbfailed",
            "if exist \"%LOCK%\" del /q \"%LOCK%\" >> \"%LOG%\" 2>&1",
            "start \"\" /d \"%DST%\" \"%EXE%\"",
            "rd /s /q \"%UPD%\" >> \"%LOG%\" 2>&1",
            "echo [%DATE% %TIME%] revertido >> \"%LOG%\"",
            "exit /b 1",
            ":rbfailed",
            "if exist \"%LOCK%\" del /q \"%LOCK%\" >> \"%LOG%\" 2>&1",
            "rd /s /q \"%UPD%\" >> \"%LOG%\" 2>&1",
            "echo [%DATE% %TIME%] nao foi possivel reverter; copia antiga em %BAK% >> \"%LOG%\"",
            "exit /b 3",
            ""
        });
    }

    /// <summary>
    /// Valor literal dentro de um .cmd: "%" é expandido pelo cmd na leitura da linha (pasta
    /// "C:\Users\a%PATH%b" viraria outro caminho e o rollback apagaria a pasta errada).
    /// </summary>
    private static string Cmd(string valor) => valor.Replace("%", "%%");

    // ---------------------------------------------------------------- utilitários

    /// <summary>
    /// O SHA-256 vem do mesmo manifesto que a URL: com HTTP puro quem está no caminho troca os dois
    /// juntos. Só HTTPS — HTTP apenas para loopback (servidor local dos testes).
    /// </summary>
    private static bool IsAllowedRemote(string url)
    {
        if (!Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme == Uri.UriSchemeHttps) return true;
        return uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback;
    }

    /// <summary>
    /// Versão com sufixo de pré-release (<c>2.5.0-beta.1</c>). Só é oferecida no canal que a publica —
    /// no <c>main</c> ela esconderia a estável.
    /// </summary>
    private static bool IsPreRelease(string version)
    {
        var v = (version ?? "").Trim();
        if (v.StartsWith('v') || v.StartsWith('V')) v = v[1..];
        var plus = v.IndexOf('+');
        if (plus >= 0) v = v[..plus];           // metadado de build não é pré-release
        return v.IndexOf('-') > 0;
    }

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("AnalistaHub-Updater/1.0");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }

    /// <summary>
    /// O canal pode ser uma pasta: UNC (<c>\\servidor\share\...</c>), unidade (<c>D:\...</c>) ou
    /// <c>file://</c>. Em rede corporativa isso dispensa hospedar qualquer coisa na internet.
    /// </summary>
    private static bool TryResolveLocal(string location, out string path)
    {
        path = "";
        if (string.IsNullOrWhiteSpace(location)) return false;
        var v = location.Trim();

        if (v.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            try { path = new Uri(v).LocalPath.Replace('/', '\\'); return true; }
            catch { return false; }
        }

        if (v.StartsWith(@"\\", StringComparison.Ordinal) ||
            (v.Length >= 3 && char.IsLetter(v[0]) && v[1] == ':' && (v[2] == '\\' || v[2] == '/')))
        {
            path = v.Replace('/', '\\');
            return true;
        }

        return false;
    }

    private static bool IsAbsoluteLocation(string location)
    {
        var v = (location ?? "").Trim();
        return v.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || v.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || v.StartsWith(@"\\", StringComparison.Ordinal)
            || v.StartsWith("file://", StringComparison.OrdinalIgnoreCase)
            || (v.Length >= 3 && char.IsLetter(v[0]) && v[1] == ':' && (v[2] == '\\' || v[2] == '/'));
    }

    /// <summary>URL/pasta relativa no manifesto é resolvida contra o canal (pasta do manifesto).</summary>
    private static string ResolveAssetLocation(string assetUrl, string? feedUrl)
    {
        var url = (assetUrl ?? "").Trim();
        if (IsAbsoluteLocation(url)) return url;

        var feed = string.IsNullOrWhiteSpace(feedUrl) ? FeedUrl : feedUrl!;
        if (TryResolveLocal(feed, out var feedPath))
            return Path.Combine(Path.GetDirectoryName(feedPath) ?? "", url.Replace('/', '\\'));

        return new Uri(new Uri(feed), url).ToString();
    }

    private static bool IsWritable(string dir)
    {
        try
        {
            var probe = Path.Combine(dir, ".update-probe-" + Guid.NewGuid().ToString("N")[..8]);
            File.WriteAllText(probe, "x");
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }

    private static string Sha256Of(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    /// <summary>
    /// Rótulo da versão para tela, pasta de download e aviso: tira só o "v" inicial e espaços e
    /// <b>mantém o sufixo de pré-release</b> (2.5.6-beta.2). Normalize continua existindo para as
    /// comparações por número-base (seção de changelog, verificação pós-atualização).
    /// </summary>
    public static string Rotulo(string version)
    {
        var v = (version ?? "").Trim();
        if (v.StartsWith('v') || v.StartsWith('V')) v = v[1..];
        return v;
    }

    public static string Normalize(string version)
    {
        var v = (version ?? "").Trim();
        if (v.StartsWith('v') || v.StartsWith('V')) v = v[1..];
        var cut = v.IndexOfAny(new[] { '-', '+' });
        if (cut > 0) v = v[..cut];
        return v.Trim();
    }

    /// <summary>Compara versões numéricas ("0.2.0" &gt; "0.1.9"). Texto sem número perde de qualquer versão.</summary>
    public static bool IsNewer(string latest, string current) => CompareVersions(latest, current) > 0;

    /// <summary>
    /// Compara versão publicada × instalada: &gt;0 mais nova, 0 igual, &lt;0 anterior (rebaixamento).
    /// Pré-release ordena ANTES da versão final do mesmo número (2.5.0-beta.1 &lt; 2.5.0), como em SemVer —
    /// antes o sufixo era descartado na normalização e a pré-release podia ser oferecida como final.
    /// </summary>
    public static int CompareVersions(string published, string installed)
    {
        var (pub, pubPre) = SplitVersion(published);
        var (cur, curPre) = SplitVersion(installed);

        for (var i = 0; i < 4; i++)
        {
            var c = pub[i].CompareTo(cur[i]);
            if (c != 0) return c;
        }

        if (pubPre.Count == 0 && curPre.Count == 0) return 0;
        if (pubPre.Count == 0) return 1;     // 2.5.0 > 2.5.0-beta.1
        if (curPre.Count == 0) return -1;

        for (var i = 0; i < Math.Min(pubPre.Count, curPre.Count); i++)
        {
            var a = pubPre[i];
            var b = curPre[i];
            var aNum = int.TryParse(a, out var an);
            var bNum = int.TryParse(b, out var bn);

            if (aNum && bNum)
            {
                var c = an.CompareTo(bn);
                if (c != 0) return c;
            }
            else if (aNum) return -1;        // numérico < alfanumérico
            else if (bNum) return 1;
            else
            {
                var c = string.CompareOrdinal(a, b);
                if (c != 0) return c;
            }
        }

        return pubPre.Count.CompareTo(curPre.Count);
    }

    /// <summary>Núcleo numérico (4 posições) + identificadores de pré-release (metadado de build sai fora).</summary>
    private static (int[] Core, List<string> Pre) SplitVersion(string version)
    {
        var v = (version ?? "").Trim().TrimStart('v', 'V');

        var build = v.IndexOf('+');
        if (build >= 0) v = v[..build];

        var pre = new List<string>();
        var dash = v.IndexOf('-');
        if (dash > 0)
        {
            pre = v[(dash + 1)..].Split('.', StringSplitOptions.RemoveEmptyEntries).ToList();
            v = v[..dash];
        }

        var core = new int[4];
        var parts = v.Split('.');
        for (var i = 0; i < Math.Min(4, parts.Length); i++)
            int.TryParse(parts[i], out core[i]);

        return (core, pre);
    }

    /// <summary>Texto humano do estado da última verificação (usado na tela e no CLI).</summary>
    public static string Describe(UpdateCheck check)
    {
        if (!check.Ok) return check.Error ?? "Falha ao verificar atualizações.";
        if (check.Downgrade)
            return check.Message ?? $"O canal tem a versão anterior {check.LatestVersion} (instalada {check.CurrentVersion}).";
        if (check.HasUpdate)
            return $"Atualização disponível: v{check.LatestVersion} (instalada: v{check.CurrentVersion}).";
        return check.Message ?? $"Você está na versão mais recente (v{check.CurrentVersion}).";
    }
}

public sealed class UpdateManifest
{
    public int Schema { get; set; } = 1;
    public string Version { get; set; } = "";
    public string? Notes { get; set; }
    public string? PublishedAt { get; set; }
    public Dictionary<string, UpdateAsset> Assets { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class UpdateAsset
{
    public string Url { get; set; } = "";
    public string? Sha256 { get; set; }
    public long Size { get; set; }
}

/// <summary>Resultado de uma verificação. HasUpdate só é verdadeiro com pacote e hash presentes.</summary>
public sealed class UpdateCheck
{
    public bool Ok { get; init; }
    /// <summary>Canal que resolveu esta verificação (GitHub, GitLab, ambiente, configurado).</summary>
    public string? Channel { get; init; }
    /// <summary>Manifesto do canal usado — base para resolver URL relativa do pacote.</summary>
    public string? ChannelFeed { get; init; }
    public string CurrentVersion { get; init; } = "";
    public string? LatestVersion { get; init; }
    public string? Notes { get; init; }
    public UpdateAsset? Asset { get; init; }
    public string? Message { get; init; }
    public string? Error { get; init; }
    public DateTimeOffset CheckedAtUtc { get; init; }
    /// <summary>
    /// UPD-004: o canal publica uma versão ANTERIOR à instalada. O pacote vem no resultado, mas
    /// <see cref="HasUpdate"/> fica falso — instalar exige confirmação explícita na tela.
    /// </summary>
    public bool Downgrade { get; init; }
    public bool HasUpdate => Ok && !Downgrade && Asset is not null && !string.IsNullOrWhiteSpace(LatestVersion);
}

/// <summary>Um canal de atualização: nome (para log e tela), endereço do manifesto e o provedor.</summary>
public sealed record UpdateChannel(string Name, string FeedUrl, string Provider = "");
