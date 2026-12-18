using System.Runtime.InteropServices;
using System.Text;
using AnalistaHub.Models;
using AnalistaHub.Services;

namespace AnalistaHub;

/// <summary>
/// Modo de linha de comando, sem janela. Serve para o instalador e para diagnóstico:
///   AnalistaHub.exe --list-tools
///   AnalistaHub.exe --test mkt-serial 10.0.0.1
///   AnalistaHub.exe --probe mkt-serial
/// Imprime JSON e sai com 0 (ok) ou 1 (falha).
/// </summary>
public static class Cli
{
    [DllImport("kernel32.dll")] private static extern bool AttachConsole(int processId);
    private const int ATTACH_PARENT_PROCESS = -1;

    // janela descartável para testar RegisterHotKey fora da interface (--try-hotkey)
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(int exStyle, string className, string windowName, int style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);

    public static bool IsCliInvocation(string[] args) =>
        args.Length > 0 && args[0] is "--list-tools" or "--test" or "--probe" or "--version" or "--help"
            or "--set-cred" or "--clear-cred" or "--set-trigger" or "--validate-cred" or "--check-tools"
            or "--try-hotkey" or "--whatsnew" or "--hotkeys" or "--ping" or "--ping-sim" or "--tool-status"
            or "--diagnostico" or "--accent" or "--tool-visibility"
            or "--check-update" or "--download-update" or "--apply-update" or "--update-flow"
            or "--update-channels" or "--set-channel" or "--update-script"
            or "--set-rede-path" or "--sign-tools" or "--validate-rede" or "--import-rede" or "--search-sse"
            or "--vsc-scan" or "--vsc-servers" or "--sip-probe" or "--otdr-scan" or "--sor-assoc";

