using System.Security.Cryptography.X509Certificates;
using System.Text;
using AnalistaHub.Models;
using Microsoft.Win32;

namespace AnalistaHub.Services;

/// <summary>
/// TOOL-DIAG-001 — diagnóstico de ambiente EMBUTIDO no executável (decisão do 2.4.3).
///
/// Por que dentro do .exe: um `.ps1` que enumera pastas, ACLs e política de execução tem assinatura
/// comportamental muito parecida com ferramenta de reconhecimento — no endpoint com Kaspersky ele
/// seria quarentenado, agravando o PKG-005. O relatório sai do próprio processo já assinado.
///
/// LISTA FECHADA (revisada — nada fora daqui entra sem revisão de segurança):
///   1. identificação do app (versão, pasta, modo de teste, data)
///   2. pasta de ferramentas em uso: existe? dá para escrever nela? (teste de escrita de 1 byte)
///   3. conteúdo das pastas de ferramentas (nome, tamanho, data)
///   4. por ferramenta: manifesto, script declarado, existe?, assinatura
///   5. assinatura de cada .ps1 (quem assinou)
///   6. política de execução do PowerShell (somente leitura do registro)
///   7. gate embutido (o mesmo de --check-tools)
///   8. últimas 40 linhas do log do instalador
///   9. avisos estruturais (manifesto sem script, script órfão, pasta do usuário sombreando a instalada)
///
/// NÃO coleta: nome de usuário, nome da máquina, credencial, IP, conteúdo de config.local.json,
/// histórico, processos em execução. Caminhos de usuário saem mascarados (%USERPROFILE% etc.).
/// </summary>
public static class Diagnostico
{
    /// <summary>Marca que o relatório foi gerado nesta sessão (o aviso de falha só aparece uma vez).</summary>
    public static bool JaGeradoNestaSessao { get; private set; }

