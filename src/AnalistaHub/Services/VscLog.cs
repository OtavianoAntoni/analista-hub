using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;

namespace AnalistaHub.Services;

/// <summary>
/// Leitura do Log Monitor do VSC (a mesma tela do ASP <c>/voipadmin/logmon.asp</c>) direto pela API que
/// a página usa: <c>logmon-reader.ashx?a=log&amp;logfile=…&amp;filter=…&amp;pos=…</c>.
///
/// O ASP é só a casca: o cursor de byte vem no cabeçalho <c>X-Logmon-Pos</c> e cada resposta traz um
/// bloco de ~32 KB já alinhado em linha. O protótipo em Python (vsc-recon/vsc_scan.py) provou a
/// semântica; esta classe é a mesma leitura, em C#, para o painel do HUB (VSC-001).
///
/// Regras que vieram medidas do alvo e não podem ser "simplificadas":
///   • <c>seq</c> NÃO é único no arquivo (vários escritores): a ordem é a posição no arquivo;
///   • o relógio do VSC pode estar horas fora do relógio local: a janela é medida no relógio do VSC;
///   • a sessão da chamada tem filhas do media relay (<c>&lt;sess&gt;-&lt;ip&gt;-&lt;porta&gt;-&lt;n&gt;</c>) com as portas de áudio;
///   • o arquivo rotaciona por tamanho: um <c>logfile</c> pode começar depois da janela pedida.
/// </summary>
public static partial class VscLog
{
    public const int Chunk = 32_000;
    private const int Overlap = 300;      // 0,9% mais bytes e nenhuma linha cortada na borda

    /// <summary>Teto de janela padrão quando o aparelho não declara o seu (minutos).</summary>
    public const int DefaultMaxMinutes = 30;

    /// <summary>
    /// Concorrência por aparelho (R8). Não é escolha estética: rajadas de 8 conexões coincidiram com
    /// VSC parando de responder HTTP durante a análise. Dois é o teto seguro, e o custo do RJ (25 KB/s)
    /// torna a leitura sequencial-gentil a única opção viável.
    /// </summary>
    private const int Workers = 2;

    /// <summary>Tentativas por bloco em reset/timeout (backoff exponencial + jitter). HTTP 4xx não repete.</summary>
    private const int Attempts = 3;

    /// <summary>Teto de blocos por consulta (~38 MB de log): acima disso a consulta é recusada com motivo.</summary>
    private const int MaxChunksPerScan = 1200;

    private static readonly HttpClient Http = new(new HttpClientHandler { UseProxy = false })
    {
        Timeout = TimeSpan.FromSeconds(30)
    };

    /// <summary>
    /// O VSC serve as páginas em windows-1252 (charset declarado no ASP). O .NET moderno só traz
    /// UTF-8/UTF-16 por padrão: sem registrar o provider de code pages, ler o log estoura
    /// "No data is available for encoding 1252".
    /// </summary>
    static VscLog() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    // ------------------------------------------------------------------ transporte

    /// <summary>Um VSC da frota. <paramref name="Label"/> é o que aparece nos chips (rótulo escolhido por quem configura).</summary>
    public sealed record Host(string Label, string Address, int Port = 80, int MaxMinutes = 0, string Ddds = "",
        string Proxy = "")
    {
        public string BaseUrl => $"http://{Address}:{Port}/voipadmin";

        /// <summary>
        /// Proxy/SBC SIP da região deste aparelho, como foi configurado (<c>host[:porta]</c>, porta
        /// 5060 por omissão). Vazio = a frota não declara proxy e o painel não sonda nada (VSC-006).
        /// </summary>
        public bool HasProxy => !string.IsNullOrWhiteSpace(Proxy);

        /// <summary>
        /// Teto de janela deste aparelho, em minutos (R8). Não é limitação técnica: é **custo** — o VSC
        /// mais movimentado é lido a ~25 KB/s, então 1 minuto de log custa ~15 s de leitura. Zero = teto
        /// padrão (<see cref="DefaultMaxMinutes"/>).
        /// </summary>
        public int EffectiveCap => MaxMinutes > 0 ? MaxMinutes : DefaultMaxMinutes;

        /// <summary>DDDs que este aparelho atende (mapa informado na configuração da máquina).</summary>
        public int[] DddList => Ddds
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => int.TryParse(p, out var n) && n >= 10 && n <= 99 ? n : 0)
            .Where(n => n > 0)
            .Distinct()
            .ToArray();

