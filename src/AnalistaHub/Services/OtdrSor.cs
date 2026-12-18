using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace AnalistaHub.Services;

/// <summary>
/// OTDR-001 — leitor de curvas OTDR no formato Bellcore/Telcordia SR-4731 (.sor, versões 1 e 2).
///
/// Engine sem interface: a janela (<c>Views/OtdrWindow</c>) e a linha de comando
/// (<c>--otdr-scan</c>) leem pela mesma porta, então a tela e o diagnóstico nunca divergem.
/// Só lê — nenhum arquivo do analista é alterado.
///
/// Estrutura do arquivo: bloco <c>Map</c> no início (lista nome/tamanho de cada bloco) e, na
/// sequência, os blocos <c>GenParams</c> (identificação), <c>SupParams</c> (equipamento),
/// <c>FxdParams</c> (parâmetros da medição), <c>KeyEvents</c> (eventos), <c>DataPts</c> (pontos da
/// curva) e <c>Cksum</c>. Na v2 cada bloco repete o próprio nome no início; na v1 não.
/// </summary>
public static class OtdrSor
{
    /// <summary>Velocidade da luz no vácuo, em km/µs.</summary>
    private const double C_KM_US = 0.299792458;

    private static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");

    // ------------------------------------------------------------------ modelo

    /// <summary>Uma coluna da tabela: um parâmetro da curva que o analista pode mostrar ou ocultar.</summary>
    public sealed record Column(string Key, string Label, string Group, bool DefaultVisible, double Width,
        bool Fixed = false, string Hint = "");

    /// <summary>Evento da tabela de eventos (KeyEvents).</summary>
    public sealed class Event
    {
        public int Number { get; init; }
        public double DistanceKm { get; init; }
        public double? LossDb { get; init; }
        public double? ReflectanceDb { get; init; }
        public double? SlopeDbKm { get; init; }
        public string Code { get; init; } = "";
        public string Kind { get; init; } = "";
        public string Comment { get; init; } = "";
        public bool IsEnd { get; init; }
        public bool IsReflective { get; init; }
    }

    /// <summary>Uma curva lida. Um arquivo .sor tem uma; contêineres (.msor) podem ter várias.</summary>
    public sealed class Trace
    {
        public string Path { get; init; } = "";
        public string FileName => System.IO.Path.GetFileName(Path);
        public string Folder => System.IO.Path.GetDirectoryName(Path) ?? "";

        /// <summary>Posição da curva dentro do arquivo (1 para .sor comum).</summary>
        public int IndexInFile { get; set; } = 1;
        public int CurvesInFile { get; set; } = 1;

        public int Version { get; set; }
        public int Revision { get; set; }

        /// <summary>DTS do FxdParams: segundos desde 01/01/1970 (pela norma, UTC).</summary>
        public uint? DtsRaw { get; set; }

        public double? IndexOfRefraction { get; set; }
        public double? ResolutionM { get; set; }

        /// <summary>Pontos da curva em dB (0 = topo da escala; valores negativos descem).</summary>
        public float[] Points { get; set; } = Array.Empty<float>();
        public List<Event> Events { get; } = new();

        /// <summary>Blocos achados no Map, na ordem: nome, revisão, tamanho.</summary>
        public List<(string Name, int Revision, long Size)> Blocks { get; } = new();

