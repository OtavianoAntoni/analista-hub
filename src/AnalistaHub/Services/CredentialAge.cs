using AnalistaHub.Models;

namespace AnalistaHub.Services;

/// <summary>
/// AUTH-001 — expiração de credencial. Regras fechadas com produto:
///
///  • vale para a credencial guardada no cofre (usuário + senha, DPAPI) — o token JWT do script
///    fica fora: ele vence sozinho em 45 min;
///  • prazo fixo de <b>150 dias corridos</b>, aviso a partir de <b>21 dias</b> antes;
///  • o relógio é o da última validação ACEITA pelo servidor (já persistida em AuthStatus "ok|when");
///    quando nunca houve validação, cai para o instante em que a credencial foi salva;
///  • aos 0 dias a ferramenta é bloqueada até o usuário reautenticar.
///
/// O timestamp é o instante em que o servidor aceitou, gravado LOCALMENTE — mudar o relógio da
/// máquina poderia esticar o prazo. Por isso o app mantém um "relógio alto" (o maior instante já
/// observado) e compara com ele: voltar o relógio não devolve dias.
/// </summary>
public static class CredentialAge
{
    /// <summary>Validade da credencial, em dias corridos (decisão de produto do 2.4.3).</summary>
    public const int ValidadeDias = 150;

    /// <summary>Quantos dias antes do vencimento o aviso começa a aparecer.</summary>
    public const int AvisoDias = 21;

    /// <summary>Fotografia do prazo de uma credencial.</summary>
    public sealed record Info(DateTime Referencia, int DiasRestantes, bool OrigemServidor)
    {
        public bool Vencida => DiasRestantes <= 0;
        public bool EmAviso => !Vencida && DiasRestantes <= AvisoDias;
    }

    /// <summary>Prazo da credencial desta ferramenta; null quando ela não tem credencial guardada.</summary>
    public static Info? Of(ToolManifest tool)
    {
        if (tool.Credentials is null || tool.Credentials.Fields.Count == 0) return null;

        var referencia = DateTime.MinValue;
        var doServidor = false;

        var auth = CredentialValidator.LastKnown(tool.Id);
        if (auth.State == AuthState.Ok && auth.When > DateTime.MinValue)
        {
            referencia = auth.When;
            doServidor = true;
        }

        // Só cai para o carimbo local quando nunca houve validação aceita: editar a senha sem o
        // servidor confirmar NÃO renova o prazo (senão bastaria re-digitar para ganhar 5 meses).
        if (!doServidor && SettingsService.Current.CredentialSavedAt.TryGetValue(tool.Id, out var salvo) &&
            DateTime.TryParse(salvo, out var quandoSalvo))
        {
            referencia = quandoSalvo;
        }

        if (referencia == DateTime.MinValue) return null;   // credencial antiga, sem carimbo: não expira

        var agora = RelogioAlto();
        var dias = ValidadeDias - (int)Math.Floor((agora - referencia).TotalDays);
        return new Info(referencia, Math.Max(0, dias), doServidor);
    }

    /// <summary>Estado de status quando a credencial venceu (usado pela bolinha, vermelho-alerta).</summary>
    public static ToolStatusSnapshot? Expired(ToolManifest tool)
    {
        var info = Of(tool);
        if (info is null || !info.Vencida) return null;

        return new ToolStatusSnapshot(ToolHealth.Expired,
            "Credenciais vencidas",
            $"A credencial de {tool.Name} passou de {ValidadeDias} dias. Reautentique na página da ferramenta.",
            info.Referencia);
    }

    /// <summary>Aviso para a tela (null quando não há o que avisar).</summary>
    public static string? Aviso(ToolManifest tool)
    {
        var info = Of(tool);
        if (info is null || !info.EmAviso) return null;

        return $"As credenciais de {tool.Name} expiram em {FormatarPrazo(info.DiasRestantes)}. " +
               "O AnalistaHub vai desautenticar esse usuário em breve, por favor tenha em mãos suas " +
               "credenciais para a próxima autenticação.";
    }

    /// <summary>\"3 semanas\" / \"5 dias\" / \"hoje\" — como o aviso fala de tempo.</summary>
    public static string FormatarPrazo(int dias)
    {
        if (dias <= 0) return "hoje";
        if (dias == 1) return "1 dia";
        if (dias < 14) return $"{dias} dias";
        var semanas = dias / 7;
        return semanas == 1 ? "1 semana" : $"{semanas} semanas";
    }

    /// <summary>
    /// Carimba a credencial como "validada agora pelo servidor" — chamado quando uma validação é
    /// aceita. É o que renova o prazo.
    /// </summary>
    public static void Renovar(string toolId)
    {
        SettingsService.Current.CredentialSavedAt[toolId] = DateTime.Now.ToString("o");
        SettingsService.Save();
    }

    /// <summary>
    /// O "agora" que a expiração usa: o maior instante já visto pela instalação. Guardar o maior
    /// impede que atrasar o relógio devolva dias de credencial.
    /// </summary>
    private static DateTime RelogioAlto()
    {
        var agora = DateTime.Now;
        var alto = SettingsService.Current.ClockHighWaterUtc;
        if (DateTime.TryParse(alto, out var marca) && marca > agora) return marca;

        SettingsService.Current.ClockHighWaterUtc = agora.ToString("o");
        SettingsService.Save();
        return agora;
    }
}
