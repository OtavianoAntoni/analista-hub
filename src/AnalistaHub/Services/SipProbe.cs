using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace AnalistaHub.Services;

/// <summary>Estado do proxy SIP de uma região, na leitura que a tela mostra (VSC-006).</summary>
public enum ProxyState
{
    /// <summary>O proxy devolveu uma resposta SIP (200, 401, 403, 407…) — está vivo e falando SIP.</summary>
    Ok,

    /// <summary>Atingível na camada de transporte (TCP/5060 aberto ou ICMP), mas NÃO respondeu SIP.</summary>
    Alive,

    /// <summary>DNS não resolveu, ou nada respondeu (nem TCP, nem ICMP) — sem caminho.</summary>
    Down
}

/// <summary>
/// Resultado de uma sonda de proxy SIP. Vive aqui (e não na janela) porque o <c>--vsc-scan</c> e o
/// <c>--sip-probe</c> imprimem o mesmo texto — uma redação só, como na <see cref="VscLog.Evidence"/>.
/// </summary>
public sealed record ProxyCheck(
    string Label,
    string Address,
    int Port,
    string Ip,
    ProxyState State,
    string StatusLine,
    int? StatusCode,
    string Server,
    long Ms,
    string Detail,
    bool ViaPublicDns = false)
{
    /// <summary>Falso quando a linha da frota não declara proxy — não há o que sondar.</summary>
    public bool Configured => Address.Length > 0;

    /// <summary>Veredito curto: o que o analista lê primeiro.</summary>
    public string Verdict => State switch
    {
        ProxyState.Ok => "OK",
        ProxyState.Alive => "sem resposta SIP",
        _ => "sem caminho"
    };

    /// <summary>
    /// Linha do cabeçalho da janela: <c>Proxy: OK (SP, 67 ms)</c>. Quando não é OK, o motivo entra
    /// entre parênteses no lugar do tempo — é o dado que decide o próximo passo.
    /// </summary>
    public string HeaderText
    {
        get
        {
            if (!Configured) return $"Proxy: não configurado ({Label})";
            return State switch
            {
                ProxyState.Ok => $"Proxy: OK ({Label}, {Ms} ms)",
                ProxyState.Alive => $"Proxy: sem resposta SIP ({Label} — {Detail})",
                _ => $"Proxy: sem caminho ({Label} — {Detail})"
            };
        }
    }

    /// <summary>
    /// Linha do recorte do ticket. Leva o endereço porque evidência sem o alvo não se audita:
    /// <c>Proxy SP (192.0.2.10): SIP/2.0 200 Ok · 67 ms · Server: VSC</c>.
    /// </summary>
    public string EvidenceLine
    {
        get
        {
            var alvo = $"{Label} ({Address}" + (Port != 5060 ? $":{Port}" : "") + ")";
            var quando = State == ProxyState.Ok ? $" · {Ms} ms" : " · " + Detail;
            var servidor = Server.Length > 0 ? $" · Server: {Server}" : "";
            var dns = ViaPublicDns && Ip.Length > 0 ? $" · ip {Ip} (DNS público; o interno não conhece o nome)" : "";
            return State == ProxyState.Ok
                ? $"Proxy {alvo}: {StatusLine}{quando}{servidor}{dns}"
                : $"Proxy {alvo}: {Verdict}{quando}{dns}";
        }
    }
}

/// <summary>
/// Prova de vida do proxy/SBC SIP — a mesma pergunta do script guiado <c>sip-probe.py</c>, agora dentro
/// do HUB para o painel do VSC Log responder sozinho "o proxy da região está de pé?".
///
/// <para><b>É read-only:</b> manda um <c>OPTIONS</c> anônimo em UDP/5060 (o mesmo pacote do script
/// validado), não registra número, não abre chamada e não altera configuração nenhuma.</para>
///
/// <para><b>Três estados, medidos e não presumidos</b> (decisão de produto VSC-006): resposta SIP (UDP
/// ou TCP) = OK; sem SIP mas com ICMP respondendo = "sem resposta SIP"; sem SIP e sem ICMP (ou DNS
/// quebrado) = "sem caminho". O meio-termo existe porque o pool público da operadora responde ping a
/// partir da rede do analista mas descarta o <c>OPTIONS</c> — pintar isso de vermelho seria mentir sobre
/// o caminho. <b>TCP aberto não vale como prova de vida:</b> medido nesta rede, o proxy corporativo
/// completa o handshake até para 192.0.2.1 (faixa de documentação); quem prova vida é a resposta SIP ou
/// o ICMP.</para>
/// </summary>
public static class SipProbe
{
    public const int DefaultSipPort = 5060;