        public bool Handles(int ddd) => DddList.Contains(ddd);
    }

    /// <summary>Resultado da escolha de aparelho pelo DDD: quem consultar e por quê (texto para a tela).</summary>
    public sealed record RouteResult(List<Host> Hosts, int? Ddd, string Note);

    /// <summary>
    /// HOME-004 — disponibilidade agregada da frota, para o dot do vsc-log no Início.
    /// </summary>
    public enum FleetAvailability
    {
        /// <summary>Nenhuma sonda ainda, ou nenhum servidor cadastrado.</summary>
        Desconhecida,
        /// <summary>Todos os servidores responderam (verde).</summary>
        TodosOk,
        /// <summary>Pelo menos um não respondeu (laranja).</summary>
        AlgumFalhou,
        /// <summary>Nenhum respondeu (vermelho) — com um servidor só, é este o caso.</summary>
        TodosFalharam
    }

    private static FleetAvailability _disponibilidade = FleetAvailability.Desconhecida;
    private static DateTime _disponibilidadeQuando = DateTime.MinValue;

    /// <summary>Último agregado conhecido e quando foi medido.</summary>
    public static FleetAvailability Disponibilidade => _disponibilidade;
    public static DateTime DisponibilidadeQuando => _disponibilidadeQuando;

    /// <summary>
    /// Publica o resultado de uma rodada de sonda (painel aberto ou Início aberto). O estado só
    /// dispara repintura quando MUDA — evita avisar a UI a cada 5 s sem necessidade.
    /// </summary>
    public static void PublicarDisponibilidade(int responderam, int total)
    {
        var novo = total == 0 ? FleetAvailability.Desconhecida
                 : responderam == total ? FleetAvailability.TodosOk
                 : responderam == 0 ? FleetAvailability.TodosFalharam
                 : FleetAvailability.AlgumFalhou;

        var mudou = novo != _disponibilidade;
        _disponibilidade = novo;
        _disponibilidadeQuando = DateTime.Now;
        AppPaths.Log($"VscLog: disponibilidade da frota {responderam}/{total} → {novo}");
        if (mudou) ToolStatusService.Notify("vsc-log");
    }

    /// <summary>
    /// HOME-004: sonda a frota agora (HTTP, timeout de 3 s, em paralelo) e publica o agregado. É o
    /// que o Início chama a cada 60 s com a página aberta; o painel do VSC já sonda a cada 5 s e
    /// publica pela mesma porta.
    /// </summary>
    public static async Task SondarDisponibilidadeAsync(CancellationToken ct = default)
    {
        var fleet = Fleet();
        if (fleet.Count == 0)
        {
            PublicarDisponibilidade(0, 0);
            return;
        }

        var responderam = 0;
        var tarefas = fleet.Select(async host =>
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(3));
                var (arquivo, tip) = await StateAsync(host, cts.Token);
                if (arquivo.Length > 0 && tip > 0) Interlocked.Increment(ref responderam);
            }
            catch { /* não respondeu */ }
        });
        await Task.WhenAll(tarefas);
        PublicarDisponibilidade(responderam, fleet.Count);
    }

    /// <summary>
    /// Frota lida do <c>config.local.json</c> (ou da página da ferramenta, em Configurações):
    /// <c>"vsc-log.vscs": ["VSC 1|192.0.2.10", "VSC 2|192.0.2.11:8080|10"]</c>.
    /// O terceiro campo é o teto de janela do aparelho, em minutos (opcional).
    /// Chave ausente = painel abre avisando o que falta. O endereço NUNCA fica no repositório.
    /// </summary>
    public static List<Host> Fleet()
    {
        var list = new List<Host>();

        foreach (var raw in LocalConfig.GetList("vsc-log.vscs"))
        {
            var item = raw.Trim();
            if (item.Length == 0) continue;

            // RÓTULO|endereço[:porta]|teto_em_minutos|DDDs|proxy_SIP — só o endereço é obrigatório
            var partes = item.Split('|', StringSplitOptions.TrimEntries);
            var temRotulo = partes.Length >= 2;
            var label = temRotulo ? partes[0] : "";
            var addr = temRotulo ? partes[1] : partes[0];
            var teto = 0;
            if (partes.Length >= 3) int.TryParse(partes[2], out teto);
            var ddds = partes.Length >= 4 ? partes[3] : "";
            var proxy = partes.Length >= 5 ? partes[4] : "";

            var port = 80;
            var colon = addr.LastIndexOf(':');
            if (colon > 0 && int.TryParse(addr[(colon + 1)..], out var p) && p > 0 && p <= 65535)
            {
                port = p;
                addr = addr[..colon];
            }

            if (addr.Length == 0) continue;
            list.Add(new Host(label.Length > 0 ? label : addr, addr, port, Math.Clamp(teto, 0, 24 * 60), ddds,
                proxy));
        }

        if (list.Count == 0)
        {
            var single = LocalConfig.Get("vsc-log.host");
            if (!string.IsNullOrWhiteSpace(single))
            {
                var port = 80;
                var addr = single.Trim();
                var colon = addr.LastIndexOf(':');
                if (colon > 0 && int.TryParse(addr[(colon + 1)..], out var p) && p > 0 && p <= 65535)
                {
                    port = p;
                    addr = addr[..colon];
                }
                list.Add(new Host(addr, addr, port));
            }
        }

        return list;
    }

    internal sealed record ChunkRead(string Body, long Pos);

    private static string ReaderUrl(Host host, string logFile, long pos, string filter)
    {
        var q = "a=log&logfile=" + Uri.EscapeDataString(logFile) +
                "&filter=" + Uri.EscapeDataString(filter ?? "") +
                "&from=&pos=" + pos.ToString(CultureInfo.InvariantCulture) + "&ff=0";
        return host.BaseUrl + "/logmon-reader.ashx?" + q;
    }

    /// <summary>
    /// Uma leitura de ~32 KB. Em reset/timeout repete com backoff exponencial + jitter (R8): o IIS
    /// derruba conexões quando vê rajada, e insistir em paralelo piora. Resposta HTTP do app (4xx/5xx)
    /// não repete — o motivo é do pedido, não da rede.
    /// </summary>
    internal static async Task<ChunkRead> ReadChunkAsync(Host host, string logFile, long pos, string filter, CancellationToken ct)
    {
        for (var tentativa = 0; ; tentativa++)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, ReaderUrl(host, logFile, pos, filter));
                using var response = await Http.SendAsync(request, ct).ConfigureAwait(false);
                var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                var body = Encoding.GetEncoding(1252).GetString(bytes);

                if (!response.IsSuccessStatusCode)
                {
                    // 4xx/5xx: o VSC respondeu, então repetir não resolve
                    throw new VscException($"o VSC respondeu HTTP {(int)response.StatusCode} ao ler o log",
                        response.StatusCode);
                }

                long newPos = -1;
                if (response.Headers.TryGetValues("X-Logmon-Pos", out var values))
                    long.TryParse(values.FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out newPos);

                return new ChunkRead(body, newPos);
            }
            catch (OperationCanceledException) { throw; }
            catch (VscException) { throw; }
            catch (Exception ex)
            {
                if (tentativa >= Attempts - 1)
                    throw new VscException("sem resposta do VSC (" + host.Label + ") — verifique a VPN", ex);

                var espera = 500 * (1 << tentativa) + Random.Shared.Next(0, 400);
                AppPaths.Log($"VscLog: {host.Label} falhou na posição {pos} ({ex.GetType().Name}) — " +
                             $"tentativa {tentativa + 2}/{Attempts} em {espera} ms");
                await Task.Delay(espera, ct).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Arquivo que o ASP está servindo agora e o tamanho (EOF) em bytes.</summary>
    public static async Task<(string LogFile, long Tip)> StateAsync(Host host, CancellationToken ct)
    {
        try
        {
            using var response = await Http.GetAsync(host.BaseUrl + "/logmon.asp", ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            var html = Encoding.GetEncoding(1252).GetString(bytes);

            var lf = Regex.Match(html, "logfile:\\s*\"([^\"]*)\"");
            var pos = Regex.Match(html, "pos:\\s*(\\d+)");

            return (lf.Success ? lf.Groups[1].Value : "",
                    pos.Success ? long.Parse(pos.Groups[1].Value, CultureInfo.InvariantCulture) : 0);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            // a sonda de disponibilidade repete (5 s no painel, 60 s no Início): a pilha completa
            // só vai para o log uma vez a cada 5 min por servidor — senão o hub.log vira stack traces
            var agora = DateTime.Now;
            bool logar;
            lock (_ultimoErroStateLock)
            {
                logar = !_ultimoErroState.TryGetValue(host.Label, out var antes) ||
                        agora - antes > TimeSpan.FromMinutes(5);
                if (logar) _ultimoErroState[host.Label] = agora;
            }
            if (logar) AppPaths.Log("VscLog.StateAsync: " + ex);
            throw new VscException("não consegui abrir o monitor em " + host.Label + " (" + host.Address + ")", ex);
        }
    }

    private static readonly Dictionary<string, DateTime> _ultimoErroState = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object _ultimoErroStateLock = new();

    /// <summary>
    /// Segundos entre o relógio do VSC e o relógio local (medido na última linha do arquivo).
    /// Cada aparelho tem o seu — o VSC de SP mediu +3h01 (fuso errado no servidor). Sem isso, "últimos
    /// 15 minutos" procura um horário que não existe no log e a varredura volta vazia.
    /// </summary>
    public static async Task<double> ClockOffsetAsync(Host host, string logFile, long tip, CancellationToken ct)
    {
        var start = Math.Max(0, tip - Chunk);
        var tail = await ReadChunkAsync(host, logFile, start, "", ct).ConfigureAwait(false);
        var recs = ParseHtml(tail.Body, start);
        if (recs.Count == 0) return 0;

        var ts = recs[^1].Ts;
        var norm = Regex.Replace(ts, "\\s+", " ");
        var now = DateTime.Now;
        if (!DateTime.TryParseExact(now.Year + " " + norm, "yyyy MMM d H:mm:ss",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var log)) return 0;

        var diff = (log - now).TotalSeconds;
        // virada de mês: o dia do log pode ser do mês anterior/seguinte
        if (diff > 12 * 3600) diff -= 31 * 86400;
        else if (diff < -12 * 3600) diff += 31 * 86400;
        return diff;
    }

    /// <summary>Menor posição cujo primeiro registro tem timestamp ≥ <paramref name="target"/> (relógio do VSC).</summary>
    private static async Task<long> PosAtAsync(Host host, string logFile, string target, long lo, long hi, CancellationToken ct)
    {
        var key = TsKey(target);
        var guard = 0;
        while (hi - lo > Chunk && guard++ < 40)
        {
            var mid = lo + (hi - lo) / 2;
            var chunk = await ReadChunkAsync(host, logFile, mid, "", ct).ConfigureAwait(false);
            var first = ParseHtml(chunk.Body, mid).FirstOrDefault();
            if (first is null) break;
            if (TsKey(first.Ts) <= key) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    /// <summary>Lê [start, end) em pedaços paralelos com sobreposição (ordem preservada pelo offset).</summary>
    private static async Task<List<(long Base, string Body)>> BackfillAsync(Host host, string logFile, long start, long end, CancellationToken ct)
    {
        var stride = Chunk - Overlap;
        var offsets = new List<long>();
        for (var o = start; o < end; o += stride) offsets.Add(o);
        if (offsets.Count == 0) offsets.Add(start);

        // R8: teto de requisições por consulta. Recusar com motivo é melhor que arrastar o aparelho.
        if (offsets.Count > MaxChunksPerScan)
            throw new VscException($"janela grande demais para {host.Label}: {offsets.Count} blocos " +
                                   $"(teto {MaxChunksPerScan} por consulta). Reduza a janela.");

        var bodies = new string[offsets.Count];
        for (var i = 0; i < offsets.Count; i += Workers)
        {
            var batch = new List<Task<(int Index, ChunkRead Read)>>();
            for (var j = i; j < Math.Min(i + Workers, offsets.Count); j++)
            {
                var index = j;
                var pos = offsets[j];
                batch.Add(Task.Run(async () =>
                    (index, await ReadChunkAsync(host, logFile, pos, "", ct).ConfigureAwait(false)), ct));
            }

            var results = await Task.WhenAll(batch).ConfigureAwait(false);
            foreach (var (index, read) in results) bodies[index] = read.Body;
        }

        var list = new List<(long, string)>(offsets.Count);
        for (var i = 0; i < offsets.Count; i++) list.Add((offsets[i], bodies[i] ?? ""));
        return list;
    }

    // ------------------------------------------------------------------ parsing

    private static readonly Regex ReSpan =
        new("<span class=\"log-line log-([^\"]*)\">(.*?)</span>", RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex ReLine = new(
        "^(?<seq>\\d+)\\s*(?:[!*>]{1,2})?\\s+" +
        "(?<ts>[A-Z][a-z]{2}\\s+\\d{1,2}\\s+\\d{2}:\\d{2}:\\d{2})\\s+" +
        "(?<node>\\S+)\\s+(?<rest>.*)$",
        RegexOptions.Compiled);

    private static readonly Regex ReTag = new("\\w+\\[[^\\]]*\\]:", RegexOptions.Compiled);
    private static readonly Regex ReBracket = new("\\[([^\\]]+)\\]", RegexOptions.Compiled);
    private static readonly Regex ReCacheSess = new("([A-Za-z0-9:._@-]+)-z9hG4bK", RegexOptions.Compiled);
    private static readonly Regex ReCode = new("### SIP CODE \\w+ ###\\s+(\\d{3})", RegexOptions.Compiled);
    private static readonly Regex ReResp = new("RX SIP/2\\.0 (\\d{3})", RegexOptions.Compiled);
    private static readonly Regex ReInvite = new("INVITE (sip:[^\\s@]+)@([\\d.]+)", RegexOptions.Compiled);
    private static readonly Regex ReDisc = new("disconnect reason\\s*=\\s*(\\d+)\\s*-\\s*([^\\-]+)", RegexOptions.Compiled);
    private static readonly Regex ReCdr = new("CDR .*?: (\\d+) - Disconnect Reason: (\\d+) - ([^-]+) - (\\d+)", RegexOptions.Compiled);
    private static readonly Regex ReRoutes = new("(\\d+) routes found", RegexOptions.Compiled);
    private static readonly Regex RePort = new(
        "Portability Results: \\(DB: '([^']*)'\\).*?Search Value: '([^']*)'\\) / \\(Return Values: '([^']*)'",
        RegexOptions.Compiled);
    private static readonly Regex ReFromTo = new(
        "\\bRX SIP INVITE FROM:([\\d.]+)\\s*:\\s*sip:(\\S+?)@\\S+\\s*-->\\s*(sip:\\S+)", RegexOptions.Compiled);

    /// <summary>Uma linha de log já separada em campos.</summary>
    public sealed record Record(int Seq, string Ts, string Category, string? Session, string Text, long At)
    {
        public string When => Regex.Replace(Ts, "\\s+", " ");
    }

    /// <summary>
    /// Separa os <c>&lt;span class="log-line log-CATEGORIA"&gt;</c> em registros. Linha cortada na borda
    /// do bloco (sem número de sequência/timestamp) é descartada — a sobreposição da varredura traz o
    /// texto completo do bloco seguinte.
    /// </summary>
    public static List<Record> ParseHtml(string html, long baseOffset)
    {
        var list = new List<Record>();
        if (string.IsNullOrEmpty(html)) return list;

        foreach (Match m in ReSpan.Matches(html))
        {
            var category = m.Groups[1].Value;
            var raw = WebUtility.HtmlDecode(m.Groups[2].Value).TrimEnd('\r', '\n');

            var lm = ReLine.Match(raw);
            if (!lm.Success) continue;

            var rest = lm.Groups["rest"].Value;
            list.Add(new Record(
                Seq: int.TryParse(lm.Groups["seq"].Value, out var seq) ? seq : 0,
                Ts: lm.Groups["ts"].Value,
                Category: category,
                Session: SessionOf(rest),
                Text: rest,
                At: baseOffset * 1000 + list.Count));
        }
        return list;
    }

    private static string? SessionOf(string rest)
    {
        var tag = ReTag.Match(rest);
        var tail = tag.Success ? rest[(tag.Index + tag.Length)..] : rest;

        var bracket = ReBracket.Match(tail);
        if (bracket.Success) return bracket.Groups[1].Value;

        var cache = ReCacheSess.Match(rest);
        return cache.Success ? cache.Groups[1].Value : null;
    }

    /// <summary>
    /// Remove o que a sobreposição duplicou. A ordem é a posição no arquivo, nunca o <c>seq</c>.
    /// </summary>
    public static List<Record> Dedupe(IEnumerable<Record> records)
    {
        var seen = new HashSet<(string, int, string)>();
        var ordered = records.OrderBy(r => r.At);
        var list = new List<Record>();
        foreach (var r in ordered)
        {
            if (!seen.Add((r.Ts, r.Seq, r.Text))) continue;
            list.Add(r);
        }
        return list;
    }

    // ------------------------------------------------------------------ sessão

    /// <summary>Uma rota tentada: o R-URI pedido, os destinos por onde passou e os códigos recebidos.</summary>
    public sealed class Route
    {
        public string Uri { get; set; } = "";
        public List<string> Ips { get; } = new();
        public string FirstTs { get; set; } = "";
        public List<(string Ts, int Code)> Codes { get; } = new();
        public int? Final => Codes.Count > 0 ? Codes[^1].Code : null;
        public string Destinations => string.Join(" → ", Ips);
    }

    public sealed class Session
    {
        public required string Id { get; init; }
        public required string Vsc { get; init; }
        public List<Record> Records { get; } = new();

        public string Start => Records.Count > 0 ? Records[0].When : "";
        public string StartTime => Records.Count > 0 ? Regex.Replace(Records[0].Ts, "\\s+", " ").Split(' ')[^1] : "";

        public List<Route> Attempts()
        {
            var list = new List<Route>();
            foreach (var r in Records)
            {
                foreach (Match m in ReInvite.Matches(r.Text))
                {
                    var uri = m.Groups[1].Value;
                    var ip = m.Groups[2].Value;
                    if (list.Count == 0 || list[^1].Uri != uri)
                        list.Add(new Route { Uri = uri, FirstTs = r.When });

                    if (!list[^1].Ips.Contains(ip)) list[^1].Ips.Add(ip);
                }

                if (list.Count == 0) continue;

                var codes = ReCode.Matches(r.Text);
                if (codes.Count > 0)
                {
                    foreach (Match m in codes) list[^1].Codes.Add((r.When, int.Parse(m.Groups[1].Value)));
                }
                else
                {
                    foreach (Match m in ReResp.Matches(r.Text))
                        list[^1].Codes.Add((r.When, int.Parse(m.Groups[1].Value)));
                }
            }
            return list;
        }

        /// <summary>(duração em segundos, motivo do disconnect, texto, id do CDR)</summary>
        public (int Duration, int Disconnect, string Text, string Id)? Cdr()
        {
            foreach (var r in Records)
            {
                var m = ReCdr.Match(r.Text);
                if (!m.Success) continue;
                return (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value),
                        m.Groups[3].Value.Trim(), m.Groups[4].Value);
            }
            return null;
        }

        public (int Code, string Text)? Disconnect()
        {
            var cdr = Cdr();
            if (cdr is not null) return (cdr.Value.Disconnect, cdr.Value.Text);

            foreach (var r in Records)
            {
                var m = ReDisc.Match(r.Text);
                if (m.Success) return (int.Parse(m.Groups[1].Value), m.Groups[2].Value.Trim());
            }
            return null;
        }

        /// <summary>
        /// Código que explica o desfecho: 200 se alguma rota atendeu; senão o mais frequente,
        /// ignorando 487 (consequência de outra recusa, não causa).
        /// </summary>
        public (int? Code, string Meaning) Cause()
        {
            var finals = Attempts().Select(a => a.Final).Where(c => c.HasValue).Select(c => c!.Value).ToList();
            if (finals.Count == 0) return (null, "");
            if (finals.Contains(200)) return (200, VscSip.Meaning(200));

            var without487 = finals.Where(c => c != 487).ToList();
            var pool = without487.Count > 0 ? without487 : finals;
            var code = pool.GroupBy(c => c).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key).First().Key;
            return (code, VscSip.Meaning(code));
        }

        public string Kind
        {
            get
            {
                if (Attempts().Count > 0) return "CHAMADA";
                if (Records.Any(r => r.Category == "Registrar")) return "REGISTRO";
                return "OUTRO";
            }
        }

        /// <summary>Portas de áudio do media relay (prova de "sem áudio" ou áudio em uma via).</summary>
        public (string? Ports, List<string> Events, string? Relay) Media()
        {
            string? ports = null;
            string? relay = null;
            var events = new List<string>();

            foreach (var r in Records)
            {
                var m = Regex.Match(r.Text, "Audio Ports (\\d+)-(\\d+) (assigned|have been released)");
                if (m.Success)
                {
                    ports = m.Groups[1].Value + "-" + m.Groups[2].Value;
                    events.Add(m.Groups[3].Value);
                }

                var x = Regex.Match(r.Text, "Response: (OK|\\S+)\\|([\\d.]+):(\\d+)");
                if (x.Success) relay = x.Groups[2].Value + ":" + x.Groups[3].Value + " " + x.Groups[1].Value;
            }

            return (ports, events, relay);
        }

        public (string OriginIp, string OriginNumber, string Requested)? FromTo()
        {
            foreach (var r in Records)
            {
                var m = ReFromTo.Match(r.Text);
                if (m.Success) return (m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value);
            }
            return null;
        }

        public (int Routes, string? PortDb, string? PortValue, List<string> PortReturn) Info()
        {
            var routes = 0;
            string? db = null, value = null;
            var ret = new List<string>();

            foreach (var r in Records)
            {
                var m = ReRoutes.Match(r.Text);
                if (m.Success) routes = int.Parse(m.Groups[1].Value);

                var p = RePort.Match(r.Text);
                if (p.Success)
                {
                    db = p.Groups[1].Value;
                    value = p.Groups[2].Value;
                    ret = p.Groups[3].Value.Split("','", StringSplitOptions.RemoveEmptyEntries).ToList();
                }
            }
            return (routes, db, value, ret);
        }

        public string RegOutcome()
        {
            var last = "";
            foreach (var r in Records)
            {
                foreach (var (key, message) in RegistrationOutcomes)
                    if (r.Text.Contains(key, StringComparison.OrdinalIgnoreCase)) last = message;
            }
            return last.Length > 0 ? last : (Records.Count > 0 ? Truncate(Records[^1].Text, 90) : "");
        }

        public bool Destroyed => Records.Any(r => r.Text.Contains("DESTROYED", StringComparison.Ordinal));

        /// <summary>Frase curta do desfecho + tom para a tela (ok | bad | warn | none).</summary>
        public (string Text, string Tone) Verdict()
        {
            var attempts = Attempts();
            var (code, _) = Cause();
            if (code is null && attempts.Count > 0) code = attempts[^1].Final;

            var cdr = Cdr();
            var disc = Disconnect();
            var duration = cdr is null ? "" : $" · {cdr.Value.Duration}s tarifados";

            if (Kind == "REGISTRO")
            {
                var outcome = RegOutcome();
                var ok = outcome.Contains("bind", StringComparison.OrdinalIgnoreCase);
                return ("REGISTRO " + (ok ? "OK" : "COM FALHA") + (outcome.Length > 0 ? " — " + outcome : ""),
                        ok ? "ok" : "bad");
            }

            if (code == 200) return ("ATENDIDA (200)" + duration, "ok");

            if (code is not null)
            {
                var meaning = VscSip.Meaning(code.Value);
                var recusadas = attempts.Count(a => a.Final == code.Value);
                var extra = code == 603 && recusadas > 1 ? $" — {recusadas} rotas recusaram" : "";
                var tone = code.Value == 487 ? "warn" : "bad";
                return ($"FALHA {code}{(meaning.Length > 0 ? " — " + meaning : "")}{extra}{duration}", tone);
            }

            if (disc is not null)
                return ($"SEM RESPOSTA SIP — disconnect {disc.Value.Code} ({VscSip.DisconnectMeaning(disc.Value.Code, disc.Value.Text)}){duration}", "warn");

            if (!Destroyed) return ("INCOMPLETA — sessão ainda aberta (ou sem CDR nesta janela)", "warn");

            return ("INDETERMINADA", "warn");
        }

        public string RawText() => string.Join(Environment.NewLine,
            Records.Select(r => $"{r.Seq,-8}{r.When}  {r.Text}"));
    }

    /// <summary>
    /// Recorte pronto para o ticket: cabeçalho, estado do proxy, rotas na ordem, mídia, CDR e veredito.
    /// Vive aqui (e não na janela) porque o --vsc-scan imprime o mesmo texto — uma redação só.
    /// <paramref name="proxyLine"/> (VSC-006) entra logo abaixo do cabeçalho: é o estado do tronco no
    /// momento da consulta e é o que sustenta "não era o SBC" na conversa com o NOC.
    /// </summary>
    public static string Evidence(Session session, string? proxyLine = null)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"VSC {session.Vsc} · sessão {session.Id}");
        sb.AppendLine($"início {session.Start} · {session.Records.Count} linhas de log");
        if (!string.IsNullOrWhiteSpace(proxyLine)) sb.AppendLine(proxyLine);

        var fromTo = session.FromTo();
        if (fromTo is not null)
            sb.AppendLine($"origem {fromTo.Value.OriginNumber} ({fromTo.Value.OriginIp}) → pedido {fromTo.Value.Requested}");

        // VSC-009: o contador "N rotas na tabela" saiu também da evidência; fica só a portabilidade
        var (_, _, _, portReturn) = session.Info();
        if (portReturn.Count > 0)
            sb.AppendLine($"portabilidade {string.Join(", ", portReturn)}");

        var cause = session.Cause().Code;
        var attempts = session.Attempts();
        for (var i = 0; i < attempts.Count; i++)
        {
            var route = attempts[i];
            var code = route.Final;
            var meaning = code.HasValue ? VscSip.Meaning(code.Value) : "sem resposta";
            var mark = code.HasValue && cause.HasValue && code == cause && cause != 200 ? "   <== causa" : "";
            sb.AppendLine($"  {i + 1}. {route.Uri} → {route.Destinations}  {code?.ToString() ?? "—"} {meaning}{mark}");
        }

        var media = session.Media();
        if (media.Ports is not null)
            sb.AppendLine($"mídia: portas {media.Ports} ({string.Join(", ", media.Events)})" +
                          (media.Relay is null ? "" : $" · relay {media.Relay}"));

        var cdr = session.Cdr();
        if (cdr is not null)
            sb.AppendLine($"CDR {cdr.Value.Id} · {cdr.Value.Duration}s · disconnect {cdr.Value.Disconnect} " +
                          $"({VscSip.DisconnectMeaning(cdr.Value.Disconnect, cdr.Value.Text)})");

        var (verdict, _) = session.Verdict();
        sb.AppendLine($"VEREDITO: {verdict}");
        return sb.ToString().TrimEnd();
    }

    private static readonly (string Key, string Message)[] RegistrationOutcomes =
    {
        ("invalid digest", "senha/digest recusado (credencial errada)"),
        ("Updating bind", "registrado (bind atualizado)"),
        ("not found", "alias não encontrado na base (número não provisionado)"),
        ("Unauthorized", "401 não autorizado"),
        ("Expired", "registro expirado")
    };

    // ------------------------------------------------------------------ coleta

    public sealed class ScanResult
    {
        public required Host Host { get; init; }
        public string LogFile { get; set; } = "";
        public double ClockOffsetSeconds { get; set; }
        public bool WindowTruncated { get; set; }
        public string FirstLineWhen { get; set; } = "";
        public int Lines { get; set; }

        /// <summary>Janela pedida por quem chamou (minutos).</summary>
        public int MinutesRequested { get; set; }

        /// <summary>Janela realmente lida — limitada pelo teto do aparelho (R8).</summary>
        public int MinutesUsed { get; set; }

        /// <summary>O teto do aparelho cortou a janela pedida?</summary>
        public bool Capped => MinutesUsed < MinutesRequested;

        public List<Session> Sessions { get; } = new();
        public string? Error { get; set; }
        public TimeSpan Elapsed { get; set; }
        public bool Ok => Error is null;
    }

    /// <summary>
    /// Consulta retroativa: procura o número na janela pedida (em minutos, relógio do VSC) e devolve as
    /// sessões que o mencionam, já com as filhas do media relay.
    ///
    /// A janela é limitada pelo teto do aparelho (R8): não é limitação técnica, é custo — o VSC mais
    /// movimentado é lido a ~25 KB/s, então 1 minuto de log custa ~15 s. <see cref="ScanResult.Capped"/>
    /// diz quando o teto cortou o pedido, e a tela mostra isso em vez de mentir sobre a janela.
    /// </summary>
    public static async Task<ScanResult> ScanAsync(Host host, string number, string? origin, int minutes,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var pedido = Math.Clamp(minutes, 1, 24 * 60);
        var usado = Math.Max(1, Math.Min(pedido, host.EffectiveCap));
        var result = new ScanResult { Host = host, MinutesRequested = pedido, MinutesUsed = usado };
        try
        {
            var (logFile, tip) = await StateAsync(host, ct).ConfigureAwait(false);
            if (logFile.Length == 0) logFile = DefaultLogFile();
            result.LogFile = logFile;

            var offset = await ClockOffsetAsync(host, logFile, tip, ct).ConfigureAwait(false);
            result.ClockOffsetSeconds = offset;

            var target = DateTime.Now.AddSeconds(offset).AddMinutes(-usado);
            var targetTs = TsOf(target);

            var start = await PosAtAsync(host, logFile, targetTs, 0, tip, ct).ConfigureAwait(false);
            var parts = await BackfillAsync(host, logFile, start, tip, ct).ConfigureAwait(false);

            var records = new List<Record>();
            foreach (var (b, body) in parts) records.AddRange(ParseHtml(body, b));
            records = Dedupe(records);

            result.Lines = records.Count;
            if (records.Count > 0) result.FirstLineWhen = records[0].When;
            result.WindowTruncated = records.Count > 0 && start == 0 && TsKey(targetTs) <= TsKey(records[0].Ts);

            var terms = Terms(number, origin);
            foreach (var session in Group(records, terms, host.Label)) result.Sessions.Add(session);
        }
        catch (OperationCanceledException) { throw; }
        catch (VscException ex)
        {
            result.Error = ex.Message;
        }
        catch (Exception ex)
        {
            AppPaths.Log("VscLog.ScanAsync: " + ex);
            result.Error = "falha ao ler o log do VSC: " + ex.Message;
        }

        sw.Stop();
        result.Elapsed = sw.Elapsed;
        AppPaths.Log($"VscLog: {host.Label} · {number} · janela {result.MinutesUsed} min" +
                     (result.Capped ? $" (pedido {result.MinutesRequested}, teto do aparelho)" : "") +
                     $" · {result.Lines} linhas · {result.Sessions.Count} sessão(ões) · {sw.ElapsedMilliseconds} ms" +
                     (result.Error is null ? "" : " · ERRO " + result.Error));
        return result;
    }

    private static string DefaultLogFile() => "Monitor-" + DateTime.Today.ToString("yyyyMMdd") + "-00h00.log";

    /// <summary>
    /// Escolhe o aparelho pelo DDD do número (VSC-005). O mapa DDD→aparelho é configuração da máquina
    /// (nunca do repositório): cada linha da frota pode declarar os DDDs que atende.
    ///
    /// Sem DDD reconhecível, ou com DDD fora do mapa, devolve a frota inteira e explica o motivo — a
    /// ferramenta não deixa de consultar em silêncio.
    /// </summary>
    public static RouteResult RouteByDdd(string number, IReadOnlyList<Host> fleet)
    {
        var digits = new string((number ?? "").Where(char.IsDigit).ToArray());
        if (digits.StartsWith("55", StringComparison.Ordinal) && digits.Length >= 12) digits = digits[2..];

        if (digits.Length < 10)
            return new RouteResult(fleet.ToList(), null, "número sem DDD — consultando todos os aparelhos");

        if (!int.TryParse(digits[..2], out var ddd) || ddd < 11)
            return new RouteResult(fleet.ToList(), null, "DDD inválido — consultando todos os aparelhos");

        var donos = fleet.Where(h => h.Handles(ddd)).ToList();
        if (donos.Count == 0)
            return new RouteResult(fleet.ToList(), ddd,
                $"DDD {ddd} não está no mapa — consultando todos os aparelhos");

        var nota = donos.Count == 1
            ? $"DDD {ddd} → {donos[0].Label}"
            : $"DDD {ddd} → {string.Join(" + ", donos.Select(h => h.Label))}";
        return new RouteResult(donos, ddd, nota);
    }

    /// <summary>Termos de busca a partir do número digitado (VSC-003). O log traz o número como foi discado —
    /// com ou sem 55, com ou sem o 9º dígito. Buscar só a forma digitada é o F10 do workflow manual.
    /// </summary>
    public static List<string> Terms(string number, string? origin)
    {
        var terms = new List<string>();

        foreach (var raw in new[] { number, origin })
        {
            var digits = new string((raw ?? "").Where(char.IsDigit).ToArray());
            if (digits.Length < 8) continue;

            void Add(string t)
            {
                if (t.Length >= 8 && !terms.Contains(t)) terms.Add(t);
            }

            Add(digits);
            if (digits.StartsWith("55", StringComparison.Ordinal) && digits.Length >= 12) Add(digits[2..]);

            var local = digits.StartsWith("55", StringComparison.Ordinal) ? digits[2..] : digits;
            if (local.Length == 11 && local[2] == '9') Add(digits.Replace(local, local[..2] + local[3..]));
            else if (local.Length == 10) Add(digits.Replace(local, local[..2] + "9" + local[2..]));
        }

        return terms;
    }

    /// <summary>
    /// Agrupa por sessão (o 2º par de colchetes da linha = id da tentativa). Sessões-filhas do media
    /// relay (<c>&lt;sess&gt;-&lt;ip&gt;-&lt;porta&gt;-&lt;n&gt;</c>) entram na sessão da chamada: é nelas que ficam as
    /// linhas de <c>SIPRELAY</c> com as portas de áudio.
    /// </summary>
    public static List<Session> Group(List<Record> records, List<string> terms, string vscLabel)
    {
        var hits = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in records)
        {
            if (r.Session is null) continue;
            foreach (var term in terms)
                if (r.Text.Contains(term, StringComparison.Ordinal)) { hits.Add(r.Session); break; }
        }

        string? ParentOf(string? sid)
        {
            if (sid is null) return null;
            if (hits.Contains(sid)) return sid;
            foreach (var hit in hits)
                if (sid.StartsWith(hit + "-", StringComparison.Ordinal)) return hit;
            return null;
        }

        var byId = new Dictionary<string, Session>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var r in records)
        {
            var parent = ParentOf(r.Session);
            if (parent is null) continue;

            if (!byId.TryGetValue(parent, out var session))
            {
                session = new Session { Id = parent, Vsc = vscLabel };
                byId[parent] = session;
                order.Add(parent);
            }
            session.Records.Add(r);
        }

        return order.Select(id => byId[id])
            .OrderBy(s => s.Records[0].At)
            .ToList();
    }

    // ------------------------------------------------------------------ utilidades

    public static string TsOf(DateTime moment) =>
        moment.ToString("MMM", CultureInfo.InvariantCulture) + " " +
        moment.Day.ToString(CultureInfo.InvariantCulture) + " " +
        moment.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>'Dec  3 14:05:20' → comparável dentro do mesmo mês (dia * 1e6 + hhmmss).</summary>
    public static long TsKey(string ts)
    {
        var parts = Regex.Split(ts.Trim(), "\\s+");
        if (parts.Length < 3) return -1;
        var hms = parts[2].Replace(":", "");
        _ = int.TryParse(parts[1], out var day);
        _ = int.TryParse(hms, out var time);
        return (long)day * 1_000_000 + time;
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";

    public static string HumanOffset(double seconds)
    {
        if (Math.Abs(seconds) < 120) return "";
        var sign = seconds >= 0 ? "+" : "-";
        var span = TimeSpan.FromSeconds(Math.Abs(seconds));
        return $"relógio do VSC {sign}{(int)span.TotalHours}h{span.Minutes:00}";
    }
}

