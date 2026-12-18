using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace AnalistaHub.Services;

/// <summary>
/// OTDR-006 — o Analista HUB como leitor de arquivos <c>.sor</c> no Windows.
///
/// Duas coisas diferentes, de propósito:
/// <list type="bullet">
/// <item><b>candidato</b> — <c>HKCU\Software\Classes\.sor\OpenWithProgids</c> + o ProgId
/// <c>AnalistaHub.sor</c> com o comando <c>"...\AnalistaHub.exe" "%1"</c>. Não precisa de
/// administrador e é reversível.</item>
/// <item><b>padrão de fato</b> — desde o Windows 8 o sistema guarda a escolha em
/// <c>UserChoice</c>, com hash por usuário; nenhum programa pode gravar isso por fora. O caminho
/// legítimo é abrir a tela do Windows já apontada para o ProgId
/// (<c>IApplicationAssociationRegistrationUI::LaunchAdvancedAssociationUI</c>), onde o usuário
/// confirma.</item>
/// </list>
///
/// O caminho do executável muda quando o atualizador troca a pasta (UPD-013), por isso o registro
/// é reescrito a cada abertura do HUB quando a preferência está ligada.
/// </summary>
public static class FileAssociation
{
    public const string ProgId = "AnalistaHub.sor";
    private const string Extensao = ".sor";
    private const string Classes = @"Software\Classes";
    private const string UserChoice = @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.sor\UserChoice";

    private static string Exe => Environment.ProcessPath ?? "";

    /// <summary>O candidato está registrado neste usuário?</summary>
    public static bool CandidatoRegistrado
    {
        get
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey($@"{Classes}\{Extensao}\OpenWithProgids");
                return k?.GetValue(ProgId) is not null;
            }
            catch { return false; }
        }
    }

    /// <summary>O .sor está associado a nós como padrão (UserChoice aponta para o nosso ProgId)?</summary>
    public static bool EhPadrao
    {
        get
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(UserChoice);
                return (k?.GetValue("ProgId") as string)?.Equals(ProgId, StringComparison.OrdinalIgnoreCase) == true;
            }
            catch { return false; }
        }
    }

    /// <summary>
    /// Registra (ou reescreve o caminho) do candidato. Chamado quando o usuário liga o toggle e a
    /// cada abertura do HUB com a preferência ligada — é o que sobrevive à troca de pasta do update.
    /// </summary>
    public static bool Registrar()
    {
        try
        {
            var exe = Exe;
            if (string.IsNullOrWhiteSpace(exe) || !System.IO.File.Exists(exe)) return false;

            using (var openWith = Registry.CurrentUser.CreateSubKey($@"{Classes}\{Extensao}\OpenWithProgids"))
                openWith?.SetValue(ProgId, "", RegistryValueKind.String);

            using (var prog = Registry.CurrentUser.CreateSubKey($@"{Classes}\{ProgId}"))
            {
                prog?.SetValue("", "Curva OTDR (.sor)", RegistryValueKind.String);
                using var icon = prog?.CreateSubKey("DefaultIcon");
                icon?.SetValue("", $"\"{System.IO.Path.Combine(System.IO.Path.GetDirectoryName(exe)!, "Assets", "app.ico")}\",0",
                    RegistryValueKind.String);
                using var cmd = prog?.CreateSubKey(@"shell\open\command");
                cmd?.SetValue("", $"\"{exe}\" \"%1\"", RegistryValueKind.String);
            }

            using (var app = Registry.CurrentUser.CreateSubKey($@"{Classes}\Applications\AnalistaHub.exe"))
            {
                using var tip = app?.CreateSubKey("SupportedTypes");
                tip?.SetValue(Extensao, "", RegistryValueKind.String);
                using var cmd = app?.CreateSubKey(@"shell\open\command");
                cmd?.SetValue("", $"\"{exe}\" \"%1\"", RegistryValueKind.String);
            }

            AppPaths.Log($"FileAssociation: candidato registrado para {Extensao} → {exe}");
            return true;
        }
        catch (Exception ex)
        {
            AppPaths.Log("FileAssociation.Registrar: " + ex.Message);
            return false;
        }
    }

    /// <summary>Apaga o que o HUB criou (desinstalação explícita). Não toca em UserChoice.</summary>
    public static void Remover()
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree($@"{Classes}\{ProgId}", throwOnMissingSubKey: false);
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\Applications\AnalistaHub.exe", throwOnMissingSubKey: false);
            using var openWith = Registry.CurrentUser.OpenSubKey($@"{Classes}\{Extensao}\OpenWithProgids", writable: true);
            openWith?.DeleteValue(ProgId, throwOnMissingValue: false);
            AppPaths.Log("FileAssociation: entradas do candidato removidas");
        }
        catch (Exception ex) { AppPaths.Log("FileAssociation.Remover: " + ex.Message); }
    }

    /// <summary>
    /// Abre a tela do Windows "como você quer abrir .sor?", já no Analista Hub. É o único caminho
    /// suportado para o usuário transformar o candidato em padrão de fato.
    /// </summary>
    public static bool AbrirTelaDoWindows()
    {
        try
        {
            var tipo = Type.GetTypeFromCLSID(new Guid("1968106d-f3b5-44cf-890e-116fcb9ecef1"));
            if (tipo is not null)
            {
                var ui = (IApplicationAssociationRegistrationUI)Activator.CreateInstance(tipo)!;
                var hr = ui.LaunchAdvancedAssociationUI(ProgId);
                AppPaths.Log($"FileAssociation: tela do Windows aberta hr=0x{hr:X8}");
                if (hr == 0) return true;
            }
        }
        catch (Exception ex) { AppPaths.Log("FileAssociation.AbrirTelaDoWindows: " + ex.Message); }

        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            AppPaths.Log("FileAssociation.AbrirTelaDoWindows (fallback): " + ex.Message);
            return false;
        }
    }

    [ComImport, Guid("1f76a5f9-8dd4-49e5-9598-2c8d0b0a8c2e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IApplicationAssociationRegistrationUI
    {
        [PreserveSig] int LaunchAdvancedAssociationUI([MarshalAs(UnmanagedType.LPWStr)] string pszAppRegName);
    }
}