        /// <summary>Valor exibido por coluna (chave do catálogo). Data fica fora: depende do fuso.</summary>
        public Dictionary<string, string> Values { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Valor numérico por coluna, para ordenar (data = DTS, comprimento = km...).</summary>
        public Dictionary<string, double> Numbers { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>O que não pôde ser lido (bloco truncado, ausente...). A curva segue utilizável.</summary>
        public List<string> Warnings { get; } = new();

        public double? FiberLengthKm => Numbers.TryGetValue("comprimento", out var v) ? v : null;
    }

    // ------------------------------------------------------------------ catálogo de colunas

    /// <summary>
    /// Ordem das colunas na tabela. <c>DefaultVisible</c> é o conjunto inicial (e o do botão
    /// "Restaurar padrão"); o analista escolhe o resto em "Colunas". "Arquivo" é fixa: sem ela a
    /// linha não tem nome.
    /// </summary>
    public static IReadOnlyList<Column> Columns { get; } = new List<Column>
    {
        new("arquivo",       "Arquivo",               "Arquivo",      true,  210, Fixed: true),
        new("pasta",         "Pasta",                 "Arquivo",      false, 220),
        new("curva",         "Curva nº",              "Arquivo",      false, 70,  Hint: "posição da curva no arquivo (contêiner com várias curvas)"),
        new("versao",        "Formato",               "Arquivo",      false, 100),
        new("checksum",      "Checksum",              "Arquivo",      false, 90),

        new("data",          "Data/hora",             "Medição",      true,  138),
        new("lambda",        "λ (nm)",                "Medição",      true,  70),
        new("pulso",         "Pulso (ns)",            "Medição",      true,  80),
        new("faixa",         "Faixa (km)",            "Medição",      false, 80),
        new("resolucao",     "Resolução (m)",         "Medição",      false, 95),
        new("ior",           "IOR",                   "Medição",      false, 75,  Hint: "índice de refração de grupo"),
        new("retro",         "Retroespalh. (dB)",     "Medição",      false, 110),
        new("medias",        "Médias",                "Medição",      false, 75),
        new("tempo_media",   "Tempo médio (s)",       "Medição",      false, 100),
        new("pontos",        "Pontos",                "Medição",      false, 75),
        new("unidade",       "Unidade",               "Medição",      false, 70),

        new("comprimento",   "Comprimento (km)",      "Resultado",    true,  110),
        new("perda_total",   "Perda total (dB)",      "Resultado",    true,  105),
        new("atenuacao",     "Atenuação (dB/km)",     "Resultado",    false, 115, Hint: "perda total ÷ comprimento"),
        new("orl",           "ORL (dB)",              "Resultado",    false, 75),
        new("eventos",       "Eventos",               "Resultado",    true,  65),
        new("maior_perda",   "Maior perda (dB)",      "Resultado",    false, 110, Hint: "maior perda de um evento, fora o fim de fibra"),
        new("pior_reflex",   "Pior reflexão (dB)",    "Resultado",    false, 115),

        new("cabo",          "Cabo",                  "Identificação", true,  110),
        new("fibra",         "Fibra",                 "Identificação", true,  80),
        new("tipo_fibra",    "Tipo de fibra",         "Identificação", false, 90),
        new("origem",        "Origem (A)",            "Identificação", false, 120),
        new("destino",       "Destino (B)",           "Identificação", false, 120),
        new("codigo_cabo",   "Código do cabo",        "Identificação", false, 110),
        new("condicao",      "Condição",              "Identificação", false, 110),
        new("operador",      "Operador",              "Identificação", false, 100),
        new("comentario",    "Comentário",            "Identificação", false, 160),

        new("fabricante",    "Fabricante",            "Equipamento",  false, 110),
        new("otdr",          "OTDR",                  "Equipamento",  false, 110),
        new("otdr_sn",       "S/N do OTDR",           "Equipamento",  false, 110),
        new("modulo",        "Módulo",                "Equipamento",  false, 110),
        new("modulo_sn",     "S/N do módulo",         "Equipamento",  false, 110),
        new("software",      "Software",              "Equipamento",  false, 100),

        new("lim_perda",     "Limiar perda (dB)",     "Limiares",     false, 110),
        new("lim_reflex",    "Limiar reflexão (dB)",  "Limiares",     false, 125),
        new("lim_fim",       "Limiar fim (dB)",       "Limiares",     false, 100),
    };

    public static Column? FindColumn(string key) =>
        Columns.FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>Chaves visíveis por padrão, na ordem do catálogo.</summary>
    public static List<string> DefaultColumnKeys() =>
        Columns.Where(c => c.DefaultVisible || c.Fixed).Select(c => c.Key).ToList();

    /// <summary>
    /// Valor exibido de uma coluna. <paramref name="utc"/> = o DTS é UTC e vira hora desta máquina
    /// (o que a norma diz); falso = mostra o número gravado sem conversão (OTDR que grava hora local).
    /// </summary>
    public static string Value(Trace t, string key, bool utc = true)
    {
        if (string.Equals(key, "data", StringComparison.OrdinalIgnoreCase))
            return t.DtsRaw is uint d ? FormatDate(d, utc) : "";
        return t.Values.TryGetValue(key, out var v) ? v : "";
    }

    /// <summary>Número para ordenar a coluna (null = ordena como texto).</summary>
    public static double? SortNumber(Trace t, string key)
    {
        if (string.Equals(key, "data", StringComparison.OrdinalIgnoreCase)) return t.DtsRaw;
        return t.Numbers.TryGetValue(key, out var v) ? v : null;
    }

    public static string FormatDate(uint dts, bool utc)
    {
        var dt = DateTimeOffset.FromUnixTimeSeconds(dts);
        var when = utc ? dt.ToLocalTime().DateTime : dt.UtcDateTime;
        return when.ToString("dd/MM/yyyy HH:mm:ss", Br);
    }

    // ------------------------------------------------------------------ entrada

    /// <summary>Extensões que a janela abre. Os outros formatos do STV (.trc, .csor, .tst) são proprietários.</summary>
    public static readonly string[] Extensions = { ".sor", ".msor" };

    /// <summary>Arquivo → ele mesmo; pasta → os .sor/.msor de dentro (sem subpastas, ordem de nome).</summary>
    public static List<string> ExpandPaths(IEnumerable<string> items, bool recursive = false)
    {
        var list = new List<string>();
        foreach (var raw in items)
        {
            var item = (raw ?? "").Trim().Trim('"');
            if (item.Length == 0) continue;
            if (Directory.Exists(item))
            {
                var opt = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
                list.AddRange(Directory.EnumerateFiles(item, "*.*", opt)
                    .Where(IsSupported)
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
            }
            else if (File.Exists(item)) list.Add(System.IO.Path.GetFullPath(item));
        }
        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static bool IsSupported(string path) =>
        Extensions.Contains(System.IO.Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    // ------------------------------------------------------------------ leitura

    /// <summary>
    /// Lê todas as curvas de um arquivo. Lança <see cref="InvalidDataException"/> quando nada no
    /// arquivo parece Bellcore — a mensagem é a que o analista lê.
    /// </summary>
    public static List<Trace> ReadFile(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var traces = new List<Trace>();

        // 1) caminho normal: Map no início
        var first = TryReadTrace(bytes, 0, path);
        if (first is not null) traces.Add(first);

        // 2) contêiner: outras curvas v2 no mesmo arquivo (cada uma começa com "Map\0")
        var latin = Encoding.Latin1.GetString(bytes);
        var i = latin.IndexOf("Map\0", 1, StringComparison.Ordinal);
        while (i >= 0)
        {
            var t = TryReadTrace(bytes, i, path);
            if (t is not null) traces.Add(t);
            i = latin.IndexOf("Map\0", i + 1, StringComparison.Ordinal);
        }

        // 3) reserva: Map ilegível, mas o bloco FxdParams está lá (só data e λ)
        if (traces.Count == 0)
        {
            var j = latin.IndexOf("FxdParams\0", StringComparison.Ordinal);
            while (j >= 0)
            {
                var r = new Reader(bytes, j + 10, bytes.Length);
                try
                {
                    var dts = r.U32();
                    if (Plausible(dts))
                    {
                        var t = new Trace { Path = path, Version = 2 };
                        t.DtsRaw = dts;
                        r.Fixed(2);
                        var wl = r.U16() / 10.0;
                        Put(t, "lambda", wl, "0.#");
                        t.Values["versao"] = "Bellcore (parcial)";
                        t.Warnings.Add("Mapa de blocos ilegível: só data e comprimento de onda foram lidos.");
                        traces.Add(t);
                    }
                }
                catch (EndOfStreamException) { }
                j = latin.IndexOf("FxdParams\0", j + 1, StringComparison.Ordinal);
            }
        }

        if (traces.Count == 0)
            throw new InvalidDataException("não parece uma curva OTDR Bellcore (.sor)");

        for (var k = 0; k < traces.Count; k++)
        {
            traces[k].IndexInFile = k + 1;
            traces[k].CurvesInFile = traces.Count;
            traces[k].Values["curva"] = traces.Count > 1 ? $"{k + 1} de {traces.Count}" : "1";
            traces[k].Numbers["curva"] = k + 1;
            traces[k].Values["pasta"] = traces[k].Folder;
            traces[k].Values["arquivo"] = traces[k].FileName;
        }
        return traces;
    }

    private static bool Plausible(uint dts) => dts >= 788918400u && dts < 4102444800u;   // 1995..2100

    private sealed record Block(string Name, int Revision, long Offset, long Size);

    private static Trace? TryReadTrace(byte[] b, int start, string path)
    {
        // ---- Map
        var r = new Reader(b, start, b.Length);
        int version;
        List<Block> blocks;
        int mapRev;
        try
        {
            version = r.Matches("Map\0") ? 2 : 1;
            if (version == 2) r.Skip(4);
            mapRev = r.U16();
            var mapLen = r.U32();
            var n = r.U16();
            if (mapRev < 100 || mapRev > 299 || n < 2 || n > 64 || mapLen < 12 || mapLen > b.Length) return null;
            if ((version == 2) != (mapRev >= 200)) return null;

            blocks = new List<Block>();
            long offset = start + mapLen;
            for (var i = 1; i < n; i++)
            {
                var name = r.CStr(40);
                var rev = r.U16();
                var size = r.U32();
                if (name.Length == 0 || name.Any(ch => ch < 0x20 || ch > 0x7E)) return null;
                blocks.Add(new Block(name, rev, offset, size));
                offset += size;
            }
        }
        catch (EndOfStreamException) { return null; }

        var fx = blocks.FirstOrDefault(x => x.Name == "FxdParams");
        if (fx is null) return null;

        var t = new Trace { Path = path, Version = version, Revision = mapRev };
        foreach (var blk in blocks) t.Blocks.Add((blk.Name, blk.Revision, blk.Size));
        t.Values["versao"] = $"Bellcore {mapRev / 100.0:0.00}".Replace('.', ',');
        Put(t, "versao_num", mapRev);

        // FxdParams primeiro: o IOR dele converte as distâncias dos eventos
        if (!ReadBlock(t, b, fx, version, ReadFxd)) return null;
        if (t.DtsRaw is not uint dtsOk || !Plausible(dtsOk)) return null;

        ReadBlock(t, b, blocks.FirstOrDefault(x => x.Name == "GenParams"), version, ReadGen);
        ReadBlock(t, b, blocks.FirstOrDefault(x => x.Name == "SupParams"), version, ReadSup);
        ReadBlock(t, b, blocks.FirstOrDefault(x => x.Name == "KeyEvents"), version, ReadEvents);
        ReadBlock(t, b, blocks.FirstOrDefault(x => x.Name == "DataPts"), version, ReadData);

        var ck = blocks.FirstOrDefault(x => x.Name == "Cksum");
        if (ck is not null) CheckSum(t, b, start, ck, version);

        return t;
    }

    /// <summary>Posiciona no bloco (pulando o nome na v2) e chama o leitor. Falha vira aviso, não exceção.</summary>
    private static bool ReadBlock(Trace t, byte[] b, Block? blk, int version, Action<Trace, Reader, int> read)
    {
        if (blk is null) return false;
        var end = (int)Math.Min(b.Length, blk.Offset + blk.Size);
        if (blk.Offset >= b.Length) { t.Warnings.Add($"Bloco {blk.Name} fora do arquivo (arquivo truncado?)."); return false; }
        var r = new Reader(b, (int)blk.Offset, end);
        try
        {
            if (version == 2)
            {
                if (!r.Matches(blk.Name + "\0")) { t.Warnings.Add($"Bloco {blk.Name} não começa com o nome esperado."); return false; }
                r.Skip(blk.Name.Length + 1);
            }
            read(t, r, version);
            return true;
        }
        catch (EndOfStreamException)
        {
            t.Warnings.Add($"Bloco {blk.Name} terminou antes do esperado: o que veio depois do corte ficou vazio.");
            return true;
        }
    }

    private static void ReadGen(Trace t, Reader r, int v)
    {
        r.Fixed(2);                                  // idioma
        Put(t, "cabo", r.CStr());
        Put(t, "fibra", r.CStr());
        if (v == 2)
        {
            var ft = r.U16();
            if (ft > 0) Put(t, "tipo_fibra", ft is >= 651 and <= 657 ? $"G.{ft}" : ft.ToString());
        }
        var nominal = r.U16();
        if (nominal > 0) Put(t, "lambda_nominal", nominal, "0");
        Put(t, "origem", r.CStr());
        Put(t, "destino", r.CStr());
        Put(t, "codigo_cabo", r.CStr());
        var cond = r.Fixed(2);
        Put(t, "condicao", cond switch
        {
            "BC" => "como construída",
            "RC" => "reparada",
            "CC" => "como atual",
            "OT" => "outra",
            _ => cond.Trim()
        });
        r.I32();                                     // user offset
        if (v == 2) r.I32();                         // user offset distance
        Put(t, "operador", r.CStr());
        Put(t, "comentario", r.CStr());
    }

    private static void ReadSup(Trace t, Reader r, int v)
    {
        Put(t, "fabricante", r.CStr());
        Put(t, "otdr", r.CStr());
        Put(t, "otdr_sn", r.CStr());
        Put(t, "modulo", r.CStr());
        Put(t, "modulo_sn", r.CStr());
        Put(t, "software", r.CStr());
        Put(t, "outro", r.CStr());
    }

    private static void ReadFxd(Trace t, Reader r, int v)
    {
        t.DtsRaw = r.U32();
        Put(t, "unidade", r.Fixed(2).Trim());
        var wl = r.U16() / 10.0;
        if (wl > 0) Put(t, "lambda", wl, "0.#");
        r.I32();                                     // acquisition offset
        if (v == 2) r.I32();                         // acquisition offset distance
        var np = r.U16();
        if (np > 16) throw new EndOfStreamException();
        var pulses = new int[np];
        var spacing = new long[np];
        var points = new long[np];
        for (var i = 0; i < np; i++) pulses[i] = r.U16();
        for (var i = 0; i < np; i++) spacing[i] = r.I32();
        for (var i = 0; i < np; i++) points[i] = r.I32();
        if (np > 0)
        {
            Put(t, "pulso", pulses[0], "0");
            if (np > 1) t.Values["pulso"] = string.Join(" / ", pulses);
            Put(t, "pontos", points[0], "0");
        }

        var ior = r.I32() * 1e-5;
        if (ior > 1.0 && ior < 2.0) { t.IndexOfRefraction = ior; Put(t, "ior", ior, "0.00000"); }
        Put(t, "retro", r.U16() * -0.1, "0.0");
        Put(t, "medias", r.I32(), "0");
        if (v == 2) Put(t, "tempo_media", r.U16() * 0.1, "0.#");
        var range = r.I32() * 2e-5;
        if (range > 0) Put(t, "faixa", range, "0.###");
        if (v == 2) r.I32();                         // acquisition range distance
        r.I32();                                     // front panel offset
        r.U16();                                     // noise floor level
        r.I16();                                     // noise floor scale factor
        r.U16();                                     // power offset first point
        Put(t, "lim_perda", r.U16() * 0.001, "0.000");
        Put(t, "lim_reflex", r.U16() * -0.001, "0.000");
        Put(t, "lim_fim", r.U16() * 0.001, "0.000");

        // resolução: intervalo entre amostras (100 ps / 10.000 pontos = 1e-8 µs) na velocidade do grupo
        if (np > 0 && spacing[0] > 0 && t.IndexOfRefraction is double n)
        {
            var dxKm = spacing[0] * 1e-8 * C_KM_US / n;
            t.ResolutionM = dxKm * 1000;
            Put(t, "resolucao", dxKm * 1000, "0.###");
        }
    }

    private static void ReadEvents(Trace t, Reader r, int v)
    {
        var n = r.U16();
        var ior = t.IndexOfRefraction ?? 1.468;
        var factor = 1e-4 * C_KM_US / ior;          // tempo em 0,1 ns → km
        double? biggestLoss = null, worstRefl = null;
        double? endKm = null;

        for (var i = 0; i < n; i++)
        {
            var num = r.U16();
            var tof = r.U32();
            var slope = r.I16() * 0.001;
            var loss = r.I16() * 0.001;
            var refl = r.I32() * 0.001;
            var code = r.Fixed(8);
            if (v == 2) r.Skip(20);                  // 5 marcadores de posição do evento
            var comment = r.CStr(256);

            var reflective = code.Length > 0 && (code[0] == '1' || code[0] == '2');
            var isEnd = code.Length > 1 && (code[1] == 'E' || code[1] == 'D');
            var kind = isEnd ? "Fim de fibra"
                : code.Length > 0 && code[0] == '2' ? "Reflexivo (saturado)"
                : reflective ? "Reflexivo"
                : "Não reflexivo";
            if (code.Length > 1 && code[1] == 'A') kind += " · manual";

            var dist = tof * factor;
            t.Events.Add(new Event
            {
                Number = num,
                DistanceKm = dist,
                LossDb = loss,
                ReflectanceDb = refl != 0 ? refl : null,
                SlopeDbKm = slope != 0 ? slope : null,
                Code = code.Trim(),
                Kind = kind,
                Comment = comment,
                IsEnd = isEnd,
                IsReflective = reflective
            });

            if (isEnd) endKm = dist;
            else if (biggestLoss is null || loss > biggestLoss) biggestLoss = loss;
            if (refl != 0 && (worstRefl is null || refl > worstRefl)) worstRefl = refl;
        }

        Put(t, "eventos", n, "0");
        if (biggestLoss is double bl) Put(t, "maior_perda", bl, "0.000");
        if (worstRefl is double wr) Put(t, "pior_reflex", wr, "0.000");

        // sem evento "fim de fibra", o último evento é o fim medido
        endKm ??= t.Events.Count > 0 ? t.Events.Max(e => e.DistanceKm) : null;
        if (endKm is double km && km > 0) Put(t, "comprimento", km, "0.000");

        var total = r.I32() * 0.001;
        r.I32();                                     // início da perda
        r.U32();                                     // fim da perda
        var orl = r.U16() * 0.001;
        Put(t, "perda_total", total, "0.000");
        if (orl > 0) Put(t, "orl", orl, "0.000");
        if (endKm is double l && l > 0 && total > 0) Put(t, "atenuacao", total / l, "0.000");
    }

    private static void ReadData(Trace t, Reader r, int v)
    {
        var n = r.I32();
        var nTraces = r.U16();
        if (n <= 0 || n > 2_000_000 || nTraces < 1) return;
        var count = r.I32();
        var scale = r.U16() / 1000.0;
        if (scale <= 0) scale = 1;
        for (var k = 1; k < nTraces; k++) { r.I32(); r.U16(); }   // fatores das outras escalas
        if (count <= 0 || count > n) count = n;

        var pts = new float[count];
        for (var i = 0; i < count; i++) pts[i] = (float)(-r.U16() * scale * 0.001);
        t.Points = pts;
        if (!t.Numbers.ContainsKey("pontos")) Put(t, "pontos", count, "0");
    }

    /// <summary>CRC-16/CCITT (0xFFFF, polinômio 0x1021) sobre tudo antes do valor do checksum.</summary>
    private static void CheckSum(Trace t, byte[] b, int start, Block ck, int version)
    {
        try
        {
            var valuePos = (int)ck.Offset + (version == 2 ? 6 : 0);
            if (valuePos + 2 > b.Length) return;
            var stored = BitConverter.ToUInt16(b, valuePos);
            ushort crc = 0xFFFF;
            for (var i = start; i < valuePos; i++)
            {
                crc ^= (ushort)(b[i] << 8);
                for (var k = 0; k < 8; k++)
                    crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x1021) : (ushort)(crc << 1);
            }
            // 0x0000 é o que alguns OTDRs gravam quando não calculam o checksum (visto em curva real
            // FOCO7000): chamar isso de "não confere" acusava o equipamento sem motivo.
            t.Values["checksum"] = stored == 0 ? "não gravado pelo OTDR" : (crc == stored ? "confere" : "não confere");
        }
        catch { }
    }

    // ------------------------------------------------------------------ apoio

    private static void Put(Trace t, string key, string? value)
    {
        value = (value ?? "").Trim();
        if (value.Length > 0) t.Values[key] = value;
    }

    private static void Put(Trace t, string key, double value, string format = "0.###")
    {
        t.Values[key] = value.ToString(format, Br);
        t.Numbers[key] = value;
    }

    /// <summary>Todos os parâmetros da curva, agrupados, para o painel "Parâmetros" e para copiar.</summary>
    public static List<(string Group, string Label, string Value)> AllParameters(Trace t, bool utc)
    {
        var list = new List<(string, string, string)>();
        foreach (var c in Columns)
        {
            var v = Value(t, c.Key, utc);
            if (v.Length > 0) list.Add((c.Group, c.Label, v));
        }
        if (t.Values.TryGetValue("lambda_nominal", out var nom)) list.Add(("Identificação", "λ nominal (nm)", nom));
        if (t.Values.TryGetValue("outro", out var outro)) list.Add(("Equipamento", "Outros", outro));
        list.Add(("Arquivo", "Blocos", string.Join(", ", t.Blocks.Select(x => x.Name))));
        return list;
    }

    /// <summary>Leitor com limite: passar do fim do bloco lança EndOfStreamException.</summary>
    private sealed class Reader
    {
        private readonly byte[] _b;
        private readonly int _end;
        public int Pos { get; private set; }

        public Reader(byte[] b, int pos, int end) { _b = b; Pos = pos; _end = Math.Min(end, b.Length); }

        private void Need(int n) { if (Pos + n > _end) throw new EndOfStreamException(); }

        public bool Matches(string s)
        {
            if (Pos + s.Length > _end) return false;
            for (var i = 0; i < s.Length; i++) if (_b[Pos + i] != (byte)s[i]) return false;
            return true;
        }

        public void Skip(int n) { Need(n); Pos += n; }
        public ushort U16() { Need(2); var v = BitConverter.ToUInt16(_b, Pos); Pos += 2; return v; }
        public short I16() { Need(2); var v = BitConverter.ToInt16(_b, Pos); Pos += 2; return v; }
        public uint U32() { Need(4); var v = BitConverter.ToUInt32(_b, Pos); Pos += 4; return v; }
        public int I32() { Need(4); var v = BitConverter.ToInt32(_b, Pos); Pos += 4; return v; }

        public string Fixed(int n)
        {
            Need(n);
            var s = Encoding.Latin1.GetString(_b, Pos, n).TrimEnd('\0');
            Pos += n;
            return s;
        }

        /// <summary>Texto terminado em zero. Bytes acima de 127: Windows-1252 é o que os OTDRs usam.</summary>
        public string CStr(int max = 512)
        {
            var i = Pos;
            while (i < _end && _b[i] != 0 && i - Pos < max) i++;
            if (i >= _end || _b[i] != 0) throw new EndOfStreamException();
            var s = Encoding.Latin1.GetString(_b, Pos, i - Pos);
            Pos = i + 1;
            return s;
        }
    }
}