/// <summary>
/// Cursor de leitura ao vivo: segue o log a partir de um ponto e devolve só o que chegou de novo.
/// Sem filtro do servidor de propósito — a escuta casa os termos localmente e aceita as variações
/// do número (com/sem 55, com/sem 9º dígito), o que o filtro de substring única não faz.
/// </summary>
public sealed class VscLiveCursor
{
    private readonly VscLog.Host _host;
    private readonly List<VscLog.Record> _buffer = new();
    private readonly HashSet<(string Ts, int Seq, string Text)> _seen = new();
    private string _logFile = "";
    private long _pos;

    public VscLiveCursor(VscLog.Host host, int rewindBytes = VscLog.Chunk)
    {
        _host = host;
        Rewind = rewindBytes;
    }

    public int Rewind { get; }
    public VscLog.Host Host => _host;
    public string LogFile => _logFile;
    public long Pos => _pos;
    public bool Started { get; private set; }
    public IReadOnlyList<VscLog.Record> Buffer => _buffer;

    /// <summary>
    /// Depois de uma falha (VSC fora do ar), este cursor fica de fora por um tempo. Sem isso um
    /// aparelho inalcançável trava a escuta a cada ciclo esperando o tempo limite do HTTP.
    /// </summary>
    public DateTime SkipUntil { get; set; } = DateTime.MinValue;