    /// <summary>Gera o relatório e devolve o caminho do .txt (e do .json quando pedido).</summary>
    public static (string Texto, string Json) Gerar(ToolCatalog? catalogo = null, string? destino = null)
    {
        catalogo ??= App.Catalog;
        var linhas = new List<string>();
        var json = new StringBuilder();

        void L(string texto = "") => linhas.Add(texto);
        void Secao(string titulo) { L(); L("=== " + titulo + " ==="); }

        // ---------------------------------------------------------------- 1. identificação
        Secao("app");
        L("versao          : " + UpdateService.CurrentVersion);
        L("pasta           : " + Mascarar(UpdateService.InstallDir));
        L("modo de teste   : " + (AppPaths.ModoDeTeste ? "sim" : "nao"));
        L("coletado em     : " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        L("windows         : " + Environment.OSVersion.VersionString);
        L("runtime         : " + Environment.Version);

        // ---------------------------------------------------------------- 2/3. pastas
        var instalada = AppPaths.BuiltinToolsDir;
        var usuario = AppPaths.ToolsDir;

        Secao("pastas de ferramentas");
        L("instalada: " + Mascarar(instalada));
        L("  existe  : " + SimNao(Directory.Exists(instalada)));
        L("  gravavel: " + SimNao(PodeEscrever(instalada)));
        L("usuario  : " + Mascarar(usuario));
        L("  existe  : " + SimNao(Directory.Exists(usuario)));
        L("  gravavel: " + SimNao(PodeEscrever(usuario)));

        foreach (var (pasta, rotulo) in new[] { (instalada, "instalada"), (usuario, "usuario") })
        {
            Secao("arquivos: " + rotulo);
            if (!Directory.Exists(pasta)) { L("(pasta ausente)"); continue; }
            var arquivos = Directory.GetFiles(pasta).OrderBy(f => f).ToList();
            if (arquivos.Count == 0) { L("(pasta vazia)"); continue; }
            foreach (var arquivo in arquivos)
            {
                var info = new FileInfo(arquivo);
                L($"  {info.Name,-28} {info.Length,9} bytes  {info.LastWriteTime:yyyy-MM-dd HH:mm}");
            }
        }

        // ---------------------------------------------------------------- 4. ferramentas
        Secao("ferramentas declaradas");
        foreach (var tool in catalogo.Tools)
        {
            L($"[{tool.Id}] {tool.Name}");
            L("  manifesto : " + Mascarar(tool.SourcePath) + (tool.FromUserFolder ? " (pasta do usuario)" : ""));
            if (tool.IsDataset)
            {
                L("  base      : " + Mascarar(tool.ExpandedDataset) + " -> existe: " + SimNao(tool.DatasetExists));
                continue;
            }

            L("  script    : " + Mascarar(tool.ExpandedScript) + " -> existe: " + SimNao(tool.ScriptExists));
            if (tool.ScriptExists) L("  assinatura: " + Assinatura(tool.ExpandedScript));
            if (tool.Network is not null)
                L("  servico   : host configurado: " + SimNao(!string.IsNullOrWhiteSpace(tool.Network.Host)) +
                  " · porta: " + (tool.Network.Port > 0 ? tool.Network.Port.ToString() : "nao definida"));
            if (tool.Credentials is not null)
                L("  credencial: campos preenchidos: " + (Probes.CheckCredentials(tool).Complete ? "todos" : "faltando " +
                    string.Join(", ", Probes.CheckCredentials(tool).Missing)));
        }

        // ---------------------------------------------------------------- 5. assinaturas
        Secao("assinatura dos .ps1");
        var assinou = false;
        foreach (var (pasta, rotulo) in new[] { (instalada, "instalada"), (usuario, "usuario") })
        {
            if (!Directory.Exists(pasta)) continue;
            foreach (var ps1 in Directory.GetFiles(pasta, "*.ps1").OrderBy(f => f))
            {
                assinou = true;
                L($"  [{rotulo}] {Path.GetFileName(ps1)} -> {Assinatura(ps1)}");
            }
        }
        if (!assinou) L("(nenhum .ps1 encontrado nas pastas de ferramentas)");

        // ---------------------------------------------------------------- 6. política de execução
        Secao("politica de execucao do PowerShell (registro)");
        foreach (var (raiz, nome) in new[]
        {
            (Registry.CurrentUser, "HKCU"), (Registry.LocalMachine, "HKLM"),
            (Registry.LocalMachine, "HKLM (WOW6432)")
        })
        {
            try
            {
                var caminho = @"Software\Microsoft\PowerShell\1\ShellIds\Microsoft.PowerShell";
                using var chave = raiz.OpenSubKey(caminho);
                var valor = chave?.GetValue("ExecutionPolicy") as string;
                L($"  {nome}: " + (string.IsNullOrWhiteSpace(valor) ? "(nao definida)" : valor));
            }
            catch (Exception ex) { L($"  {nome}: ilegivel ({ex.GetType().Name})"); }
        }

        // ---------------------------------------------------------------- 7. estado das ferramentas
        Secao("estado das ferramentas (fonte unica da bolinha)");
        foreach (var tool in catalogo.Tools)
        {
            var estado = ToolStatusService.Get(tool);
            L($"  {tool.Id,-14} {estado.Health.ToString().ToLowerInvariant(),-8} " +
              (estado.Reason.Length > 0 ? estado.Reason : "ok"));
        }
        L("  gate completo: rode  AnalistaHub.exe --check-tools  (mesma checagem, saida JSON)");

        // ---------------------------------------------------------------- 8. log do instalador
        Secao("log do instalador (ultimas 40 linhas)");
        var logSetup = Path.Combine(Path.GetTempPath(), "AnalistaHub-Setup.log");
        if (File.Exists(logSetup))
        {
            try
            {
                var ultimas = File.ReadAllLines(logSetup).TakeLast(40);
                foreach (var linha in ultimas) L("  " + Mascarar(linha));
            }
            catch (Exception ex) { L("  ilegivel: " + ex.GetType().Name); }
        }
        else L("  (sem log nesta sessao de usuario)");

        // ---------------------------------------------------------------- 9. avisos estruturais
        Secao("avisos estruturais");
        var avisos = AvisosEstruturais(instalada, usuario);
        if (avisos.Count == 0) L("  nenhum problema estrutural encontrado");
        foreach (var a in avisos) L("  * " + a);

        // ---------------------------------------------------------------- saída
        var texto = string.Join(Environment.NewLine, linhas);
        if (string.IsNullOrWhiteSpace(destino))
        {
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (string.IsNullOrWhiteSpace(desktop)) desktop = Path.GetTempPath();
            destino = Path.Combine(desktop, "AnalistaHub-diagnostico-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".txt");
        }

        var jsonPath = Path.ChangeExtension(destino, ".json");
        File.WriteAllText(destino, texto, new UTF8Encoding(false));
        File.WriteAllText(jsonPath, System.Text.Json.JsonSerializer.Serialize(new
        {
            versao = UpdateService.CurrentVersion,
            quando = DateTime.Now.ToString("o"),
            modo_teste = AppPaths.ModoDeTeste,
            pasta_instalacao = Mascarar(UpdateService.InstallDir),
            ferramentas = catalogo.Tools.Select(t => new
            {
                id = t.Id,
                problema = t.IsBroken ? t.LoadError : null,
                script_existe = t.OpensPanel ? (bool?)null : t.ScriptExists,
                base_existe = t.IsDataset ? t.DatasetExists : (bool?)null
            }),
            avisos
        }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));

        JaGeradoNestaSessao = true;
        AppPaths.Log($"diagnostico: relatorio gerado em {destino} ({linhas.Count} linhas)");
        return (destino, jsonPath);
    }

    /// <summary>Diz se alguma ferramenta está com problema que justifique oferecer o diagnóstico.</summary>
    public static bool PrecisaDeDiagnostico(out string motivo)
    {
        foreach (var tool in App.Catalog.Tools)
        {
            if (tool.IsBroken)
            {
                motivo = $"manifesto com problema em «{tool.Name}»";
                return true;
            }
            // painel próprio (kind: panel) não declara script — não é "script não encontrado"
            if (!tool.OpensPanel && !tool.ScriptExists)
            {
                motivo = $"script de «{tool.Name}» nao encontrado";
                return true;
            }
        }

        motivo = "";
        return false;
    }

    // ---------------------------------------------------------------- ajudantes

    private static List<string> AvisosEstruturais(string instalada, string usuario)
    {
        var avisos = new List<string>();

        void Conferir(string pasta, string rotulo)
        {
            if (!Directory.Exists(pasta)) return;
            var declarados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var manifesto in Directory.GetFiles(pasta, "*.json"))
            {
                string? alvo = null;
                try
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(manifesto));
                    if (doc.RootElement.TryGetProperty("script", out var s)) alvo = s.GetString();
                }
                catch { avisos.Add($"[{rotulo}] {Path.GetFileName(manifesto)} nao e JSON valido"); continue; }

                if (string.IsNullOrWhiteSpace(alvo)) continue;
                declarados.Add(Normalizar(Path.GetFileNameWithoutExtension(alvo)));
                if (!File.Exists(Path.Combine(pasta, alvo)))
                    avisos.Add($"[{rotulo}] {Path.GetFileName(manifesto)} aponta \"{alvo}\", que NAO existe nesta pasta");
            }

            foreach (var script in Directory.GetFiles(pasta, "*.ps1"))
            {
                if (!declarados.Contains(Normalizar(Path.GetFileNameWithoutExtension(script))))
                    avisos.Add($"[{rotulo}] script {Path.GetFileName(script)} nao e declarado por nenhum manifesto desta pasta");
            }
        }