    public static int Run(string[] args, ToolCatalog catalog)
    {
        AttachConsole(ATTACH_PARENT_PROCESS);
        try
        {
            Console.OutputEncoding = Encoding.UTF8;
        }
        catch { }

        var command = args[0];
        var output = new StringBuilder();

        switch (command)
        {
            case "--version":
                output.AppendLine(Json(new { ok = true, version = typeof(App).Assembly.GetName().Version?.ToString(3) }));
                break;

            case "--help":
                output.AppendLine("Analista Hub — uso:");
                output.AppendLine("  AnalistaHub.exe                     abre a janela principal");
                output.AppendLine("  AnalistaHub.exe --list-tools        lista as ferramentas e o que exigem");
                output.AppendLine("  AnalistaHub.exe --test <id> [valor] executa a ferramenta e imprime o resultado");
                output.AppendLine("  AnalistaHub.exe --probe <id>        testa serviço e credenciais da ferramenta");
                output.AppendLine("  AnalistaHub.exe --set-cred <id> <campo>   grava credencial lida do STDIN");
                output.AppendLine("  AnalistaHub.exe --clear-cred <id>   apaga as credenciais guardadas da ferramenta");
                output.AppendLine("  AnalistaHub.exe --validate-cred <id> confirma as credenciais no serviço");
                output.AppendLine("  AnalistaHub.exe --check-tools       valida o catálogo (manifesto, script, campos)");
                output.AppendLine("  AnalistaHub.exe --sign-tools [--force]  assina os scripts das ferramentas (assinatura local)");
                output.AppendLine("  AnalistaHub.exe --set-rede-path <pasta> aponta a pasta de dados da equipe (sse-rede)");
                output.AppendLine("  AnalistaHub.exe --try-hotkey [combo] testa se o Windows libera o atalho global");
                output.AppendLine("  AnalistaHub.exe --ping <ip> [--count N] [--timeout ms]  pinga o destino (ICMP) e mede");
                output.AppendLine("  AnalistaHub.exe --ping-sim [--debounce ms]  prova debounce, cancelamento e trava de 100");
                output.AppendLine("  AnalistaHub.exe --whatsnew         mostra o que mudou na versão instalada (PATCHLOG)");
                output.AppendLine("  AnalistaHub.exe --check-update      consulta o canal de atualização e imprime o resultado");
                output.AppendLine("  AnalistaHub.exe --download-update   baixa e prepara a atualização (não aplica)");
                output.AppendLine("  AnalistaHub.exe --update-channels   mostra o canal efetivo, a origem e a URL de cada provedor");
                output.AppendLine("  AnalistaHub.exe --set-channel <canal>   troca o canal (main/beta) gravando settings.json e config.local.json");
                output.AppendLine("  AnalistaHub.exe --apply-update      aplica a atualização preparada e reabre o app");
                output.AppendLine("  AnalistaHub.exe --update-script     imprime o apply-update.cmd que seria agendado (diagnóstico)");
                output.AppendLine("  AnalistaHub.exe --vsc-servers \"<texto>\"  valida o texto dos servidores do VSC (uma linha por servidor)");
                output.AppendLine("  AnalistaHub.exe --sip-probe <host[:porta]> [--timeout ms]  prova de vida do proxy SIP (OPTIONS, read-only)");
                output.AppendLine("  AnalistaHub.exe --otdr-scan <arquivo|pasta>... [--bruto]  lê curvas .sor e imprime parâmetros e eventos (JSON)");
                break;

            case "--hotkeys":
            {
                // Diagnóstico dos atalhos por ferramenta: registra um a um numa janela descartável e
                // relata aceite, recusa e conflito — sem abrir a interface.
                var hwnd = CreateWindowEx(0, "STATIC", "hub-hotkeys-test", 0, 0, 0, 0, 0,
                    IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                if (hwnd == IntPtr.Zero)
                {
                    output.AppendLine(Json(new { ok = false, erro = "não consegui criar janela de teste" }));
                    break;
                }

                var linhas = new List<object>();
                var paleta = SettingsService.Current.Hotkey;

                using (var svc = new HotkeyService(hwnd))
                {
                    var paletaOk = svc.Register(paleta, out var erroPaleta);

                    foreach (var par in SettingsService.Current.ToolHotkeys.OrderBy(p => p.Key))
                    {
                        var conflito = svc.Conflito(par.Value, par.Key);
                        var ok = conflito is null && svc.RegisterTool(par.Key, par.Value, out _);
                        var erro = conflito ?? (ok ? "" : "o Windows recusou esta combinação");
                        linhas.Add(new
                        {
                            ferramenta = par.Key,
                            atalho = par.Value,
                            ok,
                            problema = erro
                        });
                        // mantém registrado: o próximo é checado contra este (é o que revela conflito)
                    }

                    output.AppendLine(Json(new
                    {
                        ok = linhas.Cast<dynamic>().All(l => (bool)l.ok),
                        paleta,
                        paleta_registrada = paletaOk,
                        erro_paleta = erroPaleta,
                        atalhos = linhas
                    }, true));
                }

                DestroyWindow(hwnd);
                break;
            }

            case "--try-hotkey":
            {
                // Diagnóstico do atalho: diz se o Windows libera a combinação AGORA e prova que, quando
                // ela está ocupada, o atalho salvo continua valendo (a troca é transacional).
                var combo = args.ElementAtOrDefault(1) ?? SettingsService.Current.Hotkey;
                var hwnd = CreateWindowEx(0, "STATIC", "hub-hotkey-test", 0, 0, 0, 0, 0,
                    IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                if (hwnd == IntPtr.Zero)
                {
                    output.AppendLine(Json(new { ok = false, erro = "não consegui criar janela de teste" }));
                    break;
                }

                using (var svc = new HotkeyService(hwnd))
                {
                    var salvo = SettingsService.Current.Hotkey;
                    var salvoOk = svc.Register(salvo, out var erroSalvo);
                    var tentadoOk = svc.Register(combo, out var erroTentado);

                    output.AppendLine(Json(new
                    {
                        ok = tentadoOk,
                        salvo,
                        salvo_registrado = salvoOk,
                        erro_salvo = erroSalvo,
                        // o que está REALMENTE gravado no disco agora (prova que a preferência
                        // sobrevive ao próximo início; comparação por valor, não por texto)
                        salvo_no_disco = SettingsService.ReadFromDisk()?.Hotkey,
                        disco_confere = SettingsService.ReadFromDisk()?.Hotkey == salvo,
                        tentado = combo,
                        tentado_registrado = tentadoOk,
                        erro_tentado = erroTentado,
                        ainda_ativo = svc.CurrentCombo
                    }, true));
                }
                DestroyWindow(hwnd);
                break;
            }

            case "--whatsnew":
            {
                // Mostra o que mudou na versão instalada (lido do PATCHLOG.md ao lado do exe).
                var texto = PatchNotes.SectionFor(UpdateService.CurrentVersion);
                if (texto is null)
                    output.AppendLine(Json(new { ok = false, versao = UpdateService.CurrentVersion,
                        motivo = "PATCHLOG.md não encontrado ao lado do programa" }, true));
                else
                    output.AppendLine(Json(new { ok = true, versao = UpdateService.CurrentVersion, notas = texto }, true));
                Write(output.ToString());
                return 0;
            }

            case "--sign-tools":
            {
                // SIG-001: diagnóstico e uso pelo instalador. Assina os tools\*.ps1 que mudaram
                // (ou todos, com --force) e imprime o estado — inclusive o motivo quando não dá.
                var forcar = args.Contains("--force");
                var maquina = args.Contains("--machine");
                var estado = ToolSigning.Ensure(forcar, maquina);
                output.AppendLine(Json(new
                {
                    ok = estado.Status == "ok",
                    status = estado.Status,
                    motivo = estado.Motivo,
                    escopo = estado.Escopo,
                    politica = estado.Politica,
                    pode_assinar = estado.PodeAssinar,
                    thumbprint = estado.Thumbprint,
                    subject = estado.Subject,
                    valido_ate = estado.ValidoAte,
                    pasta = estado.Pasta,
                    arquivos = estado.Arquivos.Select(a => new { arquivo = a.Arquivo, status = a.Status, motivo = a.Motivo })
                }, true));
                Write(output.ToString());
                return estado.Status == "ok" ? 0 : 1;
            }

            case "--set-rede-path":
            {
                // Instalador (página de destino): grava a pasta de dados da equipe no config.local.json
                // DESTA máquina, preservando as outras chaves. Sem argumento = remove a chave e volta
                // para a descoberta automática (NET-005).
                var valor = (args.ElementAtOrDefault(1) ?? "").Trim();
                var gravou = LocalConfig.Set("sse-rede.path", valor);
                output.AppendLine(Json(new
                {
                    ok = gravou,
                    chave = "sse-rede.path",
                    valor,
                    arquivo = LocalConfig.FilePath
                }, true));
                Write(output.ToString());
                return gravou ? 0 : 1;
            }

            case "--validate-rede":
            case "--import-rede":
            {
                // SSE-002 sem UI: valida (e opcionalmente copia) uma lista de NMs. É o mesmo caminho
                // que o botão da página usa, então serve de prova e de diagnóstico no instalador.
                var caminho = (args.ElementAtOrDefault(1) ?? "").Trim();

                if (command == "--validate-rede")
                {
                    var v = SseCatalog.ValidarRede(caminho);
                    output.AppendLine(Json(new { ok = v.Ok, cidades = v.Cidades, motivo = v.Motivo, arquivo = caminho }, true));
                    Write(output.ToString());
                    return v.Ok ? 0 : 1;
                }

                var importado = SseCatalog.ImportarRede(caminho, args.Contains("--force"));
                output.AppendLine(Json(new
                {
                    ok = importado.Ok,
                    cidades = importado.Cidades,
                    detalhe = importado.Motivo,
                    arquivo = caminho
                }, true));
                Write(output.ToString());
                return importado.Ok ? 0 : 1;
            }

            case "--search-sse":
            {
                // SSE-001: prova o ranking sem abrir o painel (mesmo SseCatalog.Search da tela).
                var termo = (args.ElementAtOrDefault(1) ?? "").Trim();
                var limite = Math.Clamp(IntArg(args, "--limit", 10), 1, 100);
                var achados = SseCatalog.Current.Search(termo);

                output.AppendLine(Json(new
                {
                    termo,
                    total = achados.Count,
                    resultados = achados.Take(limite).Select(c => new
                    {
                        sigla = c.Sigla,
                        nome = c.Name,
                        uf = c.Uf,
                        nm = c.HasAccess
                    }).ToList()
                }, true));
                Write(output.ToString());
                return 0;
            }

            case "--check-tools":
            {
                // --skip-scripts valida só a estrutura do catálogo (base local, campos de credencial)
                // sem exigir o arquivo do script — útil em build que não copiou tools/ ainda.
                // A regra de LOCAL do script vale sempre (ver docs/REGRAS-DE-FERRAMENTA.md R9).
                var skipScripts = args.Contains("--skip-scripts");
                var problems = new List<object>();
                foreach (var tool in catalog.Tools)
                {
                    if (tool.IsBroken)
                    {
                        problems.Add(new { id = tool.Id, problema = "manifesto: " + tool.LoadError });
                        continue;
                    }

                    if (tool.IsDataset)
                    {
                        if (!tool.DatasetExists)
                            problems.Add(new { id = tool.Id, problema = "base não encontrada: " + tool.ExpandedDataset });
                    }
                    else if (tool.IsPanel)
                    {
                        // VSC-001: painel é código do app — não tem script nem base para conferir.
                        // O que o gate ainda checa para ela é o resto (descrição, ícone, campos).
                    }
                    else if (!skipScripts && !tool.ScriptExists)
                        problems.Add(new { id = tool.Id, problema = "script não encontrado: " + tool.ExpandedScript });
                    // A regra R9 (script ao lado do manifesto, sem caminho, nunca no Espanso) é
                    // aplicada no carregamento do catálogo: quem viola nem entra como ferramenta
                    // válida — aparece acima como "manifesto: …".

                    if (tool.Credentials is not null && tool.Credentials.Fields.Count == 0)
                        problems.Add(new { id = tool.Id, problema = "credenciais declaradas sem campos" });

                    // R12: a descrição é a frase curta da ferramenta. Metadado técnico (contagem, data,
                    // "agora:", separadores) pertence ao rodapé/estado, não à descrição — foi o que
                    // duplicou texto na HUD e virou ruído nos scripts antigos.
                    var descProblema = DescriptionProblem(tool.Description);
                    if (descProblema is not null)
                        problems.Add(new { id = tool.Id, problema = "descrição: " + descProblema });

                    // Ícone por arquivo (R10): se o manifesto aponta um .ico/.png, o arquivo tem de existir
                    // ao lado dele. Sem isso a ferramenta cai no glifo genérico — funciona, mas não é o
                    // ícone que o analista escolheu.
                    if (tool.IconIsFile && !tool.IconFileExists)
                        problems.Add(new { id = tool.Id, problema = "ícone não encontrado: " + tool.ExpandedIconFile });

                    // R10 (fonte do Google): "material:nome" só vale se a fonte viajou no pacote e se
                    // o nome existe no mapa. Erro de digitação não pode virar glifo genérico em
                    // silêncio — o analista veria a ferramenta com o ícone errado e ninguém saberia.
                    if (tool.IconIsMaterial)
                    {
                        if (!MaterialIcons.Disponivel)
                            problems.Add(new { id = tool.Id, problema = "ícones Google: " + MaterialIcons.ProblemaDeInstalacao() });
                        else if (!MaterialIcons.TentarGlifo(tool.IconMaterialName, out _))
                            problems.Add(new
                            {
                                id = tool.Id,
                                problema = $"ícone Material desconhecido: «{tool.IconMaterialName}» " +
                                           "(nomes em Assets/Fonts/MaterialIcons-Regular.codepoints)"
                            });
                    }

                    // R14: "ping" é do campo de IP. Em campo de texto o HUD não teria o que pingar,
                    // e a promessa do manifesto ficaria só no papel.
                    foreach (var campo in tool.Inputs.Where(i => i.Ping &&
                                 !string.Equals(i.Type, "ip", StringComparison.OrdinalIgnoreCase)))
                        problems.Add(new { id = tool.Id, problema = $"ping declarado fora de campo IP: «{campo.Label}» ({campo.Type})" });

                    // CFG-002: o conceito de gatilho saiu do produto no 2.2.1. Um manifesto antigo com
                    // "trigger" carregaria em silêncio (chave desconhecida é ignorada) prometendo algo
                    // que ninguém usa — o gate manda remover.
                    if (ManifestoDeclara("trigger", tool.SourcePath))
                        problems.Add(new { id = tool.Id, problema = "manifesto ainda declara \"trigger\" — remova o campo (CFG-002, 2.2.1)" });

                    // CFG-007: exigência de configuração precisa de alvo completo. Sem "section", o
                    // bloqueio não teria onde destacar e a mensagem citaria uma chave de arquivo
                    // (`vsc-log.vscs`) em vez de um lugar da tela.
                    foreach (var exigencia in tool.RequiredConfig)
                    {
                        if (string.IsNullOrWhiteSpace(exigencia.Key))
                            problems.Add(new { id = tool.Id, problema = "requiredConfig: item sem \"key\"" });
                        else if (string.IsNullOrWhiteSpace(exigencia.Section))
                            problems.Add(new
                            {
                                id = tool.Id,
                                problema = $"requiredConfig: «{exigencia.Key}» sem \"section\" — é a área que o destaque procura"
                            });
                    }
                }

                // Chaves ${CFG:...} que o catálogo pediu e a máquina não tem. NÃO é erro de catálogo
                // (o repositório é público e não traz endereço nenhum) — é aviso de instalação.
                // CFG-008: chave de ferramenta DESATIVADA não é cobrada (ela não está carregada).
                var avisos = LocalConfig.Faltando
                    .Where(k => !ToolVisibility.ChaveDesativada(k))
                    .Select(k => $"configuração local ausente: {k} (em {LocalConfig.FilePath})")
                    .ToList();

                // NET-002/NET-005: lista de NMs. O gate mostra o caminho EFETIVO (o que o app está
                // usando agora) e o resultado de cada candidato — antes ele só olhava sse-rede.path
                // e ficava cego para candidatos/variável de ambiente.
                var sse = SseCatalog.Current;
                if (sse.RedeLocalCarregada)
                {
                    avisos.Add($"lista de NMs em uso: {sse.RedeLocalPath} " +
                               $"({sse.RedeCidades} cidade(s), origem: {sse.RedeLocalOrigem})");
                }
                else if (sse.RedeAviso.Length > 0)
                {
                    avisos.Add(sse.RedeAviso);
                }

                foreach (var candidato in sse.RedeOrigens.Where(o => !o.Ok))
                    avisos.Add($"lista de NMs: {candidato.Origem} → {candidato.Status} " +
                               $"({candidato.Caminho}{(candidato.Motivo.Length > 0 ? " · " + candidato.Motivo : "")})");

                var rede = new
                {
                    carregada = sse.RedeLocalCarregada,
                    caminho_efetivo = sse.RedeLocalPath,
                    origem = sse.RedeLocalOrigem,
                    cidades = sse.RedeCidades,
                    aviso = sse.RedeAviso,
                    candidatos = sse.RedeOrigens.Select(o => new
                    {
                        origem = o.Origem,
                        caminho = o.Caminho,
                        status = o.Status,
                        motivo = o.Motivo,
                        cidades = o.Cidades
                    })
                };

                // SIG-001: estado da assinatura local das ferramentas. Aqui só LÊ o estado — assinar
                // reescreve os .ps1 e é papel do --sign-tools / do startup, não do gate.
                var assinatura = ToolSigning.LerEstado();
                var statusAssinatura = assinatura?.Status ?? "ausente";
                if (statusAssinatura is "invalida" or "politica_bloqueia" or "somente_leitura")
                    avisos.Add($"assinatura das ferramentas: {statusAssinatura} — {assinatura?.Motivo}");

                // PKG-003: manifesto da pasta do usuário ignorado em favor do instalado (não é problema:
                // a ferramenta funciona; é aviso do que foi substituído e por quê).
                foreach (var t in catalog.Tools.Where(t => t.LoadWarning is not null))
                    avisos.Add($"catálogo {t.Id}: {t.LoadWarning}");

                output.AppendLine(Json(new
                {
                    ok = problems.Count == 0,
                    ferramentas = catalog.Tools.Count,
                    problemas = problems,
                    avisos,
                    assinatura = statusAssinatura,
                    assinatura_motivo = assinatura?.Motivo ??
                        "as ferramentas ainda não foram assinadas nesta máquina (AnalistaHub.exe --sign-tools)",
                    rede
                }, true));

                Write(output.ToString());
                return problems.Count == 0 ? 0 : 1;
            }

            case "--validate-cred":
            {
                var tool = catalog.Find(args.ElementAtOrDefault(1) ?? "");
                if (tool is null) return Fail(output, "ferramenta não encontrada");
                if (!CredentialValidator.CanValidate(tool)) return Fail(output, "ferramenta sem regra de validação declarada");

                var result = CredentialValidator.ValidateAsync(tool, CancellationToken.None).GetAwaiter().GetResult();
                output.AppendLine(Json(new
                {
                    ok = result.State == AuthState.Ok,
                    ferramenta = tool.Id,
                    estado = result.State.ToString().ToLowerInvariant(),
                    mensagem = result.Message
                }, true));
                Write(output.ToString());
                return result.State == AuthState.Ok ? 0 : 1;
            }

            case "--set-cred":
            {
                var tool = catalog.Find(args.ElementAtOrDefault(1) ?? "");
                if (tool is null) return Fail(output, "ferramenta não encontrada");
                var key = args.ElementAtOrDefault(2) ?? "";
                if (tool.Credentials is null || tool.Credentials.Fields.All(f => !string.Equals(f.Key, key, StringComparison.OrdinalIgnoreCase)))
                    return Fail(output, $"campo de credencial \"{key}\" não existe na ferramenta {tool.Id}");

                // o valor vem do STDIN: assim não aparece em lista de processos nem em histórico de shell
                string? line;
                try { line = Console.In.ReadLine(); } catch { line = null; }
                if (string.IsNullOrEmpty(line)) return Fail(output, "nenhum valor recebido no STDIN");

                CredentialStore.Set(tool.Id, key, line.Trim());
                var state = Probes.CheckCredentials(tool);
                output.AppendLine(Json(new
                {
                    ok = state.Complete,
                    ferramenta = tool.Id,
                    campo = key,
                    credenciais_completas = state.Complete,
                    faltando = state.Missing
                }, true));
                Write(output.ToString());
                return state.Complete ? 0 : 0;
            }

            case "--clear-cred":
            {
                var tool = catalog.Find(args.ElementAtOrDefault(1) ?? "");
                if (tool is null) return Fail(output, "ferramenta não encontrada");
                CredentialStore.Clear(tool.Id);
                output.AppendLine(Json(new { ok = true, ferramenta = tool.Id, credenciais = "apagadas" }));
                break;
            }

            case "--diagnostico":
            {
                // TOOL-DIAG-001: relatório de ambiente gerado DENTRO do executável (assinado), sem
                // .ps1 solto — um script que enumera pastas e política de execução é quarentenado.
                var outIdx = Array.IndexOf(args, "--out");
                var destino = outIdx >= 0 && outIdx + 1 < args.Length ? args[outIdx + 1] : null;

                var (relatorio, jsonRelatorio) = Diagnostico.Gerar(catalog, destino);
                output.AppendLine(Json(new { ok = true, relatorio, json = jsonRelatorio }, true));
                Write(output.ToString());
                return 0;
            }

            case "--tool-visibility":
            {
                // CFG-008: liga/desliga uma ferramenta pelo MESMO serviço do toggle do menu lateral
                // (ToolVisibility), sem UI. Uso: --tool-visibility <id> on|off
                var id = args.Length > 1 ? args[1] : "";
                var estado = args.Length > 2 ? args[2].Trim().ToLowerInvariant() : "";
                if (id.Length == 0 || (estado != "on" && estado != "off"))
                {
                    output.AppendLine(Json(new { ok = false, erro = "uso: --tool-visibility <id> on|off" }, true));
                    Write(output.ToString());
                    return 2;
                }
                var gravou = ToolVisibility.Definir(id, estado == "on");
                output.AppendLine(Json(new
                {
                    ok = gravou,
                    id,
                    ativa = estado == "on",
                    desativadas = ToolVisibility.Desativadas(),
                    arquivo = LocalConfig.FilePath
                }, true));
                Write(output.ToString());
                return gravou ? 0 : 1;
            }

            case "--accent":
            {
                // UI-006: cor de destaque em vigor — família de tokens, ajuste AA e fallback.
                // --accent-sim "#RRGGBB" força uma cor (prova do ajuste e captura de tela).
                var simIdx = Array.IndexOf(args, "--accent-sim");
                if (simIdx >= 0 && simIdx + 1 < args.Length &&
                    AccentTheme.TryParse(args[simIdx + 1], out var forcada))
                    AccentTheme.Forcar(forcada);
                AccentTheme.Apply("cli");
                output.AppendLine(AccentTheme.Diagnostico());
                Write(output.ToString());
                return 0;
            }

            case "--tool-status":
            {
                // SQ-008 / HOME-002 / AUTH-001 sem UI: a MESMA fonte que a bolinha do Início e da
                // busca rápida usam (ToolStatusService), por ferramenta. Sem rede — a checagem de
                // comunicação é sob demanda, como na tela.
                var alvo = args.ElementAtOrDefault(1);
                var lista = string.IsNullOrWhiteSpace(alvo)
                    ? catalog.Tools
                    : catalog.Tools.Where(t => string.Equals(t.Id, alvo, StringComparison.OrdinalIgnoreCase)).ToList();

                if (lista.Count == 0) return Fail(output, $"ferramenta «{alvo}» não encontrada");

                var itens = lista.Select(t =>
                {
                    var estado = ToolStatusService.Get(t);
                    var idade = CredentialAge.Of(t);
                    return new
                    {
                        id = t.Id,
                        nome = t.Name,
                        saude = estado.Health.ToString().ToLowerInvariant(),
                        motivo = estado.Reason,
                        detalhe = estado.Detail,
                        quando = estado.When == DateTime.MinValue ? null : estado.When.ToString("o"),
                        credencial = idade is null ? null : new
                        {
                            referencia = idade.Referencia.ToString("o"),
                            origem = idade.OrigemServidor ? "servidor" : "local",
                            dias_restantes = idade.DiasRestantes,
                            vencida = idade.Vencida,
                            em_aviso = idade.EmAviso
                        },
                        aviso = CredentialAge.Aviso(t)
                    };
                }).ToList();

                output.AppendLine(Json(new { ok = true, ferramentas = itens }, true));
                Write(output.ToString());
                return 0;
            }

            case "--vsc-servers":
            {
                // VSC-001: prova o texto do editor de servidores sem abrir a interface. O texto vem
                // como argumento ou pelo STDIN (STDIN evita escapar quebra de linha no shell).
                // Devolve os itens normalizados e TODAS as linhas com problema — o mesmo parser que
                // o botão "Salvar servidores" usa.
                var texto = args.ElementAtOrDefault(1) ?? "";
                if (texto.Length == 0 && !Console.IsInputRedirected)
                    return Fail(output, "informe o texto: AnalistaHub.exe --vsc-servers \"<uma linha por servidor>\" " +
                                        "(ou mande o texto pelo STDIN)");

                if (texto.Length == 0)
                {
                    try { texto = Console.In.ReadToEnd(); } catch { texto = ""; }
                }

                var (itens, problemas) = VscServersText.Parse(texto);
                output.AppendLine(Json(new
                {
                    ok = problemas.Count == 0,
                    servidores = itens,
                    quantidade = itens.Count,
                    problemas
                }, true));
                Write(output.ToString());
                return problemas.Count == 0 ? 0 : 1;
            }

            case "--sip-probe":
            {
                // VSC-006: a sonda de proxy sem painel — o mesmo OPTIONS do script guiado
                // (userscripts/sip-probe.py), agora na engine do HUB. Read-only: não registra número,
                // não abre chamada. Códigos de saída iguais aos do script: 0 respondeu SIP,
                // 1 silêncio (mas há caminho), 2 DNS/entrada.
                var alvoProxy = args.ElementAtOrDefault(1) ?? "";
                if (alvoProxy.Length == 0 || alvoProxy.StartsWith("--", StringComparison.Ordinal))
                    return Fail(output, "informe o proxy: AnalistaHub.exe --sip-probe <host[:porta]> [--timeout ms]");

                var limiteMs = Math.Clamp(IntArg(args, "--timeout", 2000), 200, 15000);
                var sonda = SipProbe.CheckAsync("proxy", alvoProxy, limiteMs).GetAwaiter().GetResult();

                output.AppendLine(Json(new
                {
                    ok = sonda.State == ProxyState.Ok,
                    endereco = sonda.Address,
                    ip = sonda.Ip,
                    porta = sonda.Port,
                    dns_publico = sonda.ViaPublicDns,
                    estado = sonda.State.ToString().ToLowerInvariant(),
                    status = sonda.StatusLine,
                    codigo = sonda.StatusCode,
                    servidor = sonda.Server,
                    milissegundos = sonda.Ms,
                    detalhe = sonda.Detail,
                    linha = sonda.HeaderText,
                    evidencia = sonda.Configured ? sonda.EvidenceLine : null
                }, true));
                Write(output.ToString());
                return sonda.State == ProxyState.Ok ? 0 : sonda.Ip.Length == 0 ? 2 : 1;
            }

            case "--vsc-scan":
            {
                // VSC-001: diagnóstico sem interface — a MESMA engine que o painel usa. Serve para
                // comparar com o protótipo validado (vsc-recon/vsc_scan.py) e para o analista conferir
                // sem abrir janela nenhuma.
                var numero = args.ElementAtOrDefault(1) ?? "";
                if (numero.Length == 0 || numero.StartsWith("--", StringComparison.Ordinal))
                    return Fail(output, "informe o número: AnalistaHub.exe --vsc-scan <numero> " +
                                        "[--minutes N] [--origem N] [--vsc RÓTULO]");

                var minutos = Math.Clamp(IntArg(args, "--minutes", 15), 1, 24 * 60);
                var origem = StrArg(args, "--origem");
                var alvo = StrArg(args, "--vsc");

                var fleet = VscLog.Fleet();
                if (fleet.Count == 0)
                    return Fail(output,
                        "frota do VSC não configurada.\nPreencha \"vsc-log.vscs\" em " + LocalConfig.FilePath +
                        " ou na página da ferramenta (Configurações → VSC Log Monitor).\n" +
                        "Ex.: \"vsc-log.vscs\": [\"VSC 1|192.0.2.10\", \"VSC 2|192.0.2.11\"]");

                var rota = "manual (--vsc)";
                if (alvo is not null)
                {
                    fleet = fleet.Where(h => h.Label.Contains(alvo, StringComparison.OrdinalIgnoreCase) ||
                                             h.Address == alvo).ToList();
                }
                else
                {
                    // VSC-005: sem --vsc, o aparelho é escolhido pelo DDD do número
                    var escolha = VscLog.RouteByDdd(numero, fleet);
                    fleet = escolha.Hosts;
                    rota = escolha.Note;
                }
                if (fleet.Count == 0) return Fail(output, $"nenhum VSC da frota casa com «{alvo}»");

                var started = System.Diagnostics.Stopwatch.StartNew();
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(180));

                // VSC-006: a sonda do proxy sai junto da leitura do log (UDP, 1,5 s de teto por
                // aparelho) — mesmo comportamento do painel, para o JSON e a tela contarem a mesma história.
                var proxyTask = Task.WhenAll(fleet.Select(h => SipProbe.CheckAsync(h.Label, h.Proxy, 1500)));

                var scans = Task.WhenAll(fleet.Select(h => VscLog.ScanAsync(h, numero, origem, minutos, cts.Token)))
                                .GetAwaiter().GetResult();
                var proxyChecks = proxyTask.GetAwaiter().GetResult();
                started.Stop();

                string? ProxyLineOf(string vscLabel) =>
                    proxyChecks.FirstOrDefault(p => p.Configured &&
                        string.Equals(p.Label, vscLabel, StringComparison.OrdinalIgnoreCase))?.EvidenceLine;

                var vscs = scans.Select(r => new
                {
                    vsc = r.Host.Label,
                    host = r.Host.Address + ":" + r.Host.Port,
                    ok = r.Ok,
                    erro = r.Error,
                    arquivo = r.LogFile,
                    relogio = VscLog.HumanOffset(r.ClockOffsetSeconds),
                    offset_s = Math.Round(r.ClockOffsetSeconds, 1),
                    janela_truncada = r.WindowTruncated,
                    comeca_em = r.FirstLineWhen,
                    minutos = r.MinutesUsed,
                    minutos_pedidos = r.MinutesRequested,
                    teto_do_aparelho = r.Host.EffectiveCap,
                    janela_limitada = r.Capped,
                    linhas = r.Lines,
                    proxy = proxyChecks.FirstOrDefault(p =>
                        string.Equals(p.Label, r.Host.Label, StringComparison.OrdinalIgnoreCase)) is { } pc
                        ? new
                        {
                            endereco = pc.Address,
                            configurado = pc.Configured,
                            estado = pc.State.ToString().ToLowerInvariant(),
                            status = pc.StatusLine,
                            servidor = pc.Server,
                            ms = pc.Ms,
                            detalhe = pc.Detail
                        }
                        : null,
                    sessoes = r.Sessions.Select(s => VscSessionJson(s, ProxyLineOf(r.Host.Label))).ToList()
                }).ToList();

                output.AppendLine(Json(new
                {
                    ok = scans.Any(s => s.Ok),
                    rota,
                    numero,
                    origem,
                    termos = VscLog.Terms(numero, origem),
                    minutos,
                    frota = fleet.Select(h => $"{h.Label}|{h.Address}:{h.Port}" +
                                              (h.HasProxy ? "|proxy " + h.Proxy : "")),
                    proxies = proxyChecks.Select(p => new
                    {
                        vsc = p.Label,
                        endereco = p.Address,
                        configurado = p.Configured,
                        estado = p.State.ToString().ToLowerInvariant(),
                        linha = p.HeaderText,
                        evidencia = p.Configured ? p.EvidenceLine : null
                    }),
                    vscs,
                    milissegundos = Math.Round(started.Elapsed.TotalMilliseconds, 0)
                }, true));
                break;
            }

            case "--sor-assoc":
            {
                // OTDR-006: diagnóstico/registro do leitor de .sor (mesma porta do toggle da tela)
                var acao = args.Length > 1 ? (args[1] ?? "status").Trim().ToLowerInvariant() : "status";
                if (acao == "registrar") FileAssociation.Registrar();
                else if (acao == "remover") FileAssociation.Remover();
                output.AppendLine(Json(new
                {
                    ok = true,
                    progid = FileAssociation.ProgId,
                    candidato = FileAssociation.CandidatoRegistrado,
                    padrao = FileAssociation.EhPadrao,
                    acao
                }));
                break;
            }

            case "--otdr-scan":
            {
                // OTDR-001: a MESMA engine do painel, sem interface. --bruto mostra a hora como o OTDR
                // gravou (sem converter de UTC), igual à opção "Como gravada no OTDR" da janela.
                var caminhos = args.Skip(1).Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();
                if (caminhos.Count == 0)
                    return Fail(output, "informe arquivos ou pastas: AnalistaHub.exe --otdr-scan <arquivo|pasta>... [--bruto]");
                var utc = !args.Contains("--bruto");
                var arquivos = OtdrSor.ExpandPaths(caminhos);
                var curvas = new List<object>();
                var falhas = new List<object>();
                foreach (var f in arquivos)
                {
                    try
                    {
                        foreach (var t in OtdrSor.ReadFile(f))
                            curvas.Add(new
                            {
                                arquivo = t.Path,
                                curva = t.IndexInFile,
                                parametros = OtdrSor.Columns
                                    .Select(c => new { c.Key, v = OtdrSor.Value(t, c.Key, utc) })
                                    .Where(x => x.v.Length > 0)
                                    .ToDictionary(x => x.Key, x => x.v),
                                eventos = t.Events.Select(e => new
                                {
                                    n = e.Number,
                                    tipo = e.Kind,
                                    codigo = e.Code,
                                    km = Math.Round(e.DistanceKm, 4),
                                    perda_db = e.LossDb,
                                    reflexao_db = e.ReflectanceDb,
                                    db_km = e.SlopeDbKm,
                                    comentario = e.Comment
                                }),
                                pontos = t.Points.Length,
                                blocos = t.Blocks.Select(b => b.Name),
                                avisos = t.Warnings
                            });
                    }
                    catch (Exception ex) { falhas.Add(new { arquivo = f, erro = ex.Message }); }
                }
                output.AppendLine(Json(new
                {
                    ok = curvas.Count > 0,
                    hora = utc ? "local (DTS em UTC)" : "como gravada no OTDR",
                    arquivos = arquivos.Count,
                    curvas,
                    falhas
                }, true));
                Write(output.ToString());
                return curvas.Count > 0 ? 0 : 1;
            }

            case "--list-tools":
            {
                var tools = catalog.Tools.Select(t => new
                {
                    id = t.Id,
                    nome = t.Name,
                    icone = t.Icon,
                    tipo = t.IsPanel ? "panel" : t.IsDataset ? "dataset" : "script",
                    estado = t.IsBroken ? "com problema: " + t.LoadError : "ok",
                    script = t.OpensPanel ? null : t.ExpandedScript,
                    script_existe = t.OpensPanel ? (bool?)null : t.ScriptExists,
                    base_local = t.IsDataset ? t.ExpandedDataset : null,
                    base_existe = t.IsDataset ? t.DatasetExists : (bool?)null,
                    entradas = t.Inputs.Select(i => new { chave = i.Key, rotulo = i.Label, tipo = i.Type, usa_clipboard = i.EmptyUsesClipboard }),
                    saida_padrao = t.Output.Default,
                    credenciais = t.Credentials is null ? null : new
                    {
                        completo = Probes.CheckCredentials(t).Complete,
                        campos = t.Credentials.Fields.Select(f => f.Label)
                    },
                    servico = t.Network is null ? null : $"{t.Network.Host}:{t.Network.Port}"
                }).ToList();
                output.AppendLine(Json(new { ok = true, pasta_usuario = SettingsService.Current.ToolsFolder, ferramentas = tools },
                    writeIndented: true));
                break;
            }

            case "--probe":
            {
                var tool = catalog.Find(args.ElementAtOrDefault(1) ?? "");
                if (tool is null) return Fail(output, "ferramenta não encontrada");
                bool? service = null;
                if (tool.Network is not null)
                    service = Probes.CheckTcpAsync(tool.Network.Host, tool.Network.Port, 3000).GetAwaiter().GetResult();
                object? cred = null;
                if (tool.Credentials is not null && tool.Credentials.Fields.Count > 0)
                {
                    var state = Probes.CheckCredentials(tool);
                    cred = new { completo = state.Complete, faltando = state.Missing };
                }
                output.AppendLine(Json(new { ok = true, ferramenta = tool.Id, servico_responde = service, credenciais = cred }, true));
                break;
            }

            case "--test":
            {
                var tool = catalog.Find(args.ElementAtOrDefault(1) ?? "");
                if (tool is null) return Fail(output, "ferramenta não encontrada");
                var value = args.ElementAtOrDefault(2) ?? "";

                // ferramenta de painel próprio: a consulta equivalente sem interface é o --vsc-scan
                if (tool.IsPanel)
                    return Fail(output,
                        $"«{tool.Id}» abre painel próprio — sem interface, use:" +
                        (string.Equals(tool.Id, Views.ToolPanels.OtdrToolId, StringComparison.OrdinalIgnoreCase)
                            ? "\n  AnalistaHub.exe --otdr-scan <arquivo|pasta>... [--bruto]"
                            : "\n  AnalistaHub.exe --vsc-scan <numero> [--minutes N] [--vsc RÓTULO]"));

                // ferramenta de base local: consulta em memória, sem processo nem rede
                if (tool.IsDataset)
                {
                    var started = System.Diagnostics.Stopwatch.StartNew();
                    var sse = SseCatalog.Current;
                    var matches = sse.Search(value);
                    started.Stop();

                    var top = matches.FirstOrDefault();
                    var formatted = top is null ? "" : SseCatalog.Format(top);
                    output.AppendLine(Json(new
                    {
                        ok = sse.Loaded && matches.Count > 0,
                        ferramenta = tool.Id,
                        tipo = "dataset",
                        base_local = sse.DataPath,
                        rede_interna = sse.RedeResumo,
                        rede_caminho = sse.RedeLocalPath,
                        rede_origem = sse.RedeLocalOrigem,
                        rede_aviso = sse.RedeAviso,
                        rede_candidatos = sse.RedeOrigens.Select(o => new { origem = o.Origem, caminho = o.Caminho, status = o.Status, motivo = o.Motivo }),
                        cidades_na_base = sse.Cities.Count,
                        cidades_com_nm = sse.TotalWithAccess,
                        linhas = sse.TotalLines,
                        gerado_em = sse.Generated,
                        entrada = value,
                        encontrados = matches.Count,
                        resultados = matches.Take(20).Select(c => new
                        {
                            cidade = c.Name,
                            uf = c.Uf,
                            sigla_anatel = c.Sigla,
                            acesso = c.HasAccess,
                            origem = c.Origin,
                            redes = c.Rows.Select(r => new { nm = r.Nm, olt = r.Olt, vpn = r.Vpn })
                        }),
                        valor = formatted,
                        milissegundos = Math.Round(started.Elapsed.TotalMilliseconds, 3),
                        erro = sse.Error
                    }, true));

                    if (top is not null && args.Contains("--copy"))
                    {
                        ClipboardService.SetText(formatted);
                        HistoryStore.Append(new HistoryEntry(DateTime.Now, tool.Id, tool.Name,
                            top.Name + " (" + top.Uf + ")", true, started.Elapsed.TotalSeconds, formatted));
                    }

                    Write(output.ToString());
                    return sse.Loaded && top is not null ? 0 : 1;
                }

                var inputs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var first = tool.Inputs.FirstOrDefault();
                if (first is not null && !string.IsNullOrWhiteSpace(value)) inputs[first.Key] = value;

                var result = ToolRunner.RunAsync(tool, inputs, CancellationToken.None).GetAwaiter().GetResult();
                output.AppendLine(Json(new
                {
                    ok = result.Ok,
                    ferramenta = tool.Id,
                    entrada = value,
                    valor = result.Value,
                    detalhe = result.Detail,
                    segundos = Math.Round(result.Elapsed.TotalSeconds, 2),
                    exit = result.ExitCode
                }, true));

                if (result.Ok)
                {
                    ClipboardService.SetText(result.Value);
                    HistoryStore.Append(new HistoryEntry(DateTime.Now, tool.Id, tool.Name, value, true,
                        result.Elapsed.TotalSeconds, result.Value));
                }
                else
                {
                    HistoryStore.Append(new HistoryEntry(DateTime.Now, tool.Id, tool.Name, value, false,
                        result.Elapsed.TotalSeconds, result.Detail));
                }

                Write(output.ToString());
                return result.Ok ? 0 : 1;
            }

            case "--ping":
            {
                // NET-001: prova real de ICMP pela MESMA sessão da HUD (sem processo ping.exe).
                // Task.Run pelo mesmo motivo do --check-update: o CLI roda no thread do WinUI.
                var alvo = args.ElementAtOrDefault(1) ?? "";
                var count = Math.Clamp(IntArg(args, "--count", 1), 1, PingSession.MaxProbes);
                var timeout = Math.Clamp(IntArg(args, "--timeout", SettingsService.Current.PingTimeoutMs), 200, 5000);
                var sessao = new PingSession(timeout);

                var amostras = Task.Run(async () =>
                {
                    var lista = new List<object>();
                    for (var i = 0; i < count; i++)
                    {
                        var a = await sessao.ProbeAsync(alvo).ConfigureAwait(false);
                        lista.Add(new
                        {
                            endereco = a.Address,
                            estado = a.Outcome.ToString().ToLowerInvariant(),
                            latencia_ms = a.RoundtripMs,
                            texto = a.Text
                        });
                        if (!a.Reachable) break;
                        if (i + 1 < count) await Task.Delay(200).ConfigureAwait(false);
                    }
                    return lista;
                }).GetAwaiter().GetResult();

                var alcancou = sessao.Recent.LastOrDefault()?.Reachable == true;
                output.AppendLine(Json(new
                {
                    ok = alcancou,
                    alvo = alvo.Trim(),
                    timeout_ms = sessao.TimeoutMs,
                    disparos = sessao.Used,
                    trava = PingSession.MaxProbes,
                    amostras
                }, true));
                Write(output.ToString());
                return alcancou ? 0 : 1;
            }

            case "--ping-sim":
            {
                // Prova o que não depende da rede: debounce, cancelamento por edição e trava de 100.
                var debounce = Math.Clamp(IntArg(args, "--debounce", SettingsService.Current.PingDebounceMs), 0, 5000);
                var sim = Task.Run(() => PingSimulation.RunAsync(debounce)).GetAwaiter().GetResult();
                output.AppendLine(Json(sim, true));
                Write(output.ToString());
                return sim.Ok ? 0 : 1;
            }

            case "--check-update":
            {
                // Task.Run: o modo CLI roda no thread do WinUI, que tem SynchronizationContext —
                // esperar um async direto nele trava (deadlock). Fora do contexto, não.
                var result = Task.Run(() => UpdateService.CheckAsync()).GetAwaiter().GetResult();
                UpdateService.LastCheck = result;
                SettingsService.Current.LastUpdateCheckUtc = result.CheckedAtUtc.ToString("o");
                SettingsService.Save();

                var canalEscolhido = UpdateService.EffectiveBranch();
                output.AppendLine(Json(new
                {
                    ok = result.Ok,
                    instalada = result.CurrentVersion,
                    ultima = result.LatestVersion,
                    atualizacao = result.HasUpdate,
                    rebaixamento = result.Downgrade,
                    sha256 = result.Asset?.Sha256,
                    url = result.Asset?.Url,
                    tamanho = result.Asset?.Size,
                    notas = result.Notes,
                    mensagem = UpdateService.Describe(result),
                    canal = result.Channel ?? UpdateService.FeedUrl,
                    canal_manifesto = result.ChannelFeed,
                    canal_selecionado = canalEscolhido.Name,
                    canal_origem = canalEscolhido.Source,
                    erro = result.Error
                }, true));
                Write(output.ToString());
                return result.Ok ? 0 : 1;
            }

            case "--update-channels":
            {
                // UPD-002/UPD-004: canal efetivo, de onde ele veio e a URL de cada provedor — sem rede.
                var canal = UpdateService.EffectiveBranch();
                output.AppendLine(Json(new
                {
                    canal = canal.Name,
                    origem = canal.Source,
                    valor_recusado = canal.Recusado,
                    escolha_na_tela = SettingsService.Current.UpdateBranch,
                    config_local = LocalConfig.FilePath,
                    canais = UpdateService.Channels()
                        .Select(c => new { canal = c.Name, provedor = c.Provider, manifesto = c.FeedUrl })
                        .ToList()
                }, true));
                Write(output.ToString());
                return 0;
            }

            case "--set-channel":
            {
                // Mesma decisão da tela, sem interface: grava settings.json + config.local.json (UPD-004).
                var pedido = args.Length > 1 ? args[1] : "";
                if (!UpdateService.TrySetChannel(pedido, out var canal, out var erro)) return Fail(output, erro);

                var efetivo = UpdateService.EffectiveBranch();
                output.AppendLine(Json(new
                {
                    ok = true,
                    canal,
                    origem = efetivo.Source,
                    pendente_descartado = SettingsService.Current.PendingUpdateVersion.Length == 0,
                    canais = UpdateService.Channels()
                        .Select(c => new { canal = c.Name, provedor = c.Provider, manifesto = c.FeedUrl })
                        .ToList()
                }, true));
                Write(output.ToString());
                return 0;
            }

            case "--download-update":
            {
                var check = Task.Run(() => UpdateService.CheckAsync()).GetAwaiter().GetResult();
                if (!check.HasUpdate) return Fail(output, UpdateService.Describe(check));

                var destino = "";
                try
                {
                    destino = Task.Run(() => UpdateService.DownloadAsync(check)).GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    return Fail(output, ex.Message);
                }

                output.AppendLine(Json(new
                {
                    ok = true,
                    versao = check.LatestVersion,
                    payload = destino,
                    pendente = SettingsService.Current.PendingUpdateVersion
                }, true));
                Write(output.ToString());
                return 0;
            }

            case "--update-flow":
            {
                // UPD-006: prova o fluxo inteiro como a tela faz — consulta → download → conferência →
                // "pronto" → instalação automática. Rodando da pasta de build a instalação é recusada
                // de propósito ("não se aplica rodando de pasta de build"), então este diagnóstico
                // mostra a instalação automática ser disparada sem trocar a pasta do programa.
                var estagios = new List<string>();
                void Coletar(UpdateState s)
                {
                    var nome = s.Stage.ToString().ToLowerInvariant();
                    if (estagios.Count == 0 || estagios[^1] != nome) estagios.Add(nome);
                }

                UpdateFlow.Changed += Coletar;
                try
                {
                    var final = Task.Run(() => UpdateFlow.StartAsync()).GetAwaiter().GetResult();
                    output.AppendLine(Json(new
                    {
                        estagio = final.Stage.ToString().ToLowerInvariant(),
                        estagios,
                        mensagem = final.Message,
                        versao = final.Version,
                        canal = final.Channel,
                        instantaneo = UpdateService.InstallDir,
                        pasta_de_build = UpdateService.InstallDir.Contains(@"\bin\Debug\", StringComparison.OrdinalIgnoreCase) ||
                                         UpdateService.InstallDir.Contains(@"\bin\Release\", StringComparison.OrdinalIgnoreCase)
                    }, true));
                    Write(output.ToString());
                    return final.Stage == UpdateStage.Failed ? 1 : 0;
                }
                finally { UpdateFlow.Changed -= Coletar; }
            }

            case "--apply-update":
            {
                var dir = UpdateService.PendingPayloadDir();
                if (dir is null) return Fail(output, "nenhum pacote baixado esperando reinício");

                if (!UpdateService.ApplyAndRestart(dir, out var erro)) return Fail(output, erro);

                output.AppendLine(Json(new { ok = true, aplicar = dir, pasta = UpdateService.InstallDir }, true));
                Write(output.ToString());
                Environment.Exit(0);
                return 0;
            }

            case "--update-script":
            {
                // UPD-013 (diagnóstico/teste): imprime o apply-update.cmd que seria agendado, sem
                // agendar nada. É o que deixa o script de troca testável fora da pasta de produção.
                var payload = args.ElementAtOrDefault(1) ?? "";
                var install = args.ElementAtOrDefault(2) ?? "";
                if (payload.Length == 0 || install.Length == 0)
                    return Fail(output, "uso: --update-script <pasta_do_payload> <pasta_de_instalacao>");
                output.Append(UpdateService.ScriptForDiagnostico(payload, install));
                Write(output.ToString());
                return 0;
            }

        }

        Write(output.ToString());
        return 0;
    }

    private static int Fail(StringBuilder output, string message)
    {
        output.AppendLine(Json(new { ok = false, erro = message }));
        Write(output.ToString());
        return 1;
    }

    private static void Write(string text)
    {
        try { Console.Out.Write(text); Console.Out.Flush(); } catch { }
        try
        {
            AppPaths.Ensure();
            File.WriteAllText(Path.Combine(AppPaths.DataDir, "cli-last.json"), text);
        }
        catch { }
    }

    private static int IntArg(string[] args, string name, int fallback)
    {
        var idx = Array.IndexOf(args, name);
        if (idx < 0 || idx + 1 >= args.Length) return fallback;
        return int.TryParse(args[idx + 1], out var value) ? value : fallback;
    }

    /// <summary>Valor de um argumento nomeado (<c>--origem 5511…</c>); null quando ausente.</summary>
    private static string? StrArg(string[] args, string name)
    {
        var idx = Array.IndexOf(args, name);
        if (idx < 0 || idx + 1 >= args.Length) return null;
        var value = args[idx + 1];
        return value.StartsWith("--", StringComparison.Ordinal) ? null : value;
    }

    /// <summary>Uma sessão do VSC no formato que o --vsc-scan imprime e o painel desenha.</summary>
    private static object VscSessionJson(VscLog.Session s, string? proxyLine = null)
    {
        var (verdict, tone) = s.Verdict();
        var (routes, db, portValue, portReturn) = s.Info();
        var media = s.Media();
        var cdr = s.Cdr();
        var fromTo = s.FromTo();
        var cause = s.Cause().Code;

        return new
        {
            id = s.Id,
            tipo = s.Kind,
            inicio = s.Start,
            linhas = s.Records.Count,
            origem = fromTo?.OriginNumber,
            origem_ip = fromTo?.OriginIp,
            pedido = fromTo?.Requested,
            rotas_tabela = routes,
            portabilidade_db = db,
            portabilidade_valor = portValue,
            portabilidade_retorno = portReturn,
            rotas = s.Attempts().Select(a => new
            {
                uri = a.Uri,
                destinos = a.Destinations,
                codigo = a.Final,
                causa = a.Final.HasValue && a.Final == cause && cause != 200
            }),
            midia = media.Ports is null
                ? null
                : new { portas = media.Ports, eventos = media.Events, relay = media.Relay },
            cdr = cdr is null
                ? null
                : new
                {
                    id = cdr.Value.Id,
                    duracao_s = cdr.Value.Duration,
                    disconnect = cdr.Value.Disconnect,
                    texto = cdr.Value.Text
                },
            veredito = verdict,
            tom = tone,
            evidencia = VscLog.Evidence(s, proxyLine)
        };
    }

    /// <summary>
    /// Regra R12 (docs/REGRAS-DE-FERRAMENTA.md): descrição = frase curta do que a ferramenta faz.
    /// Sem contagem, data, "agora:", separadores de metadado ou quebra de linha.
    /// </summary>
    private static string? DescriptionProblem(string desc)
    {
        if (string.IsNullOrWhiteSpace(desc)) return "vazia (descreva o que a ferramenta faz em uma frase)";
        if (desc.Length > 140) return $"longa demais ({desc.Length} caracteres; máximo 140)";
        if (desc.Contains('\n') || desc.Contains('\r')) return "com quebra de linha";
        if (desc.Contains('•') || desc.Contains('·') || desc.Contains(" | "))
            return "com separador de metadado (•, ·, |) — deixe só a frase";
        if (System.Text.RegularExpressions.Regex.IsMatch(desc, @"(?i)\b(agora|fonte|base de|gerado em|atualizado em)\s*:"))
            return "com rótulo de metadado (\"agora:\", \"fonte:\"…)";
        if (System.Text.RegularExpressions.Regex.IsMatch(desc, @"\d{4}-\d{2}-\d{2}"))
            return "com data — data/base é estado, não descrição";
        if (System.Text.RegularExpressions.Regex.IsMatch(desc, @"(?i)\d+\s+(cidades|com\s+nm|ferramentas?|itens?|registros?)"))
            return "com contagem de itens — isso é estado, não descrição";
        return null;
    }

    /// <summary>
    /// O manifesto declara essa chave no JSON? Usado pelo gate para o que saiu do produto (CFG-002:
    /// `trigger`) — chave desconhecida não estoura o carregamento, então sem esta checagem o resíduo
    /// passaria batido para sempre.
    /// </summary>
    private static bool ManifestoDeclara(string chave, string path)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            return doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object &&
                   doc.RootElement.EnumerateObject().Any(p =>
                       string.Equals(p.Name, chave, StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; }
    }

    private static string Json(object value, bool writeIndented = false) =>
        System.Text.Json.JsonSerializer.Serialize(value, new System.Text.Json.JsonSerializerOptions { WriteIndented = writeIndented });
}