    /// <summary>Lê o que apareceu desde o último ciclo. Devolve quantas linhas novas entraram.</summary>
    public async Task<int> PollAsync(CancellationToken ct)
    {
        if (!Started)
        {
            var (logFile, tip) = await VscLog.StateAsync(_host, ct).ConfigureAwait(false);
            _logFile = logFile.Length > 0 ? logFile : "Monitor-" + DateTime.Today.ToString("yyyyMMdd") + "-00h00.log";
            // começa um pouco antes do fim: a chamada pode ter começado segundos atrás
            _pos = Math.Max(0, tip - Rewind);
            Started = true;
        }

        var added = 0;
        // no máximo 40 blocos por ciclo: se o log andou muito, o próximo ciclo continua de onde parou
        for (var guard = 0; guard < 40; guard++)
        {
            var read = await VscLog.ReadChunkAsync(_host, _logFile, _pos, "", ct).ConfigureAwait(false);
            if (read.Pos <= _pos) break;

            foreach (var rec in VscLog.ParseHtml(read.Body, _pos))
            {
                if (!_seen.Add((rec.Ts, rec.Seq, rec.Text))) continue;
                _buffer.Add(rec);
                added++;
            }

            _pos = read.Pos;
            if (read.Body.Length < VscLog.Chunk * 0.9) break;   // chegou ao fim do arquivo
        }

        // memória limitada: uma escuta longa não pode crescer sem fim
        const int maxBuffer = 20_000;
        if (_buffer.Count > maxBuffer)
        {
            var excess = _buffer.Count - maxBuffer;
            _buffer.RemoveRange(0, excess);
        }

        return added;
    }
}