    /// <summary>Estado de quando a linha da frota não declara proxy: nada a sondar, e a tela diz isso.</summary>
    public static ProxyCheck NotConfigured(string label) =>
        new(label, "", DefaultSipPort, "", ProxyState.Down, "", null, "", 0, "proxy não configurado");

    /// <summary>
    /// Sonda o proxy. <paramref name="address"/> aceita <c>host[:porta]</c> (porta SIP opcional, 5060
    /// quando omitida). Nunca lança: falha de rede vira <see cref="ProxyState.Down"/> com o motivo.
    /// </summary>
    public static async Task<ProxyCheck> CheckAsync(string label, string? address, int timeoutMs = 2000,
        CancellationToken ct = default)
    {
        var texto = (address ?? "").Trim();
        if (texto.Length == 0) return NotConfigured(label);

        var porta = DefaultSipPort;
        var alvo = texto;
        var doisPontos = texto.LastIndexOf(':');
        if (doisPontos > 0 && int.TryParse(texto[(doisPontos + 1)..], out var p) && p is > 0 and <= 65535)
        {
            porta = p;
            alvo = texto[..doisPontos];
        }

        var sw = Stopwatch.StartNew();

        // 1. DNS/endereço — sem isso não há o que sondar (o script devolve o mesmo motivo).
        //    Se o DNS da estação não conhece o nome, tenta o DNS público: o caso real medido é o proxy
        //    da região existir publicamente e o DNS corporativo responder NXDOMAIN — exatamente o
        //    "proxy não resolve" que o guia de telefonia manda desconfiar do DNS, não do SBC.
        IPAddress? ip = null;
        var viaPublico = false;
        try
        {
            ip = await ResolveAsync(alvo, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new ProxyCheck(label, texto, porta, "", ProxyState.Down, "", null, "", 0, "sonda cancelada");
        }
        catch (Exception)
        {
            ip = null;   // segue para o DNS público
        }

        if (ip is null && !IPAddress.TryParse(alvo, out _))
        {
            ip = await ResolvePublicAsync(alvo, ct).ConfigureAwait(false);
            viaPublico = ip is not null;
        }

        if (ip is null)
            return new ProxyCheck(label, texto, porta, "", ProxyState.Down, "", null, "", 0,
                "DNS não resolveu o nome (nem no interno, nem no público)");

        // 2. OPTIONS em UDP — o teste que o NOC usa. Resposta SIP = proxy vivo.
        var (linha, codigo, servidor) = await OptionsUdpAsync(ip, porta, timeoutMs, sw, ct).ConfigureAwait(false);
        if (linha.Length > 0)
        {
            sw.Stop();
            return new ProxyCheck(label, texto, porta, ip.ToString(), ProxyState.Ok, linha, codigo, servidor,
                sw.ElapsedMilliseconds, "", viaPublico);
        }

        // 3. O mesmo OPTIONS por TCP: SBC que não atende UDP pode atender TCP (medido: o SBC interno
        //    responde 200 Ok nos dois). Só a resposta SIP conta como vida.
        var tcp2 = await OptionsTcpAsync(ip, porta, timeoutMs, sw, ct).ConfigureAwait(false);
        if (tcp2.Linha.Length > 0)
        {
            sw.Stop();
            return new ProxyCheck(label, texto, porta, ip.ToString(), ProxyState.Ok, tcp2.Linha, tcp2.Code,
                tcp2.Server, sw.ElapsedMilliseconds, "", viaPublico);
        }

        // 4. Sem SIP: separar "existe caminho" de "não existe".
        //    AQUI NÃO SE USA "TCP abriu" como prova de vida: nesta rede o proxy corporativo completa o
        //    handshake para QUALQUER destino — medido, 192.0.2.1:5060 (faixa de documentação, RFC 5737)
        //    "conecta". TCP aberto, portanto, não distingue SBC de interceptação; ICMP ainda distingue.
        var icmp = await PingAsync(ip, Math.Min(timeoutMs, 1500)).ConfigureAwait(false);
        if (icmp == IPStatus.Success)
            return new ProxyCheck(label, texto, porta, ip.ToString(), ProxyState.Alive, "", null, "", 0,
                "ICMP responde", viaPublico);

        return new ProxyCheck(label, texto, porta, ip.ToString(), ProxyState.Down, "", null, "", 0,
            "sem SIP e sem ICMP (" + IcmpReason(icmp) + ")", viaPublico);
    }

    /// <summary>
    /// Tradução do status ICMP para o que o analista precisa ler. O caso que motivou:
    /// <c>ping.exe</c> conta "TTL expirado em trânsito" como pacote recebido (6/6, 0% de perda) e
    /// esconde uma rota em loop; a API devolve <see cref="IPStatus.TtlExpired"/> e aqui isso vira
    /// "rota em loop" em vez de "sem caminho".
    /// </summary>
    private static string IcmpReason(IPStatus status) => status switch
    {
        IPStatus.TtlExpired => "rota em loop — TTL expirado no caminho",
        IPStatus.TimedOut => "ICMP sem resposta",
        IPStatus.DestinationHostUnreachable => "host inalcançável",
        IPStatus.DestinationNetworkUnreachable => "rede inalcançável",
        IPStatus.DestinationPortUnreachable => "porta inalcançável",
        IPStatus.DestinationProhibited => "destino proibido pela rede",
        IPStatus.Unknown => "ICMP indisponível nesta máquina",
        _ => status.ToString()
    };

    private static async Task<IPAddress?> ResolveAsync(string nome, CancellationToken ct)
    {
        if (IPAddress.TryParse(nome, out var literal)) return literal;

        var enderecos = await Dns.GetHostAddressesAsync(nome, ct).ConfigureAwait(false);
        return enderecos.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
               ?? enderecos.FirstOrDefault();
    }

    /// <summary>DNS público usado só quando o da estação não conhece o nome (medido: proxy do grupo
    /// existe publicamente e o DNS corporativo devolve NXDOMAIN).</summary>
    private static readonly string[] PublicDns = { "8.8.8.8", "1.1.1.1" };

    /// <summary>
    /// Resolve por consulta A direta ao DNS público (UDP/53), sem depender de <c>nslookup</c>.
    /// Devolve <c>null</c> quando nenhum dos servidores responde — aí o motivo é rede/política, não o nome.
    /// </summary>
    private static async Task<IPAddress?> ResolvePublicAsync(string nome, CancellationToken ct)
    {
        foreach (var servidor in PublicDns)
        {
            var ip = await QueryAAsync(nome, servidor, 1500, ct).ConfigureAwait(false);
            if (ip is not null) return ip;
        }
        return null;
    }

    private static async Task<IPAddress?> QueryAAsync(string nome, string servidor, int timeoutMs,
        CancellationToken ct)
    {
        using var udp = new UdpClient();
        try
        {
            udp.Connect(servidor, 53);
            await udp.SendAsync(MontarConsultaDns(nome), ct).ConfigureAwait(false);

            using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limite.CancelAfter(timeoutMs);
            var resposta = await udp.ReceiveAsync(limite.Token).ConfigureAwait(false);
            return PrimeiroARecord(resposta.Buffer);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Consulta DNS mínima: um nome, tipo A, classe IN, recursão desejada.</summary>
    private static byte[] MontarConsultaDns(string nome)
    {
        var id = (ushort)Random.Shared.Next(1, 65535);
        var ms = new MemoryStream();
        ms.Write(new byte[]
        {
            (byte)(id >> 8), (byte)id,
            0x01, 0x00,          // flags: RD
            0x00, 0x01,          // QDCOUNT
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00
        });

        foreach (var rotulo in nome.TrimEnd('.').Split('.'))
        {
            var bytes = Encoding.ASCII.GetBytes(rotulo);
            if (bytes.Length is 0 or > 63) continue;
            ms.WriteByte((byte)bytes.Length);
            ms.Write(bytes);
        }
        ms.WriteByte(0);
        ms.Write(new byte[] { 0x00, 0x01, 0x00, 0x01 });   // QTYPE=A, QCLASS=IN
        return ms.ToArray();
    }

    /// <summary>Primeiro registro A da resposta (ignora CNAME: o alvo final vem nos registros seguintes).</summary>
    private static IPAddress? PrimeiroARecord(byte[] resposta)
    {
        if (resposta.Length < 12) return null;

        var perguntas = (resposta[4] << 8) | resposta[5];
        var respostas = (resposta[6] << 8) | resposta[7];
        var pos = 12;

        for (var i = 0; i < perguntas; i++)
        {
            while (pos < resposta.Length && resposta[pos] != 0)
            {
                if ((resposta[pos] & 0xC0) == 0xC0) { pos += 2; break; }
                pos += 1 + resposta[pos];
            }
            if (pos < resposta.Length && resposta[pos] == 0) pos++;
            pos += 4;   // QTYPE + QCLASS
        }

        for (var i = 0; i < respostas; i++)
        {
            if (pos >= resposta.Length) return null;
            if ((resposta[pos] & 0xC0) == 0xC0) pos += 2;
            else
            {
                while (pos < resposta.Length && resposta[pos] != 0) pos += 1 + resposta[pos];
                pos++;
            }

            if (pos + 10 > resposta.Length) return null;
            var tipo = (resposta[pos] << 8) | resposta[pos + 1];
            var tamanho = (resposta[pos + 8] << 8) | resposta[pos + 9];
            pos += 10;
            if (pos + tamanho > resposta.Length) return null;

            if (tipo == 1 && tamanho == 4)
                return new IPAddress(new[] { resposta[pos], resposta[pos + 1], resposta[pos + 2], resposta[pos + 3] });

            pos += tamanho;
        }

        return null;
    }

    /// <summary>Manda o OPTIONS e lê a primeira resposta. Devolve (status line, código, Server).</summary>
    private static async Task<(string Line, int? Code, string Server)> OptionsUdpAsync(
        IPAddress ip, int porta, int timeoutMs, Stopwatch sw, CancellationToken ct)
    {
        using var udp = new UdpClient(ip.AddressFamily);
        try
        {
            udp.Connect(ip, porta);
            var local = udp.Client.LocalEndPoint as IPEndPoint;
            var origem = local?.Address.ToString() ?? "0.0.0.0";
            var portaOrigem = local?.Port ?? 0;

            var mensagem = MontarOptions(ip.ToString(), origem, portaOrigem, "UDP");
            await udp.SendAsync(mensagem, ct).ConfigureAwait(false);

            using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limite.CancelAfter(timeoutMs);
            var recebido = await udp.ReceiveAsync(limite.Token).ConfigureAwait(false);
            sw.Stop();

            return ParseSip(Encoding.UTF8.GetString(recebido.Buffer));
        }
        catch (OperationCanceledException)
        {
            return ("", null, "");
        }
        catch (SocketException)
        {
            return ("", null, "");
        }
        catch (ObjectDisposedException)
        {
            return ("", null, "");
        }
    }

    /// <summary>Primeira linha de status SIP, o código e o cabeçalho Server de uma resposta (UDP ou TCP).</summary>
    private static (string Line, int? Code, string Server) ParseSip(string texto)
    {
        var linhas = texto.Split('\n').Select(l => l.TrimEnd('\r').Trim())
                          .Where(l => l.Length > 0).ToList();
        var status = linhas.FirstOrDefault(l => l.StartsWith("SIP/2.0", StringComparison.Ordinal)) ?? "";

        int? codigo = null;
        if (status.Length > 8 && int.TryParse(status.AsSpan(8, 3), out var c)) codigo = c;

        var servidor = linhas.FirstOrDefault(l => l.StartsWith("Server:", StringComparison.OrdinalIgnoreCase));
        servidor = servidor is null ? "" : servidor[7..].Trim();

        return (status, codigo, servidor);
    }

    /// <summary>OPTIONS mínimo, igual ao do <c>sip-probe.py</c> (branch, rport, Max-Forwards 70).</summary>
    private static byte[] MontarOptions(string ip, string origem, int portaOrigem, string transporte)
    {
        var branch = "z9hG4bK-" + Random.Shared.Next(0x10000).ToString("x4");
        var tag = Random.Shared.NextInt64().ToString("x8");
        var callId = "noc-probe-" + Random.Shared.NextInt64().ToString("x8") + "@" + origem;

        var sb = new StringBuilder();
        sb.Append("OPTIONS sip:").Append(ip).Append(" SIP/2.0\r\n");
        sb.Append("Via: SIP/2.0/").Append(transporte).Append(' ').Append(origem).Append(':').Append(portaOrigem)
          .Append(";branch=").Append(branch).Append(";rport\r\n");
        sb.Append("Max-Forwards: 70\r\n");
        sb.Append("From: <sip:probe@").Append(origem).Append(">;tag=").Append(tag).Append("\r\n");
        sb.Append("To: <sip:").Append(ip).Append(">\r\n");
        sb.Append("Call-ID: ").Append(callId).Append("\r\n");
        sb.Append("CSeq: 1 OPTIONS\r\n");
        sb.Append("Contact: <sip:probe@").Append(origem).Append(':').Append(portaOrigem).Append('>');
        if (transporte == "TCP") sb.Append(";transport=tcp");
        sb.Append("\r\n");
        sb.Append("User-Agent: noc-sip-probe\r\n");
        sb.Append("Content-Length: 0\r\n\r\n");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    /// <summary>O mesmo OPTIONS por TCP — cobre SBC que não atende UDP e não confunde interceptação com vida.</summary>
    private static async Task<(string Linha, int? Code, string Server)> OptionsTcpAsync(
        IPAddress ip, int porta, int timeoutMs, Stopwatch sw, CancellationToken ct)
    {
        using var cliente = new TcpClient(ip.AddressFamily);
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limite.CancelAfter(timeoutMs);
        try
        {
            await cliente.ConnectAsync(ip, porta, limite.Token).ConfigureAwait(false);
            using var fluxo = cliente.GetStream();

            var local = cliente.Client.LocalEndPoint as IPEndPoint;
            var origem = local?.Address.ToString() ?? "0.0.0.0";
            var portaOrigem = local?.Port ?? 0;

            await fluxo.WriteAsync(MontarOptions(ip.ToString(), origem, portaOrigem, "TCP"), limite.Token)
                       .ConfigureAwait(false);
            await fluxo.FlushAsync(limite.Token).ConfigureAwait(false);

            var buffer = new byte[2048];
            var lidos = await fluxo.ReadAsync(buffer, limite.Token).ConfigureAwait(false);
            if (lidos <= 0) return ("", null, "");

            return ParseSip(Encoding.UTF8.GetString(buffer, 0, lidos));
        }
        catch (Exception)
        {
            return ("", null, "");
        }
    }

    /// <summary>
    /// ICMP pela API do Windows (<c>System.Net.NetworkInformation.Ping</c>), sem abrir processo.
    /// Devolve o <see cref="IPStatus"/> real: o motivo entra na linha do proxy quando nada responde,
    /// em vez de um "sem caminho" mudo (medido: <c>ping.exe</c> respondendo e a API devolvendo outro
    /// status muda o texto que o analista lê, então o status precisa aparecer).
    /// </summary>
    private static async Task<IPStatus> PingAsync(IPAddress ip, int timeoutMs)
    {
        try
        {
            using var ping = new Ping();
            var resposta = await ping.SendPingAsync(ip, timeoutMs).ConfigureAwait(false);
            return resposta.Status;
        }
        catch (Exception)
        {
            return IPStatus.Unknown;
        }
    }
}