        Conferir(instalada, "instalada");
        Conferir(usuario, "usuario");

        if (Directory.Exists(instalada) && Directory.Exists(usuario))
        {
            foreach (var doUsuario in Directory.GetFiles(usuario, "*.json"))
            {
                var gemeo = Path.Combine(instalada, Path.GetFileName(doUsuario));
                if (File.Exists(gemeo))
                    avisos.Add($"[sombreamento] {Path.GetFileName(doUsuario)} existe na pasta do usuario E na instalada - a do usuario prevalece");
            }
        }

        return avisos;
    }

    private static string Normalizar(string nome) => nome.ToLowerInvariant().Replace('_', '-');

    /// <summary>
    /// Quem assinou o arquivo (Authenticode). Não valida cadeia nem revogação — só diz se há
    /// assinatura. O nome do titular é MASCARADO: o certificado local carrega usuário e máquina
    /// no CN (ex.: "… (fulano@MAQUINA)"), e o relatório sai da máquina.
    /// </summary>
    private static string Assinatura(string caminho)
    {
        try
        {
            var bruto = X509Certificate.CreateFromSignedFile(caminho);
            using var cert = new X509Certificate2(bruto);
            var nome = cert.GetNameInfo(X509NameType.SimpleName, false);

            // "Analista Hub — Assinatura Local (fulano@MAQUINA)" -> "Analista Hub — Assinatura Local"
            var parentese = nome.IndexOf('(');
            if (parentese > 0) nome = nome[..parentese].TrimEnd();

            return "assinado por " + Mascarar(nome);
        }
        catch (Exception ex)
        {
            return "SEM assinatura (" + ex.GetType().Name + ")";
        }
    }

    /// <summary>Teste de escrita mínimo: criar e apagar um arquivo de 1 byte. Não altera nada.</summary>
    private static bool PodeEscrever(string pasta)
    {
        if (string.IsNullOrWhiteSpace(pasta) || !Directory.Exists(pasta)) return false;
        var sonda = Path.Combine(pasta, ".hub-sonda-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            File.WriteAllBytes(sonda, new byte[] { 0 });
            return true;
        }
        catch { return false; }
        finally
        {
            try { if (File.Exists(sonda)) File.Delete(sonda); } catch { }
        }
    }

    /// <summary>Troca os caminhos da pessoa pelos marcadores — o relatório vai sair da máquina.</summary>
    private static string Mascarar(string? texto)
    {
        if (string.IsNullOrEmpty(texto)) return "";

        var resultado = texto;
        foreach (var (valor, marcador) in new[]
        {
            (Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "%USERPROFILE%"),
            (Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "%LOCALAPPDATA%"),
            (Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "%APPDATA%"),
            (Path.GetTempPath().TrimEnd('\\'), "%TEMP%")
        })
        {
            if (!string.IsNullOrWhiteSpace(valor))
                resultado = resultado.Replace(valor, marcador, StringComparison.OrdinalIgnoreCase);
        }

        var usuario = Environment.UserName;
        if (!string.IsNullOrWhiteSpace(usuario))
            resultado = resultado.Replace(usuario, "%USUARIO%", StringComparison.OrdinalIgnoreCase);

        return resultado;
    }

    private static string SimNao(bool valor) => valor ? "sim" : "nao";
}