/// <summary>Falha de leitura do VSC com mensagem pronta para a tela.</summary>
public sealed class VscException : Exception
{
    public HttpStatusCode? Status { get; }

    public VscException(string message, Exception? inner = null) : base(message, inner) { }

    public VscException(string message, HttpStatusCode status, Exception? inner = null) : base(message, inner) =>
        Status = status;
}

/// <summary>Vocabulário SIP usado no veredito — o mesmo do protótipo validado.</summary>
public static class VscSip
{
    private static readonly Dictionary<int, string> Codes = new()
    {
        [100] = "Trying", [180] = "Ringing (chamando)", [183] = "Session Progress (audio/early media)",
        [200] = "ATENDIDA", [202] = "Accepted", [301] = "Moved", [302] = "Moved temporarily",
        [400] = "Bad Request", [401] = "Unauthorized", [402] = "Payment required",
        [403] = "Forbidden (bloqueado)", [404] = "Not Found (rota/numero inexistente no destino)",
        [405] = "Method not allowed", [406] = "Not acceptable", [407] = "Proxy auth required",
        [408] = "Request Timeout (sem resposta)", [410] = "Gone", [415] = "Unsupported media",
        [420] = "Bad extension", [480] = "Temporarily Unavailable", [481] = "Call/Transaction not exist",
        [482] = "Loop detected", [483] = "Too Many Hops", [484] = "Address Incomplete",
        [486] = "Busy Here (ocupado)", [487] = "Request Terminated", [488] = "Not acceptable here",
        [500] = "Server internal error", [501] = "Not implemented", [502] = "Bad gateway",
        [503] = "Service Unavailable", [504] = "Server timeout", [505] = "Version not supported",
        [600] = "Busy Everywhere", [603] = "Decline (recusada)", [604] = "Does Not Exist Anywhere",
        [606] = "Not Acceptable"
    };

    private static readonly Dictionary<int, string> Disconnects = new()
    {
        [16] = "Normal call clearing", [17] = "User busy", [18] = "No user responding",
        [19] = "No answer from user", [21] = "Call rejected", [22] = "Number changed",
        [27] = "Destination out of order", [28] = "Invalid number format",
        [29] = "Facility rejected", [31] = "Normal, unspecified", [34] = "No circuit available",
        [38] = "Network out of order", [41] = "Temporary failure", [42] = "Switching equipment congestion",
        [47] = "Resource unavailable", [63] = "Service/option not available",
        [102] = "Timer expired", [111] = "Protocol error", [127] = "Internetworking, unspecified"
    };

    public static string Meaning(int code) => Codes.TryGetValue(code, out var text) ? text : "";

    public static string DisconnectMeaning(int code, string fallback) =>
        Disconnects.TryGetValue(code, out var text) ? text : fallback;
}
