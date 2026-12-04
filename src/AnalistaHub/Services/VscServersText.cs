namespace AnalistaHub.Services;

/// <summary>
/// Texto do editor de servidores do VSC (VSC-001): lê uma lista escrita à mão, uma linha por
/// servidor, e devolve os itens normalizados para a chave <c>vsc-log.vscs</c> do
/// <c>config.local.json</c>.
///
/// Duas formas por linha:
///   <c>endereço[:porta]</c>                              — o rótulo vira o próprio endereço;
///   <c>RÓTULO|endereço[:porta]|teto_em_min|DDDs</c>       — teto e DDDs são opcionais.
///
/// Por que aceitar a linha sem rótulo: a leitura da frota (<see cref="VscLog.Fleet"/>) SEMPRE aceitou
/// endereço sem rótulo, mas o editor exigia <c>RÓTULO|endereço</c>. Quem colava dois endereços, um por
/// linha — o gesto natural de "vários servidores" — recebia erro e nada era gravado; daí o relato
/// "aceita apenas 1 servidor, quebra de linha não é respeitada".
///
/// Todas as linhas são validadas antes de decidir: o erro diz tudo o que está errado de uma vez, não
/// só a primeira linha. A linha errada não invalida a lista inteira — nada é gravado até estar tudo
/// certo, para não deixar metade da frota no arquivo.
/// </summary>
public static class VscServersText
{
    /// <summary>Uma linha por servidor; a quebra é por LF (o CR do fim sai no Trim).</summary>
    public static (List<string> Items, List<string> Problemas) Parse(string? texto)
    {
        var itens = new List<string>();
        var problemas = new List<string>();
        var linhas = (texto ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

        for (var i = 0; i < linhas.Length; i++)
        {
            var linha = linhas[i].Trim();
            if (linha.Length == 0) continue;

            var partes = linha.Split('|', StringSplitOptions.TrimEntries);
            if (partes.Length > 4)
            {
                problemas.Add($"Linha {i + 1}: use endereço[:porta] ou RÓTULO|endereço[:porta]|teto_em_min|DDDs " +
                              "(no máximo 4 campos).");
                continue;
            }

            string rotulo;
            string endereco;
            if (partes.Length == 1)
            {
                endereco = partes[0];
                rotulo = endereco;
                if (!PareceEndereco(endereco))
                {
                    problemas.Add($"Linha {i + 1}: «{linha}» não parece endereço. Use endereço[:porta] ou " +
                                  "RÓTULO|endereço[:porta]|teto_em_min|DDDs.");
                    continue;
                }
            }
            else
            {
                rotulo = partes[0];
                endereco = partes[1];
                if (rotulo.Length == 0 || endereco.Length == 0)
                {
                    problemas.Add($"Linha {i + 1}: rótulo e endereço não podem ficar vazios.");
                    continue;
                }
                if (!PareceEndereco(endereco))
                {
                    problemas.Add($"Linha {i + 1}: «{endereco}» não parece endereço (host ou IP, porta opcional).");
                    continue;
                }
            }

            var problemaPorta = ValidarPorta(endereco);
            if (problemaPorta is not null)
            {
                problemas.Add($"Linha {i + 1}: {problemaPorta}");
                continue;
            }

            var teto = 0;
            if (partes.Length >= 3 && partes[2].Length > 0)
            {
                if (!int.TryParse(partes[2], out teto) || teto <= 0 || teto > 24 * 60)
                {
                    problemas.Add($"Linha {i + 1}: teto «{partes[2]}» inválido (1 a 1440 minutos).");
                    continue;
                }
            }

            var ddds = "";
            if (partes.Length == 4 && partes[3].Length > 0)
            {
                var lista = partes[3].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (lista.Length == 0)
                {
                    problemas.Add($"Linha {i + 1}: informe os DDDs separados por vírgula (ex.: 11,21).");
                    continue;
                }

                var invalido = lista.FirstOrDefault(d => !int.TryParse(d, out var n) || n < 11 || n > 99);
                if (invalido is not null)
                {
                    problemas.Add($"Linha {i + 1}: DDD «{invalido}» inválido (11 a 99).");
                    continue;
                }
                ddds = string.Join(",", lista);
            }

            var item = $"{rotulo}|{endereco}" +
                       (teto > 0 ? "|" + teto : "") +
                       (ddds.Length > 0 ? "|" + ddds : "");

            if (!itens.Contains(item, StringComparer.OrdinalIgnoreCase)) itens.Add(item);
        }

        return (itens, problemas);
    }

    /// <summary>Gravação: a chave do config.local.json é uma só, com os itens separados por ';'.</summary>
    public static string Format(IEnumerable<string> itens) => string.Join(";", itens);

    /// <summary>Host/IP com porta opcional, sem espaço no meio (o rótulo, esse, pode ter espaço).</summary>
    private static bool PareceEndereco(string texto)
    {
        if (texto.Length == 0 || texto.Any(char.IsWhiteSpace)) return false;

        foreach (var c in texto)
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('.' or '-' or '_' or ':'))
                return false;

        // ":" sozinho não é endereço; um host tem ao menos um caractere antes da porta
        return texto.Trim(':').Length > 0;
    }

    /// <summary>Porta do endereço, quando informada, tem de ser número de 1 a 65535. Null = ok.</summary>
    private static string? ValidarPorta(string endereco)
    {
        var doisPontos = endereco.LastIndexOf(':');
        if (doisPontos <= 0) return null;

        var porta = endereco[(doisPontos + 1)..];
        return int.TryParse(porta, out var numero) && numero is > 0 and <= 65535
            ? null
            : $"porta «{porta}» inválida (1 a 65535).";
    }
}
