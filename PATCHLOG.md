# Patch log — Analista Hub

> Formato: o resumo conta o que mudou para quem usa; o detalhamento fica separado por
> **Adicionados**, **Corrigido** e **Removidos**. Cada item diz como foi verificado.

## 2.5.6-beta.3 — 18/12/2026

**Resumo.** Ferramenta nova **Curvas OTDR** (`otdr`, `kind: "panel"`, OTDR-001/002), no mesmo molde
do VSC Log Monitor: janela própria que lê curvas `.sor` (Bellcore 1.0/2.0) e contêineres `.msor`
sem o STV. Uma linha por curva com as colunas que o analista escolher, traço sobreposto (até 6),
tabela de eventos, parâmetros, avisos e escolha de fuso (UTC × como gravada). Não executa script,
não usa rede e não altera arquivo.

### Adicionados

- **`tools/otdr.json`** — manifesto (`kind: "panel"`, ícone `material:timeline`, categoria `Fibra`).
- **`Services/OtdrSor.cs`** — engine: blocos `Map`, `GenParams`, `SupParams`, `FxdParams`,
  `KeyEvents`, `DataPts`, `Cksum`; catálogo de colunas; leitura em três passos (Map no início, outros
  `Map\0` no arquivo, reserva por `FxdParams`); bloco truncado vira aviso, não erro.
- **`Views/OtdrWindow.xaml(.cs)`** — janela + `OtdrController`: tabela ordenável (clique no título,
  ocultar coluna com o botão direito), filtro em todas as colunas visíveis, `Colunas` (com **Todas** e
  **Restaurar padrão**), abas **Eventos**, **Parâmetros** e **Avisos**, cópia da tabela/da aba, arrastar
  arquivos ou pastas, **Hora** (`Hora local (arquivo em UTC)` × `Como gravada no OTDR`).
- **`ToolPanels.cs`** — `OtdrToolId`, abertura por `ToolPanels.Open` (busca rápida, card, atalho).
- **`SettingsService.cs`** — `OtdrColumns`, `OtdrClockUtc`, `OtdrLastFolder`.
- **`--otdr-scan <arquivo|pasta> [--bruto]`** — mesma engine sem interface, JSON com parâmetros,
  eventos, pontos e avisos; `--test otdr` aponta para ele.
- **`--otdr-panel` / `--otdr <caminhos>`** — flags de estado para a instância de teste (`ANALISTAHUB_TESTE=1`),
  sem clique e sem roubar foco.
- **`docs/FERRAMENTA-OTDR.md`** — estudo do STV, formato, colunas, limites e como verificar.

### Corrigido (sobre o pacote recebido)

- Campo **HORA** cortava o texto da opção (`Hora local (arquivo em UTC` → `…UTC)`): largura 196 → 236 DIP.
- O rótulo **dB** do eixo Y encostava no primeiro valor da grade; foi para o canto superior direito do
  gráfico.
- **Checksum 0x0000**: alguns OTDRs (curva real FOCO7000-T43F) gravam zero quando não calculam o CRC;
  a coluna chamava isso de "não confere". Agora mostra **não gravado pelo OTDR**; "confere/não confere"
  vale para valor gravado.
- **`PatchNotes.Secao` estourava `NullReferenceException`** quando a versão instalada não tinha seção
  no changelog (`FirstOrDefault` devolvendo a tupla padrão). Com o beta 2.5.5-beta.1 o aviso "O que
  mudou" morreu no 1º start (log 15:04:38) porque o número instalado é `2.5.5` e o cabeçalho é
  `2.5.5-beta.1`. Agora a comparação ignora o sufixo de pré-release e, sem seção, cai na mais nova.

### Verificação (16/12/2026)

```
dotnet build src\AnalistaHub\AnalistaHub.csproj -c Debug          # 0 erros
AnalistaHub.exe --check-tools                                     # ok, 5 ferramentas, 0 problemas
AnalistaHub.exe --otdr-scan "JNE_NID RX.sor"                      # 9 eventos, 49,944 km, 24,149 dB, 1625 nm
python build\capturar-teste.py "Analista Hub — Curvas OTDR (teste)" evidence\otdr-panel\panel2.png 3500 -- --otdr <pasta>
```

Curva real FOCO7000-T43F (v2, rev 200, 1625 nm): 3 curvas + 1 arquivo quebrado → 869 cores na
captura, aviso "1 sem leitura (ver Avisos)", 8 eventos marcados no traço, fim de fibra em 49,9436 km.

### Pendente (declarado, ver §8 do docs)

- Conferir com o STV: hora (UTC × gravada), comprimento/distância dos eventos e checksum por modelo.
- `.msor` real (contêiner JDSU); hoje só sintético.

### Segunda parte do lote — 18/12/2026 (pedidos do patch de 18/12)

**Resumo.** O `otdr` entrou no uso real e os pedidos do patch de 18/12 foram atendidos: arrasto do
Explorer consertado de verdade, diálogo único de abrir, traço com zoom/cursor, leitor padrão de
`.sor`, checagem rápida de 48 h; `vsc-log` sem os botões "automática"/"todos", com sonda de 5 s,
teto de 2 h na escuta e sem a bolinha do cabeçalho; ponto do VSC no Início somando a frota; menu
lateral reordenável pela alça.

### Corrigido

- **OTDR-001 / VSC-003 — título e ícone da janela do SO.** As janelas passam a se chamar **`Curvas
  OTDR`** e **`VSC Log Monitor`** (sem o prefixo "Analista Hub —"), com o ícone do HUB em barra de
  título, Alt+Tab e barra de tarefas. `UiKit.ApplyWindowIdentity` (um lugar só para as duas); o
  sufixo ` (teste)` continua em `ANALISTAHUB_TESTE=1`. Cabeçalho interno das janelas não mudou
  (VSC-002 preservado). Prova: `win-identity-check.py` → `WM_GETICON big/small != 0`,
  `evidence/2.5.5-beta-1/otdr001-titulo.png` e `vsc003-titulo.png`.
- **OTDR-002 — arrastar arquivo do Explorer não fazia nada.** Causa raiz no log de 16/12 e 18/12:
  `UNHANDLED: COMException 0x80040064 (DV_E_FORMATETC)` em
  `DataPackageView.GetStorageItemsAsync` (o `Drop` do WinUI). Correção: `Services/FileDrop.cs`
  registra um **`IDropTarget` OLE** na janela **e nos filhos do WinUI** (bridge/input site) e lê
  `CF_HDROP` com `DragQueryFile`; `WM_DROPFILES` (`DragAcceptFiles`) ficou como reserva; o
  `RootGrid` perdeu o `AllowDrop`. `DragEnter/DragOver` respondem `DROPEFFECT_COPY` (cursor de
  cópia) e o arrasto destaca a área (`DropHint`, "Solte para abrir as curvas"). Provas: flag
  `--otdr-drop` (`FileDrop: 1 caminho(s) … por WM_DROPFILES` → `Otdr: 1 arquivo(s), 1 curva(s)`) e
  arrasto real do dono ("cursor de cópia + destaque OK dentro da janela");
  `evidence/2.5.5-beta-1/otdr002-drop-uia.txt`.
- **OTDR-003 — um botão só para abrir.** `SplitButton` **Abrir…** (ação = arquivos `.sor`/`.msor`;
  seta = **Escolher pasta…**). O WinRT não tem seletor misto arquivo+pasta — decisão registrada.
- **OTDR-004 / OTDR-005 — topo da janela limpo.** Saíram a descrição fixa e o indicador de estado
  (`StateDot`/`StatusText`). O que precisa ficar visível mora na linha da tabela, na aba **Avisos** e
  no texto do estado vazio; o resto vai para o log (`RegistrarAviso`).
- **OTDR-007 — traço com zoom e cursor.** Título "TRAÇO" removido; roda do mouse aproxima/afasta
  (fator 1,25× por clique, limites 1×…20×, ancorado no km sob o cursor), pan com o botão do meio,
  teclado `+`/`-`/`Home`; linha pontilhada vertical no X do mouse e **um círculo de 4 px por curva**
  selecionada, na cor de destaque do Windows (`AccentTheme.CorDoSistema`, ajustada por contraste AA
  quando preciso — UI-006), só dentro do gráfico e com curva selecionada, somindo ao sair. O traço
  só redesenha a faixa visível. Confirmado pelo dono em tela.
- **VSC-004 / VSC-008 — seleção de servidor.** Saíram os chips `automática` e `todos`; o clique num
  chip de servidor agora é **toggle** (dá para forçar vários) e, sem chip marcado, a escolha volta ao
  **DDD** (`RouteByDdd`). **Escutar** mira só o servidor do DDD do número. Estado de comunicação dos
  servidores renovado **a cada 5 s** com o painel aberto (HTTP `StateAsync`, timeout 3 s, uma rodada
  por vez, log só na mudança de estado) — exceção registrada ao "sem polling recorrente" do UI-006.
- **VSC-005 — teto de 2 h na escuta.** Sessão de "Escutar" encerra sozinha ao completar
  `VscListenMaxHours` (padrão 2 h; 0 desliga), com aviso `Escuta encerrada — Limite de N h atingido`
  e registro `VscLog: escuta encerrada pelo teto de N h`; ligar de novo começa outra sessão. Prova
  com teto de 0,0003 h no perfil de teste: `escuta encerrada pelo teto` 2 s depois do início.
- **VSC-009 — textos de rotas.** Saíram `ROTAS TENTADAS (NA ORDEM)` e o contador `N rotas na
  tabela` (tela e evidência copiada); fica a portabilidade e o nº de linhas de log.
- **VSC-007 — bolinha cinza do cabeçalho.** Era a `LiveDot` abaixo do X; removida. A escuta continua
  indicada no texto de estado e no Toggle aceso. `evidence/2.5.5-beta-1/vsc007-sem-bolinha.png`.
- **HOME-004 — ponto do `vsc-log` no Início.** Agrega a frota: **verde** todos responderam,
  **laranja** (`ToolHealth.Partial`, mesmo token do estado parcial) algum não respondeu, **vermelho**
  nenhum (com um servidor só, vermelho), **cinza "Sem config"** com a frota vazia; desativada no menu
  lateral vale `OFF > config incompleta > OK` (CFG-008). A mesma sonda alimenta o painel (5 s) e o
  card (60 s com o Início aberto, só com a página aberta); `VscLog.PublicarDisponibilidade` repinta o
  card na hora.
- **HOME-003 — reordenar ferramentas.** Alça `⋮⋮` no item do menu lateral (decisão do dono);
  arrastar reordena, Início e Configurações ficam fixos nas pontas, ferramenta OFF mantém posição e
  pode ser arrastada. Ordem em `config.local.json` → `hub.tools.ordem` (IDs separados por `;`), sem
  alternativa por teclado (decisão registrada). A busca rápida usa a ordem gravada como desempate e
  na consulta vazia. Prova: ordem `otdr;vsc-log;mac-vendor;mkt-serial;consulta-sse` refletida no menu
  (UIA).
- **OTDR-006 — leitor padrão de `.sor`.** `Services/FileAssociation.cs`: candidato em HKCU
  (`Software\Classes\.sor\OpenWithProgids`, ProgId `AnalistaHub.sor` com
  `shell\open\command = "<pasta>\AnalistaHub.exe" "%1"`, `Applications\AnalistaHub.exe`), reescrito a
  cada abertura do HUB (o update troca a pasta — UPD-013) e **nunca** em modo de teste; botão
  **Tornar padrão no Windows…** chama `IApplicationAssociationRegistrationUI::LaunchAdvancedAssociationUI`
  (o Windows 8+ não aceita `UserChoice` por registro; fallback `ms-settings:defaultapps`); banner
  discreto na janela do OTDR com **Ativar** / **Agora não** (silencia só a sessão); toggle na seção
  **Leitor padrão** da página da ferramenta; desinstalador apaga as entradas
  (`AnalistaHub.nsi`). Provas: `--sor-assoc registrar/status/remover` + `reg query`; o
  `remover` apaga ProgId e Applications.
- **OTDR-008 — checagem rápida de 48 h.** Janela `Views/OtdrQuickCheck`: horário do DTS em destaque
  (**verde** ≤ 48 h contra o relógio do computador, **vermelho** acima), nome do arquivo como
  subtítulo, botão **abrir OTDR** sem cor de destaque (exceção explícita ao UI-006), linha "baseado
  no relógio do computador". Abre também por `--otdr-check` e pelo **argumento posicional**
  (`AnalistaHub.exe "<arquivo>.sor"`, o caminho do duplo clique no Explorer). Provas: curva de
  1 h → `verde 18/12/2026 09:27:46`; curva real de 15/12 → `vermelho 15/12/2026 16:00:40`.

### Verificação (18/12/2026)

```
dotnet build src\AnalistaHub\AnalistaHub.csproj -c Debug     # 0 erros
AnalistaHub.exe --check-tools                                # ok, 5 ferramentas
AnalistaHub.exe --sor-assoc registrar|status|remover         # candidato true/false + reg query
AnalistaHub.exe --otdr-check <curve>                         # log: verde/vermelho por curva
powershell -File build\uia-dump.ps1 -Flags '--page','home'    # dot do vsc-log agrega a frota
```

### Não testado / limitações (declarado)

- `OTDR-006`: `Tornar padrão no Windows…` e o duplo clique real no Explorer dependem de confirmação
  do usuário na tela do Windows; o registro e o comando gravados foram conferidos por `reg query`.
- `HOME-004`: o estado laranja ("algum servidor fora") não teve servidor real para simular; a regra
  foi exercitada em vermelho (1 servidor fora) e "Sem config" (frota vazia).
- `VSC-010`: a linha do proxy (`Proxy: OK (SP, 134 ms)`) já é desenhada imediatamente abaixo do
  campo do arquivo em uso desde o VSC-006 (2.5.2) — nada foi movido; conferir em tela com servidor
  respondendo.
- Captura por `PrintWindow` sai branca em monitor 125% com a janela fora da tela (limitação
  conhecida, ver `uia-dump.ps1`); as provas dessa rodada usam UIA + log.

### Corrigido (2.5.6-beta.2 — atualização entre betas do mesmo número)

- **Duas betas do mesmo número eram indistinguíveis.** Até aqui três lugares descartavam o sufixo: o
  CI (manifesto `2.5.5` para a tag `v2.5.5-beta.1`), o `package-release.ps1` (recusava versão com
  sufixo) e o app (`UpdateService.CurrentVersion` lia só `AssemblyVersion`, 3 partes). Com o `2.5.5`
  já instalado e o manifesto em `2.5.5`, `--check-update` respondia "versão mais recente" e a release
  não chegava a ninguém. Agora o sufixo segue do `.csproj` (`Version`) →
  `AssemblyInformationalVersion` → `latest.json` → nome do zip/Setup: dá para manter o mesmo número e
  subir só o beta (`beta.1` → `beta.2`). O `VIProductVersion` do instalador continua 4 números (ganhou
  `${VERSIONNUM}`). `PatchNotes.Secao` casa primeiro o cabeçalho idêntico (com sufixo) e depois o
  número-base. Prova: `--version` do build Debug → `2.5.6-beta.1`; instalada `2.5.6-beta.1` ×
  manifesto `2.5.6-beta.2` → `atualizacao: true`.

### Corrigido (2.5.6-beta.3 — nome da versão com sufixo na tela, na pasta de download e no aviso)

- **`UpdateService.Normalize` descartava o sufixo no rótulo.** A comparação já era SemVer, mas o
  `LatestVersion` publicado na tela (e usado na pasta `update\<versão>` e no arquivo que guarda o
  aviso já mostrado) era normalizado para 3 partes: duas betas do mesmo número apareciam como a
  mesma "2.5.6". Agora `Rotulo` mantém o sufixo (`2.5.6-beta.3`) e `Normalize` ficou só para as
  comparações por número-base. Prova: instalada `2.5.6-beta.2` × manifesto `2.5.6-beta.3` →
  `atualizacao: true`, `ultima: 2.5.6-beta.3`.

## 2.5.4 — 16/12/2026

**Resumo.** Correção da troca de pasta do atualizador (**UPD-013**). Numa instalação em uso a troca
podia falhar no meio e deixar a pasta com metade de cada versão — depois disso todo start morre em
`XamlParseException` (aconteceu com a 2.5.3 em 16/12/2026). Agora o rename atômico da pasta é o
portão: pasta em uso = espera e, persistindo, **aborta intacta**; uma instância que tente abrir
durante a troca é impedida por lock; e o processo que agendou a troca sai na hora, não ~1 min depois.

### Corrigido

- **UPD-013 — troca de pasta destruía a instalação quando o app ressuscitava.** Cadeia observada no
  `apply.log`/`hub.log` de 16/12/2026: o app agendou a troca (pid 9308) e chamou
  `Application.Exit()`, mas o processo ficou **52 s** vivo (o host WinUI segura o exit); o
  `EnsureMainWindow` viu a janela morta e chamou `RelaunchSelf` (**nova instância**, 10:24:39); o
  script só esperava o pid 9308, então seguiu para `move DST BAK` com a pasta travada; o fallback
  fazia `robocopy SRC -> DST` **por cima da pasta viva** e parou em `Acesso negado` (ERRO 32/1224);
  o rollback também não conseguiu apagar/renomear (arquivos travados) e sobrou
  `nao foi possivel reverter; copia antiga em AnalistaHub.old`. A pasta ficou com 74 de 361
  arquivos (dll/exe da 2.5.1 + Assets/xbf da 2.5.3) e o app não abria mais.
  Correções: `BuildApplyScript` tenta `move DST BAK` até 60× (1 s) e, se não passar, `:busy` sai com
  exit 4 **sem tocar na pasta** (o `:copyway` com robocopy por cima da instalação viva foi removido);
  `UpdateService.UpdateEmAndamento()` lê `update\aplicando.lock` (escrito ao agendar, apagado pelo
  script em todos os caminhos, inclusive antes de abrir o app novo, e expira em 15 min) e bloqueia
  `App.OnLaunched` e `EnsureMainWindow` (sem instância nova, sem `RelaunchSelf`); `ExitForUpdate`
  chama `Environment.Exit(0)` 1,5 s depois de `Application.Exit()`.
  Verificado por `build/test-upd013-apply.py` (o script real gerado por `--update-script`, em
  sandbox): invariantes (sem robocopy, lock apagado antes do `start`), **pasta travada → exit 4 e
  destino intacto**, pasta livre → exit 0 e troca feita; e por execução com `aplicando.lock` no
  perfil de teste → o app sai registrando "atualização sendo aplicada — instância nova não abre".
- **Recuperação da instalação do dono** (fora do pacote, registro para quem for repetir): a pasta
  quebrada foi substituída pelo zip oficial da 2.5.3 (sha256 conferido contra o manifesto,
  `d56e70b3…`); `dist\AnalistaHub.broken-20261216` guarda a pasta mista para conferência e
  `dist\AnalistaHub.old` a 2.5.1 anterior.

### Adicionados

- **`--update-script <payload> <instalacao>`** — imprime o `apply-update.cmd` que seria agendado, sem
  agendar nada. É o que deixa o script de troca testável fora da pasta de produção.

### Verificação (16/12/2026)

```
dotnet build src\AnalistaHub\AnalistaHub.csproj -c Debug   # 0 erros
AnalistaHub.exe --version                 # {"ok":true,"version":"2.5.4"}
python build\test-upd013-apply.py         # 15 casos: invariantes, pasta travada, pasta livre
python build\test-upd011-app.py           # retomada com Range + manifesto divergente
python build\test-update-flow.py          # UPD-006 sem regressão
python build\test-canal-update.py         # canais, pré-release, rebaixamento, pacote
```

## 2.5.3 — 16/12/2026

**Resumo.** A `beta` (2.5.0, 2.5.1 e o 2.5.2 que estava no working tree) entra na `main` (2.4.3 e
2.4.4). O canal estável passa a ter o **VSC Log Monitor** (ferramenta `kind: "panel"`) com a **prova de
vida do proxy SIP (VSC-006)**, a **trava de configuração CFG-007**, o **aviso de atualização sem a
legenda (UPD-008)**, **VSC-001/VSC-002** e as correções de segurança do 2.5.0, junto do **acento do
Windows (UI-006)**, **visibilidade por ferramenta (CFG-008)**, **atalho como componente único
(CFG-009)**, **MKT-006**, **popups movíveis (UI-007)** e **markdown no "O que mudou" (UPD-012)** do
2.4.4. As duas linhas já dividiam o mesmo código em três pontos — UPD-006 (backport seletivo na 2.4.3),
UPD-011 e o canal por branch. O número 2.5.3 fica acima de tudo que já foi publicado (2.4.4 na main,
2.5.1 no beta), então as duas branches passam a apontar para o mesmo commit.

### Como os conflitos foram resolvidos

- **`Cli.cs`** — união das flags (`--tool-status`, `--diagnostico`, `--accent`, `--tool-visibility` do
  `main` + `--vsc-scan`, `--vsc-servers`, `--sip-probe`, `--vsc`, `--vsc-live` do `beta`) e dos `case`,
  cada um no seu bloco.
- **`App.xaml.cs`** — mantidos `GerarDiagnosticoAbrindo` (main) **e** `GoToToolConfig` (beta). No atalho
  de ferramenta, a trava de ferramenta desativada (CFG-008) fica **antes** da trava de configuração
  (CFG-007), preservando a precedência OFF > config incompleta > OK.
- **`MainWindow.xaml.cs`** — `_areas.Clear()` (beta) somado ao reset de `_trocarCanal` (main); no campo
  do servidor do inventário, `_areas[...]` (beta) **e** `GravarHost` sem o botão "Salvar" (MKT-006);
  "Comportamento do atalho" agora vale para `!tool.OpensPanel` (cobre painel além de dataset); o bloco
  "Arquivos" mantém `Spacing = 6` e a página ganha o destaque de área do CFG-007; as declarações do
  canal em uso (UPD-004) ficam antes do combo de branch.
- **`UpdateService.cs`** — mantido o download com retomada `Range` e conferência de tamanho (UPD-011) e
  o `IsPreRelease`/`IsAllowedRemote` do beta; `Cmd` (escape de `%`) ficou definido uma única vez.
- **`SettingsService.cs`** — só o comentário do `AutoInstallUpdate` divergia; fica o texto do beta.
- **`AnalistaHub.csproj`** — `<Version>2.5.3</Version>`, com o `Markdig 1.6.0` do 2.4.4; os dois lados
  traziam um número diferente (2.4.5 × 2.5.2).
- **`README.md`** — fica o README curto do 2.4.4; a seção `kind: "panel"` do README antigo do beta foi
  para `Documentacao_Tecnica.md`, onde o 2.4.4 já tinha movido a documentação técnica (junto de
  `--vsc-scan` e `--vsc-servers`), e a tabela de ferramentas ganhou a linha do VSC Log Monitor.
- **`latest.json`** — mantido o manifesto **publicado** da 2.4.4 na branch `main`; o manifesto do beta
  (2.5.1, pré-release) não vai para a `main` — o `release.yml` sobrescreve este arquivo ao publicar a
  2.5.3.
- **`CHANGELOG_PUBLIC.md`** — a linha 2.5.x (2.5.2, 2.5.1, 2.5.0) e a linha 2.4.x (2.4.4, 2.4.3)
  ficam em ordem de versão abaixo da 2.5.3; `PATCHLOG.md` mantém todas as seções para rastreabilidade.
- **`mkt-serial.json`** — o `requiredConfig` do beta (chave `mkt-serial.host`, área "Servidor do
  inventário (IP ou host)") convive com o catálogo do MKT-006; `mkt_serial.ps1` ficou o do beta
  (dono do token em cache + match exato de IP), que não tinha alteração no main.
- **`2.5.2` (VSC-006)** — estava no working tree da beta sem commit desde 09/12; entrou primeiro como
  commit próprio na `beta` (`7efb8be`) e veio pelo merge, sem conflito de código (`VscLog.cs`,
  `VscLogWindow`, `SipProbe.cs`, `Cli.cs` entraram pelo auto-merge).

### Correções de consistência pos-merge (kind panel x checagens que assumiam dataset ou script)

- `ToolStatus.LocalProblem`, `MainWindow` (página da ferramenta) e `Diagnostico` (2 pontos) passaram a
  usar `!tool.OpensPanel`: o `vsc-log` aparecia como "Script da ferramenta não encontrado".
- `ToolStatus.LocalProblem` passou a reportar a exigência do CFG-007 como "Configuração incompleta" e
  `AreaDeConfiguracao` devolve a seção declarada no manifesto ("Servidores do VSC").
- `DestacarBloco` consulta `_areas` (sem caixa) em vez de comparar o título exato: o título do card é
  CAIXA ALTA desde a UI-006, então a busca por texto exato errava.

### Verificação (16/12/2026)

```
dotnet build src\AnalistaHub\AnalistaHub.csproj -c Debug   # 0 erros
AnalistaHub.exe --version                 # {"ok":true,"version":"2.5.3"}
AnalistaHub.exe --check-tools             # ok:true, 4 ferramentas, problemas []
AnalistaHub.exe --update-channels         # canal beta (Configurações), cadeia GitHub+GitLab
AnalistaHub.exe --vsc-servers "SP|10.0.0.1|10|11,44|sip1.exemplo.com\n10.0.0.2"
                                          # 2 servidores, 0 problemas (5º campo preservado)
AnalistaHub.exe --sip-probe 127.0.0.1:5060 --timeout 400
                                          # estado alive, "ICMP responde", exit 1
AnalistaHub.exe --accent                  # efetiva #8D8D8D, contraste 4,59 (AA)
python build\test-cfg008.py               # todos os casos passaram
python build\test-upd011-app.py           # retomada com Range + manifesto divergente
python build\test-update-flow.py          # UPD-006: verificando → instalando → failed com motivo
python build\test-canal-update.py         # canais, pré-release, rebaixamento, pacote
```

Capturas por HWND (modo de teste) em `evidence/merge-2.4.5/`: Configurações, VSC Log Monitor, bloqueio
do CFG-007 destacando "SERVIDORES DO VSC".

### Nota de versão

- A `main` e a `beta` passam a apontar para o **mesmo commit** (2.5.3). Quem estava no 2.5.1-beta recebe
  a 2.5.3 pelo canal beta; quem estava no 2.4.4 recebe pelo canal main.
- O próximo trabalho de teste sobe a versão a partir de 2.5.4-beta.x — não reuse 2.5.2 (já existe como
  seção e como histórico da beta).

## 2.5.2 — 09/12/2026

**Resumo.** O painel do VSC Log passa a responder também "o proxy da região está de pé?": a cada
**Consultar**, ele manda o mesmo `OPTIONS` do `sip-probe` para o proxy declarado na linha do aparelho
e mostra `Proxy: OK (SP, 134 ms)` no cabeçalho, com a linha correspondente no recorte copiado. O
estado tem três níveis medidos (SIP respondeu · só ICMP · sem caminho), porque nesta rede o pool
público responde ping e aceita TCP mas descarta `OPTIONS`. Fecha também um gap de documentação: os
flags `--vsc`, `--vsc-live` e `--rewind` estavam escritos no doc e não estavam ligados no app.

### Adicionados

- **VSC-006 — prova de vida do proxy SIP no painel do VSC Log.** O 5º campo da linha da frota
  (`RÓTULO|endereço|teto|DDDs|proxy`) declara o SBC SIP daquela região (`host[:porta]`, 5060 quando
  omitida). A cada **Consultar**, a sonda sai em paralelo com a leitura do log (teto de 1,5 s, não
  atrasa a lista) e o cabeçalho mostra o veredito com cor:
  `Proxy: OK (SP, 134 ms)` verde · `Proxy: sem resposta SIP (RJ — ICMP responde)` amarelo ·
  `Proxy: sem caminho (RJ — sem SIP e sem ICMP (DNS ok))` vermelho · `Proxy: não configurado (SP)`
  cinza. A escuta **não** sonda (não bate no SBC a cada ciclo) e sem proxy configurado nada é sondado.
  Verificado em modo de teste: captura por HWND do cabeçalho (`proxy-ok-no-cabecalho.png` mostra
  `Proxy: OK (RJ, 185 ms)` em verde — a captura exige esperar o painel pintar, senão vem frame
  intermediário em branco) e texto/cor de todas as variações registrados no `hub.log`:
  `«Proxy: OK (RJ, 167 ms)» cor=#FF6CD68A`,
  `«Proxy: sem resposta SIP (RJ — ICMP responde)» cor=#FFE8B84B`,
  `«Proxy: sem caminho (SP — sem SIP e sem ICMP (rota em loop — TTL expirado no caminho))» cor=#FFE87A7A`,
  `«Proxy: não configurado (RJ)» cor=#FF8A8A8A`.
- **Linha do proxy na evidência copiada.** O recorte do ticket ganhou, logo abaixo do cabeçalho,
  `Proxy SP (sip1.exemplo.com): SIP/2.0 200 Ok · 134 ms · Server: VSC` — é o que sustenta "não era o
  SBC" na conversa com o NOC. Verificado com um número real do log de SP: a evidência saiu com a linha
  do proxy entre o `início` e a `origem`, e o próprio log confirma o alvo (`pedido
  sip:…@<ip-do-proxy>:5060` = o IP para onde o nome do proxy resolve).
- **`--sip-probe <host[:porta]> [--timeout ms]`** — a sonda sem painel, em JSON, com os mesmos códigos
  de saída do script guiado (0 respondeu SIP · 1 silêncio com caminho · 2 DNS/entrada). Verificado:
  `sip1.<região>.alloha.com` → `ok` / `SIP/2.0 200 Ok` / 142 ms; `alloha.com` → `alive` / `ICMP
  responde`; `192.0.2.1` e `10.255.255.1` → `down`.
- **Resolução por DNS público quando o DNS da estação não conhece o proxy.** Medido com o FQDN real de
  RJ/MG/ES: o DNS corporativo devolve NXDOMAIN e o domínio resolve no `8.8.8.8` → `SIP/2.0 200 OK` em
  294 ms. A sonda tenta o DNS do sistema, depois `8.8.8.8` e `1.1.1.1` (consulta A direta, sem
  `nslookup`), e marca a evidência com `ip … (DNS público; o interno não conhece o nome)`. Verificado
  com `--sip-probe`: `dns_publico: true` e `estado: ok` para o proxy de RJ/MG/ES; NE (IP) e SP (nome
  interno) seguem resolvendo pelo DNS do sistema.
- **Motivo do ICMP traduzido.** O vermelho passa a dizer *qual* foi o status, em vez de um "sem
  caminho" mudo: `rota em loop — TTL expirado no caminho`, `ICMP sem resposta`, `host inalcançável`,
  `rede inalcançável`. Necessário porque **`ping.exe`
  conta TTL-expirado como recebido** — medido: destino inalcançável com `6/6, 0% de perda` e tracert em
  loop (`172.16.x.x` repetido); a API devolve `TtlExpired` e a linha do proxy passa a dizer "rota em
  loop". Verificado com `--sip-probe` no SBC de SP: `estado=down`, `sem SIP e sem ICMP (rota em loop —
  TTL expirado no caminho)`.
- **`--vsc-scan` passou a trazer o proxy**: bloco `proxies` no topo do JSON e `proxy` por VSC
  (endereço, estado, status, ms, detalhe), com a mesma linha de evidência nas sessões.
- **Flags `--vsc <numero> [--minutes N]`, `--vsc-live [--rewind N]`** agora existem de fato no app
  (estavam em `docs/FERRAMENTA-VSC-LOG.md` §7 e não estavam ligadas em `App.xaml.cs`) — é o que permite
  provar o cabeçalho sem clique.
- **`--vsc-servers` aceita o 5º campo** e valida o proxy (nome/IP com porta opcional): `ok` para as
  seis formas testadas (com todos os campos, sem teto com campo vazio, sem DDDs, sem proxy, endereço
  só) e erro claro para proxy com espaço, porta fora de 1–65535 e linha com 6 campos.

### Corrigido

- **`--vsc-servers` perdia os DDDs quando havia 5º campo.** O parser só lia o 4º campo quando a linha
  tinha exatamente 4 partes; com o proxy, os DDDs sumiam em silêncio. Achado pelo próprio teste do
  campo novo (`SP|…|10|11,44|sip1…` voltava `SP|…|10||sip1…`) e corrigido antes de publicar.
- **TCP aberto não é prova de vida.** A primeira versão da sonda tratava `connect()` bem-sucedido como
  "transporte vivo" (amarelo). Medido: nesta rede o proxy corporativo completa o handshake até para
  `192.0.2.1:5060` (faixa de documentação, RFC 5737), então tudo virava amarelo. A vida passou a ser
  provada por **resposta SIP (UDP ou TCP)** ou **ICMP**; `connect()` saiu do critério e o motivo está
  registrado no código e no doc.
- **O proxy ficava invisível na tela de configuração.** O bloco "Servidores do VSC" descrevia só
  `RÓTULO|endereço|teto|DDDs` e o campo vazio sugeria `VSC 1|192.0.2.10|30` — quem já tinha a frota
  cadastrada não tinha como saber que existia um 5º campo, e a impressão era de que nada mudou (foi
  exatamente o relato do dono ao abrir a versão instalada). A dica passou a listar o `|proxy`, o
  exemplo do campo vazio mostra `VSC 1|192.0.2.10|30|11,21|sip1.exemplo.com` e a dica explica que é
  o SBC da região testado a cada Consultar. Verificado em modo de teste (`--page vsc-log`): a página
  monta sem exceção (nada de XAML no `hub.log`) e o conteúdo da caixa vem de `LocalConfig.GetList`,
  a mesma fonte cujo resultado o `--vsc-scan` imprime com o 5º campo (`SP|…|proxy sip1…`).

## 2.5.1 — 04/12/2026

**Resumo.** Fecha o ciclo do 2.5: (1) **atualização que chega ao fim sozinha** — o download a 100%
instala e reinicia, e cada etapa vai para o log; (2) **beta com seleção de canal**, que a 2.5.0-beta
perdeu por sair de um build antigo; (3) **servidores do VSC por linha**, sem exigir rótulo; (4)
**ferramenta com configuração incompleta não abre** — nega, leva à área que falta e destaca.

### Adicionados

- **CFG-007 — configuração incompleta não abre a ferramenta.** O manifesto declara `requiredConfig`
  (`key` do `config.local.json` + `section` da página) e o HUB, em qualquer ponto de entrada (card do
  Início, busca rápida, atalho, menu da bandeja, botão "Abrir painel"), nega a abertura, avisa o que
  falta, redireciona para a página da ferramenta e destaca a área (borda de alerta, 3 piscadas,
  rolando até ela). O bloqueio fica no `hub.log` com ferramenta + chave + origem.
  Declarado em `vsc-log` (key `vsc-log.vscs`, área "Servidores do VSC") e em `mkt-serial` (key
  `mkt-serial.host`, área "Servidor do inventário (IP ou host)").
  **Convenção de ID:** o `consulta-sn` citado no pedido é o `mkt-serial` (nome na UI: "Consulta SN") —
  não existe ferramenta com id `consulta-sn`.
  Verificado com `--tool-hotkey vsc-log` e `--tool-hotkey mkt-serial` em modo de teste: toast
  "Configuração incompleta", página da ferramenta aberta e captura por HWND mostrando o bloco/campo com
  a borda destacada; com a frota preenchida o painel abre normalmente (sem falso positivo).
- **Preferência "Instalar e reiniciar ao terminar o download"** (Configurações → Atualizações,
  `settings.json` → `AutoInstallUpdate`, ligada por padrão). Desligar devolve o passo manual.
- **`--vsc-servers "<texto>"`** — valida o texto do editor de servidores sem abrir a interface
  (aceita o texto por argumento ou STDIN) e imprime os itens normalizados e **todas** as linhas com
  problema. Mesmo parser do botão "Salvar servidores".
- **`--update-flow`** — roda o fluxo de atualização inteiro sem interface e imprime a sequência de
  estágios. Rodando da pasta de build a instalação é recusada de propósito, o que permite provar o
  caminho automático sem trocar a pasta do programa.
- **Gate de publicação do canal de atualização** (UPD-007): `build/publish.ps1` roda
  `--update-channels` no exe publicado e aborta se o binário não responder pela cadeia de canais.

### Corrigido

- **UPD-006 — "Instalar e reiniciar" não executava (o app ficava em 100%).** O fluxo parava em
  `Ready` e esperava o clique. Agora o fim do download dispara a instalação sozinho; existe a etapa
  `Verifying` (SHA-256 + extração) no lugar do "Baixando 100%"; **cada transição** de estado é
  registrada no log (`update: Ready → Installing — …`), com a etapa de download em curso (`baixando`,
  `conferindo`, `extraindo`); falha em qualquer ponto vira `Failed` com mensagem na tela, versão e canal
  preservados e o botão em "Tentar novamente".
  Verificado com `--update-flow` e canal local de teste (manifesto + zip em pasta): estágios
  `checking → downloading → verifying → ready → installing → failed`, com o log registrando cada um e a
  falha exibindo "Atualização automática não se aplica rodando de pasta de build" — o disparo
  automático aconteceu sem nenhum clique.
- **UPD-007 — canal beta sem seleção de canal (regressão de UPD-004).** Causa raiz provada: o pacote
  `2.5.0-beta.2` foi gerado de um build **anterior ao merge do 2.4.2** — o `AnalistaHub.dll` publicado
  (`2.5.0+1d9d2fe`) não contém `updater.channel`, `--update-channels` nem os textos "Branch de
  atualização"/"Canal em uso", que estão no código atual. Não era código faltando: era artefato velho.
  Provado por varredura de strings no DLL de `dist/AnalistaHub` e de `dist/staging-2.5.0`, e por
  captura por HWND da tela atual (Configurações → Atualizações com "Branch de atualização" em `main`).
  Correção de processo: gate no `publish.ps1` (acima) para a publicação falhar em vez de publicar um
  binário sem o canal.
- **VSC-001 — múltiplos servidores davam erro.** O editor exigia `RÓTULO|endereço` e recusava a linha
  com só o endereço, embora a leitura da frota (`VscLog.Fleet`) sempre tenha aceitado endereço sem
  rótulo — por isso o relato "aceita apenas 1 servidor, a quebra de linha não é respeitada". Agora
  `endereço[:porta]` também vale (o próprio endereço vira o rótulo), e a validação devolve **todas** as
  linhas com problema de uma vez. Verificado por `--vsc-servers` com: duas linhas sem rótulo (2
  servidores, antes era erro), rótulo+teto+DDDs, duas linhas inválidas (2 mensagens, `ok: false`) e
  texto vazio (0 servidores).
- **VSC-002 — cabeçalho da janela do VSC.** Saíram o ícone e o nome do cabeçalho; ficam a frase do que
  o painel faz e, à direita, estado e arquivo. O título do Windows (barra de tarefas/Alt+Tab) continua
  "Analista Hub — VSC Log Monitor" — é como o usuário acha a janela; decisão registrada em
  `docs/FERRAMENTA-VSC-LOG.md`. Verificado por captura de HWND com `--vsc-panel`.

### Removidos

- **UPD-008 — texto "fixo — feche quando quiser" do aviso de atualização.** A legenda do rodapé sai de
  cena no cartão de atualização (não fica linha vazia); o cartão de resultado mantém a legenda e o
  "Manter aberto". Verificado por captura do aviso de exemplo (`--preview-update-toast`).
- **Rodapé cortado no aviso flutuante.** `ResizeToContent` media antes de o layout assentar e a janela
  saía ~20 px menor que o conteúdo (o botão "Baixar" ficava fora). Agora mede com `UpdateLayout()`
  antes; verificado na mesma captura, com o rodapé inteiro visível.

### Nota de canal

Versão de teste: publicada como pré-release no canal `beta`. O canal `main` continua na 2.4.2.

## 2.5.0 — 04/12/2026

**Resumo.** Duas frentes: (1) **VSC Log Monitor**, ferramenta com painel próprio que acompanha o log
SIP dos VSCs em vez de consultar sob demanda; (2) **quatro correções de segurança e robustez** no
caminho da credencial, na montagem do comando das ferramentas e no canal de atualização.

### Adicionados

- **VSC Log Monitor** — janela própria com o log dos VSCs configurados, filtros e atualização contínua;
  entra no menu, no catálogo, na busca rápida e no `--check-tools` como qualquer ferramenta.
  Receita e limites em `docs/FERRAMENTA-VSC-LOG.md`. Verificado com `--vsc-scan` e captura por HWND
  (janela renderiza, não fica branca), com e sem VSC configurado.
- **`--vsc-scan`** — diagnóstico do monitor pela linha de comando (lê e resume o log, sem abrir a janela).

### Corrigido

- **Aspas tipográficas no comando do PowerShell (segurança)** — `PsQuote` só dobrava a aspa simples
  ASCII; o tokenizador do PowerShell também trata ‘ ’ ‚ ‛ (U+2018–U+201B) como delimitador de literal.
  Um valor vindo de cadastro com essas aspas saía do literal. As quatro passaram a ser dobradas.
  Verificado com valores contendo as quatro variantes e com o gate `--check-tools`.
- **Canal de atualização só em HTTPS** — manifesto e pacote recusam `http://` fora de loopback (com
  HTTP puro quem está no caminho troca pacote e `sha256` juntos). HTTP ficou só para o servidor local
  dos testes. Verificado por `--check-update` com `http://` remoto (recusa) e loopback (aceita).
- **Gravação de credencial atômica** — o arquivo de credenciais era escrito direto; truncado (antivírus,
  disco cheio, queda) o app subia sem credencial e o próximo save apagaria todas. Agora escreve `.tmp`
  e troca de uma vez, como o `settings.json`.
- **Log com uma escrita por vez e rotação em 5 MB** — dois `AppendAllText` simultâneos davam IOException
  e a linha se perdia no catch; e o `hub.log` crescia sem limite. Agora há um gate e uma geração `.1`.
- **`%` no script de troca de pasta** — caminho com `%` era expandido pelo cmd na leitura da linha
  (`C:\Users\a%PATH%b`) e o rollback podia apontar para outra pasta; os valores vão escapados (`%%`).
- **Gate do pacote e ferramenta `panel`** — `build/check-package.ps1` reprovava qualquer pacote que
  trouxesse o VSC Log, porque o manifesto dele não declara `script` (a janela é código do app). O gate
  passou a aceitar `kind: panel`, como a regra R2 já previa para o `--check-tools`. Verificado com o zip
  real da 2.5.0 (exit 0, `vsc-log` listado como painel) e com um zip sabotado sem `mkt_serial.ps1`
  (exit 1). Foi o que reprovou o primeiro build de `v2.5.0-beta.1`.

### Nota de canal

Esta é a versão de teste: publicada como pré-release no canal `beta`. O canal `main` continua na 2.4.2.


## 2.4.4 — 15/12/2026

**Resumo.** Seis frentes: (1) o download do atualizador parou de abortar com tamanho divergente —
a causa era release incoerente por asset reenviado à mão, e agora o instalador relê o manifesto, o app
retoma com `Range` e o pipeline recusa publicar peça fora de sincronia; (2) **toda a interface segue
a cor de destaque do Windows**, por tokens, com ajuste de contraste e sem polling; (3) o menu lateral
ganhou um **toggle por ferramenta** (desligada, a ferramenta não é carregada nem invocada); (4) o
**comportamento do atalho** virou um componente único (toggle + rótulo + subtítulo) na ferramenta e na
bandeja; (5) **"Configurações e credenciais" redesignada** no Consulta SN (Enter grava, "Apagar" apaga
as credenciais, textos técnicos viraram comentário extra); (6) o **"O que mudou" renderiza markdown**
de verdade.

### Adicionados

- **Serviço `AccentTheme` + tokens de destaque (UI-006).** Família `HubAccentBrush`,
  `HubAccentHoverBrush`, `HubAccentPressedBrush`, `HubTextOnAccentBrush` e `HubMonoValue` (mesma cor
  do destaque) em `App.xaml`, fora dos dicionários de tema: `AccentTheme.Apply` lê a cor do Windows
  (`UISettings`, depois o registro do DWM, depois o azul de reserva `#3FA7D6`), **ajusta o contraste
  para AA 4,5:1** contra o cartão do tema ativo (mantém matiz/saturação) e troca a cor dos brushes —
  os elementos já montados repintam sem recriar nada. `docs/design/theme.md` registra tokens, regra
  AA, exceções (semânticos, marca, controles do WinUI, terceiros) e checklist de componente novo.
  Verificado por `--accent` (`sistema #DA3B01`, contraste 3.35 → `efetiva #FE4A09`, 4.5) e pelas
  capturas `evidence/ui-006-accent/`.
- **Atualização reativa do destaque (UI-006).** `SetWindowSubclass` na janela principal escuta
  `WM_DWMCOLORIZATIONCOLORCHANGED`, `WM_SETTINGCHANGE` e `WM_THEMECHANGED`; o fallback é a ativação
  da janela (`Apply("foco")`, idempotente). **Sem timer e sem polling.** Provado com
  `PostMessage(0x0320)` numa instância de teste: `acento: origem=WM_DWMCOLORIZATIONCOLORCHANGED` no
  `hub.log` em ~1 s, sem reiniciar.
- **Títulos de seção em CAIXA ALTA** em toda a UI (`AddBlock` → `ToUpperInvariant`, `SseExtras`
  "DADOS EXTRAS"), incluindo o selo `SIGLA ANATEL` (que passou a usar `HubTextOnAccentBrush`).
- **Visibilidade por ferramenta no menu lateral (CFG-008).** `Services/ToolVisibility` grava
  `hub.tools.desativadas` no `config.local.json`; o `ToggleSwitch` sem texto fica à direita de cada
  ferramenta. OFF: não entra na busca rápida, no Início nem no menu da bandeja; não cobra
  configuração da máquina (`--check-tools` sem os avisos dela); `ToolStatusService` devolve
  `ToolHealth.Off` (precedência **OFF > config incompleta > OK**); o atalho da ferramenta **avisa e
  não consulta**; o caminho único de execução (`ToolRunner`) recusa. A página dela abre com **filtro
  preto 30%**, controles desligados, "Ferramenta desativada" e **Reativar**. Substitui o antigo
  "Visibilidade" (CFG-001, `HiddenTools`). Medido: todas ON **134,0 MB / 48,7 MB privado / 0,016 s
  CPU em 6 s**; todas OFF **128,5 MB / 45,8 MB / 0,005 s** (Δ ≈ 5,5 MB e 0,011 s). CLI novo:
  `--tool-visibility <id> on|off`. Prova em `build/test-cfg008.py` e `evidence/cfg008-visibilidade/`.
- **Componente único de "Comportamento do atalho" (CFG-009).** `MainWindow.ToggleEstado`: toggle à
  esquerda (OFF = "Aguardar input", ON = "Consultar direto"), rótulo do estado à direita e subtítulo
  abaixo, sempre visível; o mesmo componente em Configurações → **Ícone da bandeja** (OFF "Abrir
  janela principal", ON "Abrir busca rápida"). Os `RadioButton` do CFG-003 saíram; a preferência
  continua em `settings.json` (`ShortcutBehavior`, `TrayLeftClickAction`).
- **Popup de resultado movível (UI-007).** `Services/WindowPlacement`: arrasto pelo cabeçalho
  (pointer capture + `AppWindow.Move` com `GetCursorPos`) no **aviso de resultado** e no **painel da
  Consulta SSE**; a janela fica **sempre dentro da área de trabalho**; a posição é lembrada entre
  sessões **só se o usuário ligar** o toggle em Configurações → **Janelas**
  (`RememberPopupPosition` + `PopupPositions`). A busca rápida ficou fora (nasce centrada).
  Verificado por leitura de retângulo: gravado `120,140` → janela em `120,140`; `5000,5000` →
  `2534,754` (presa); opção desligada → posição padrão.
- **Markdown de verdade no "O que mudou" (UPD-012).** `Services/MarkdownView` (pacote **Markdig
  1.6.0**, BSD): headings (`#` = **16 px**, H2 14, H3+ 13), listas com aninhamento, negrito/itálico,
  código inline e em bloco, links `http/https/mailto`, citação e linha horizontal. **HTML não é
  interpretado** (`DisableHtml()`): `<b>` sai literal. Tabelas e imagens ficaram fora do subset. O
  parser de linha antigo (quebrava frase em vários `TextBlock`) saiu dos dois diálogos.
- **Gate de coerência da release (UPD-011).** `build/check-release.ps1` compara zip × `latest.json`
  do release × `<zip>.sha256` × `latest.json` da branch × Setup; `.github/workflows/release.yml`
  ganhou `concurrency: release-${{ github.ref }}` e roda o gate no fim do job.
- **Diagnóstico:** `--accent [--accent-sim "#RRGGBB"]`, `--tool-visibility <id> on|off`, e no modo de
  teste `--whatsnew-ui` e `--md-preview <arquivo>`.

### Corrigido

- **UPD-011 — o download do instalador abortava com "tamanho obtido 85852601; esperado 86453998".**
  Não era o laço do `curl` (ele retoma com `Range` e fecha 100% nos dois provedores: reproduzido com
  o mesmo comando do NSIS). A release `v2.4.3` estava **incoerente**: o zip e o `latest.json` do
  release tinham sido reenviados à mão (build local, `2f6199bd…`, 85 852 601 bytes) enquanto o
  `.sha256`, o `Setup` (valores embutidos) e o `latest.json` da branch `main` ficaram com os do CI
  (`e23752f5…`, 86 453 998 bytes) — o instalador baixava tudo e abortava porque o manifesto pedia
  outro tamanho. Correções: o instalador **relê o manifesto do canal** uma vez quando o tamanho
  diverge, retoma com `Range` até 3× depois de `curl=0` curto, registra URL/código HTTP/headers/bytes
  e mostra `MB_RETRYCANCEL` "Download interrompido em X/Y MB — motivo: …" (suprimido em `/S`, que
  antes travaria instalação silenciosa); o app (`UpdateService.DownloadAsync`) baixa em laço com
  `Range` (inclui queda de conexão no meio), confere o tamanho e registra headers por tentativa;
  `v2.4.3` foi **reparado** (`.sha256` e `Setup` regerados do manifesto atual, `latest.json` da
  branch `main` corrigido em `7697fee`); `docs/ATUALIZADOR.md` §3 fixa a regra "asset publicado é
  imutável". Verificado por `build/test-upd011-app.py` (truncamento → retoma; manifesto divergente →
  `failed` com a mensagem), `build/test-upd011-installer.py reread|abort`, `build/check-release.ps1
  -Tag v2.4.3` (`release v2.4.3 coerente`) e download de 82 MB em GitHub e GitLab.
- **`O que mudou` quebrava frases em vários blocos** (UPD-012): o renderizador de linha virou
  `MarkdownView`; 4 exemplos do `CHANGELOG_PUBLIC.md` (linhas 10-12, 14-15, 19-20, 21-22) agora
  correm num parágrafo só.
- **"Configurações e credenciais" do Consulta SN (MKT-006)**: o campo do servidor perdeu o botão
  "Salvar" (**Enter** grava; **Testar conexão** grava antes de testar; perder o foco **não** grava; a
  confirmação de troca de host configurado continua); o bloco de credenciais passou a se chamar
  **Autenticação**; o indicador por campo virou **dot** (o mesmo do SQ-008) com tooltip; **"Apagar"**
  ficou ao lado da senha e apaga **usuário e senha** com `ContentDialog` de confirmação; "Salvar
  credenciais" saiu (a gravação já acontecia no `LostFocus` e na validação). Capturas em
  `evidence/mkt006-credenciais/`.
- **Catálogo CFG-005:** `Entrada: IP da RB` e `Serviço — Inventário — host:porta` (CX-MKT-012),
  **"Como executar"** (CX-MKT-010) e **"Arquivos"** (CX-MKT-011) ficam ocultos por padrão na página
  do `mkt-serial`; no `mac-vendor` o bloco inteiro "Configurações e credenciais" (CX-MAC-002,
  consolidando CX-MAC-001) só aparece com os comentários extras ligados. `serviço: auth_success` não
  existe no código (grep: 0 ocorrências).

### Removidos

- `HiddenTools` / seção "Visibilidade" da página da ferramenta (substituídos pelo toggle do menu
  lateral — CFG-008). A propriedade `HiddenTools` fica no `settings.json` por compatibilidade e é
  ignorada.
- `RadioButton` de "Comportamento do atalho" (CFG-003) e o parser de markdown linha a linha do
  "O que mudou".
- `Color` `HubAccentColor` (ninguém consumia) e os literais `#FF10131C`, `#99000000`, `#0D1117`
  (texto sobre destaque) — viraram `HubTextOnAccentBrush`.

### Ajustes de 15/12 (revisão do dono sobre o pacote inicial)

- **Acento do Windows em toda a UI.** Os controles nativos (botão de destaque, `ToggleSwitch`,
  `RadioButton`, `CheckBox`, seleção de lista, hyperlink, progresso, foco do `TextBox`) puxam
  `AccentFillColor*Brush`/`AccentTextFillColor*Brush`/`SystemAccentColor*` do dicionário do WinUI, que
  resolve os aliases uma única vez no template. `AccentTheme.AplicarNosBrushesDoWinUI` passa a
  reescrever as instâncias de brush do framework (52 nesta máquina) e a parada do gradiente de foco;
  `App.xaml` declara as mesmas chaves. Resultado: tudo muda ao vivo. Verificado por captura com o app
  aberto antes/depois da troca do acento (`evidence/accent-cobertura/`).
- **Leitura fresca da cor.** `LerDoSistema` lê primeiro `HKCU\Software\Microsoft\Windows\DWM\AccentColor`
  e cria um `UISettings` novo por leitura — a instância reaproveitada devolvia a cor antiga depois do
  evento.
- **Saturação:** fator **0.93** (reduz 7% da saturação HSL do Windows), depois o ajuste AA. O teto de
  24% testado antes deixou a cor fosca e foi descartado.
- **Atalhos × acento:** `AccentWatcher` e `HotkeyService` penduram subclasse na mesma janela; os dois
  procs terminavam em `DefWindowProc`, que **encerra a corrente** de subclasses — o `WM_HOTKEY` morria
  antes do `HotkeyService`. Ambos passam a devolver `Native.DefSubclassProc`. Verificado por
  `PostMessage(WM_HOTKEY)` (`busca rápida` e `ferramenta mkt-serial` no log).
- **Toggle do menu lateral:** escala 0.47 do controle, cor **cinza de subtítulo**
  (`HubNavToggleOn` = `TextFillColorSecondary`), sobrescrita só no `DataTemplate` do item; os outros
  `ToggleSwitch` seguem o destaque.
- **Layout de "Autenticação":** os campos ficavam centralizados (Border com `Width` fixo em StackPanel
  vertical) — agora alinhados ao rótulo; `serviço: <mensagem>` só aparece com Comentários extras.

### Como verificar

```powershell
dotnet build src\AnalistaHub\AnalistaHub.csproj -c Debug
AnalistaHub.exe --version                     # 2.4.4
AnalistaHub.exe --check-tools                 # ok + avisos vazios
AnalistaHub.exe --accent                      # destaque do Windows ajustado para AA
python build\test-cfg008.py                   # visibilidade: OFF/ON, persistencia, precedencia
python build\test-upd011-app.py               # retomada com Range + manifesto divergente
python build\test-update-flow.py              # UPD-006 sem regressao
powershell -File build\check-release.ps1 -Tag v2.4.3
```

### Decisões e limites

- **Familia de tokens** (não token único), **ajuste automatico ate AA** com fallback para a cor
  escolhida, e **fallback** `#3FA7D6` quando o Windows não expõe a cor — decisões de 15/12/2026.
- **Controles do WinUI** (`AccentButtonStyle`, indicador de seleção do menu, `ToggleSwitch` ligado)
  continuam com o `AccentFillColorDefaultBrush` do sistema: seguem a cor de destaque, mas não o tom
  ajustado pelo nosso AA — registrado como exceção em `docs/design/theme.md` §5.
- **OFF "não carregar"** = sem checagem de estado, sem cobrança de configuração local, fora de
  busca/Início/bandeja e execução recusada; o manifesto (alguns KB) continua lido para o menu lateral
  mostrar o item e o toggle.
- **Posição dos popups**: o arrasto em si não foi exercitado por mouse sintético (a máquina é a do
  dono); provou-se o caminho de restauração/prender/gravação.
- **`vsc-log`**: não existe no `main` (só no `beta`); a tabela de convenção do patch não se aplica a
  esta linha.

## 2.4.3 — 08/12/2026

**Resumo.** Quatro frentes: (1) a **bolinha de estado** de cada ferramenta virou fonte única, clicável
e com motivo escrito — e a Consulta SSE passou a avisar quando falta a tabela de NMs; (2) **credencial
expira em 150 dias**, com aviso 21 dias antes em três lugares e bloqueio da ferramenta no vencimento;
(3) o **"Instalar e reiniciar" automático** do canal beta (UPD-006) chegou ao `main`, e trocar de canal
deixou de jogar a página para o topo; (4) **diagnóstico de ambiente embutido no executável**, sem `.ps1`
solto para o antivírus quarentenar.

### Corrigido

- **UPD-009 — a janela rolava para o topo ao trocar de canal.** A troca chamava o render da página
  inteira, que zera o scroll (`RenderSelectedPage` → `ContentScroll.ChangeView(null, 0, null)`); agora só
  os dois rótulos do canal são repintados no lugar, preservando posição do scroll e o foco no combo.
  Verificado por `--switch-branch` + `--dump-scroll`: `scroll 600 → 600`, canal `main → beta`.
- **UPD-010 — `UPD-006` não existia no `main`.** Backport seletivo do commit `afbdc30` (beta): etapa
  `Verifying`, log de cada transição no `hub.log`, `AutoInstallUpdate` (padrão ligado) com interruptor em
  Configurações → Atualizações, `Failed` preservando versão e canal, recusa de canal HTTP puro e escape
  de `%` nos caminhos do `.cmd` de troca de pasta. Verificado por `--update-flow`
  (`checking → downloading → verifying → ready → installing → failed` de pasta de build, com motivo) e
  pelo interruptor desligado parando em `ready`. `CFG-007` e `VSC-00x` do 2.5.1 **não** entraram.
- **Comunicação não pisca mais de cinza para vermelho a cada abertura.** O veredito de rede fica
  guardado por ferramenta; abrir a tela não dispara TCP nenhum.

### Adicionados

- **SQ-008 / HOME-002 — estado da ferramenta numa fonte só.** `Services/ToolStatusService`: camada local
  instantânea (manifesto quebrado, script/base ausente, tabela NM faltando, credencial
  incompleta/recusada/vencida) + veredito de comunicação guardado. A bolinha virou **botão**: clicar mede
  a comunicação agora, abre a página da ferramenta e destaca o bloco que precisa de ajuste. Na busca
  rápida a linha ganhou o indicador e a descrição breve do problema.
- **AUTH-001 — credencial expira em 150 dias.** `Services/CredentialAge`: aviso a partir de 21 dias
  ("As credenciais de <ferramenta> expiram em X … tenha em mãos suas credenciais para a próxima
  autenticação") na página Início, na primeira seção da ferramenta e na busca rápida; no vencimento a
  execução é **bloqueada** no `ToolRunner`. O relógio é o da última validação aceita pelo servidor; um
  "relógio alto" impede que atrasar o relógio da máquina devolva dias. Verificado por
  `build/test-credential-age.py` (11 casos, incl. relógio atrasado).
- **TOOL-DIAG-001 — `--diagnostico` (relatório de ambiente no executável).** Lista fechada de nove
  checagens (pastas de ferramentas e permissão de escrita, manifesto/script por ferramenta, assinatura de
  cada `.ps1` sem o titular, política de execução do PowerShell pelo registro, estado das ferramentas,
  log do instalador, avisos estruturais). Nada de usuário, máquina, credencial, IP ou conteúdo de
  `config.local.json`; caminhos saem mascarados. Dispara pelo menu do ícone da bandeja e pelo bloco de
  erro da ferramenta; na abertura, o `hub.log` registra a hora em que uma ferramenta apareceu quebrada.
- **`--tool-status [id]`** — o mesmo estado da bolinha, em JSON, para diagnóstico sem interface.
- **`build/uia-dump.ps1`** — lê a árvore de automação de uma instância de teste. Existe porque captura
  por `PrintWindow` volta branca quando a janela cai em monitor com DPI 125%.

### Corrigido (ferramentas de verificação)

- **`--scroll`, `--hud`, `--fill` e `--submit` não faziam nada.** O agendador `After()` usava
  `DispatcherQueueTimer` criado dentro do `OnLaunched`, que não dispara — as provas "abaixo da dobra" e o
  preenchimento da HUD vinham falhando em silêncio. Agora usa ThreadPool + `TryEnqueue` com referência
  forte, e `--scroll` registra no log quando aplica.

### Documentação

- `docs/distribution/antivirus.md` — o que fazer quando o `.ps1` desaparece (sintoma, o que o app já faz,
  whitelist por certificado no KSC/KSN, e o que ficou fora por decisão de produto).
- `docs/troubleshooting.md` §1.1 — `--diagnostico`: onde dispara, o que coleta e o que não coleta.
- `docs/REGRAS-DE-FERRAMENTA.md` R5 — a bolinha agora é clicável e ganhou os estados de tabela NM e
  credencial vencida.

## 2.4.2 — 04/12/2026

**Resumo.** Correção do canal de atualização (UPD-004 / UPD-005): a troca de canal `main` ↔ `beta` não
tinha efeito porque o **arquivo de configuração local vinha antes da escolha da tela** — e o
`config.example.json` versionado já traz `updater.branch: main`. Quem copiou o modelo ficava preso em
`main`, em runtime e depois de reiniciar. Agora a escolha da tela é a fonte, o canal é gravado nos dois
arquivos (verificável em `config.local.json`), a consulta registra canal, origem e URL completa, e o
rebaixamento deixou de ser silencioso.

### Corrigido

- **UPD-004 — troca de canal sem efeito.** `UpdateService.EffectiveBranch()` resolve na ordem
  `settings.json` → `updater.channel` → `updater.branch` (chave antiga) → `main`; antes era o inverso.
  Trocar o canal grava `settings.json.UpdateBranch` **e** `config.local.json.updater.channel` no mesmo
  gesto. Verificado por `--set-channel beta` + `--update-channels` em processo novo (canal continua
  `beta`) e pelo caso "config.local com `updater.branch: main`" na suíte
  `build/test-canal-update.py` (a escolha da tela sobrevive).
- **UPD-005 — 404 no canal `beta`.** Diagnóstico ficou explícito: o log e a mensagem trazem a URL
  completa de cada tentativa e o motivo separado — *manifesto ausente (404)* × *canal válido sem versão
  mais nova* × *pré-release no canal errado*. A URL montada estava correta nos dois provedores;
  confirmado que `raw/beta/latest.json` responde 404 no GitHub **e** no GitLab porque **não há beta
  publicado** (nenhuma release beta, `latest.json` só na branch `main`). Passo de publicação em
  `docs/ATUALIZADOR.md` §5.
- **UPD-002 — canal propaga para GitLab.** A URL do fallback passou a receber o canal por parâmetro
  (antes dependia de estado global) e o teste prova `/raw/beta/` e `/-/raw/beta/` na mesma rodada, com
  resolução pelo GitLab quando o GitHub 404a.
- **Pré-release aceita no canal certo.** O sufixo era descartado na normalização, então
  `2.5.0-beta.1` virava `2.5.0` e podia ser oferecida como versão final; agora ordena por SemVer
  (`2.5.0-beta.1 < 2.5.0`), é oferecida no `beta` e recusada no `main` com motivo próprio.
- **Rebaixamento bloqueado (beta → main).** Canal com versão anterior à instalada não baixa sozinho:
  `UpdateStage.Downgrade` na tela + confirmação explícita. Verificado contra o provedor real
  (instalada 2.4.2 × publicada 2.4.1 → `rebaixamento: true`, `atualizacao: false`).
- **Troca de canal sem resíduo.** `UpdateService.ResetChannelState()` descarta o pacote baixado do canal
  anterior, `PendingUpdateVersion`, `NotifiedUpdateVersion` e o resultado em cache.
- **CFG-006 revalidado.** O texto dos canais continua dizendo o comportamento real (GitHub primário,
  GitLab como fallback) e agora lista também `updater.channel`.

### Adicionados

- **`--set-channel <canal>`** — mesma decisão da tela, sem UI (grava os dois arquivos e limpa o estado).
- **`--update-channels`** passou a mostrar canal efetivo, origem do valor, escolha da tela e provedor de
  cada URL; `--check-update` mostra `canal_selecionado`, `canal_origem` e `rebaixamento`.
- **`docs/ATUALIZADOR.md`** — precedência, URLs por provedor, leitura das mensagens de erro, como
  publicar no canal e como rodar a suíte.
- **`build/test-canal-update.py`** — 20 checagens em servidor HTTP local com dados de teste: troca
  persistida, sobrevivência a processo novo, chave legada, paths dos dois provedores, fallback,
  pré-release, rebaixamento, 404 com URL, download com SHA-256 e limpeza na troca. Todas verdes.

### Documentação

- `config.example.json`: `updater.channel` (novo), `updater.github-repo` / `updater.gitlab-repo`
  documentados; `updater.branch` sai do modelo (segue aceito pelas instalações antigas).
- `SPEC.md` §7.2.1: seção "Canal por branch" com tabela de URLs, precedência e regras.

### Ferramentas (adicionado depois do build da release v2.4.2)

- **`build/gitlab-release.ps1`** — espelha no GitLab uma versão já publicada no GitHub: baixa o zip,
  confere o `sha256` contra o manifesto, gera o `latest.json` do GitLab, sobe zip + manifesto no
  *generic package registry* e cria/atualiza o release com *direct asset links*. `-DryRun` mostra o
  plano. Existe porque esse passo era manual no `ENTREGA.md` e **ficou para trás**: o espelho estava
  em `v2.4.0` enquanto o GitHub publicava `v2.4.1`, e o fallback do app servia versão velha.
  Verificado no próprio 2.4.2: `-DryRun`, depois real (upload 201, release 201, e o segundo run provou
  o caminho de atualização 409 → PUT); `…/-/releases/permalink/latest/downloads/latest.json` responde
  2.4.2 e o zip responde 200 com 86 434 715 bytes. Não entra no zip desta release: foi escrito depois
  do pacote ser gerado.

## 2.4.1 — 03/12/2026

**Resumo.** Quatro frentes: (1) **ferramenta quebrada por script ausente** deixou de passar batido — o
pacote é conferido no CI e o instalador confere o disco depois de extrair; (2) o **instalador** ganhou
a opção **"Iniciar com o Windows"**; (3) **"Comentários extras"**, um botão que esconde os textos de
ajuda técnica de todas as telas; (4) **canal de atualização por branch (main/beta)**, com o manifesto
publicado na branch pelo CI.

### Adicionados

- **Botão "Comentários extras" (CFG-005)** — `ShowExtras` no `settings.json`, desligado por padrão. Os
  itens ocultos **não são criados** (nada de `Visibility`), então não aparecem para leitor de tela nem
  param o Tab. Verificado com captura por HWND de cada página do catálogo, ligado e desligado.
- **Canal de atualização por branch** — seletor em Configurações → Atualizações (`main` = última
  release; `beta` = `latest.json` da branch), com `updater.branch` no `config.local.json` como
  override. Um caminho de download só, `sha256` conferido como antes. Verificado por
  `--update-channels` nas duas configurações.
- **Publicação do manifesto na branch (CI)** — tag `v2.4.1` publica no canal `main`; tag
  `v2.4.1-beta.N` publica no `beta` como **pré-release** (não vira `latest`) e grava o `latest.json`
  na raiz da branch. Tag fora do padrão falha o job. Verificado com a lógica de tag rodada localmente
  e a sequência `fetch`/`checkout -B`/`commit`/`push` num repositório descartável.
- **Instalador: "Iniciar com o Windows"** — seção marcada por padrão; cria o atalho na pasta
  Inicializar **só se ele ainda não existir** (reinstalação não religa quem desligou no app);
  desinstalador remove nos dois contextos. Verificado com instalação silenciosa real (criado, mantido
  com `sha256` igual, removido, restaurado).
- **Gate do pacote (PKG-003)** — `build/check-package.ps1` abre o ZIP final e exige, para cada
  manifesto, o script (ou a base) que ele declara; roda no `release.yml` antes do instalador.
  Verificado verde no pacote 2.4.0 e vermelho num zip sabotado.
- **Diagnóstico de campo** — `Diagnostico AnalistaHub.cmd` + `build/diagnostico-instalacao.ps1`
  (coleta sem PII e sem admin) e `docs/troubleshooting.md`.
- **Modo de teste** — `ANALISTAHUB_TESTE=1` roda ao lado do HUB do analista (dados, mutex, título e
  janela próprios, sem atalho global nem bandeja) e `build/teste-ui.ps1` captura por `PrintWindow` sem
  roubar foco. Regra 4 do `AGENTS.md`, receita em `docs/MODO-DE-TESTE.md`.

### Corrigido

- **PKG-003 — "Script da ferramenta não encontrado"** — a mensagem passou a dizer o **caminho
  procurado**, a origem do manifesto e o que fazer, separando política de grupo (GPO) de
  antivírus/política do endpoint; manifesto da pasta do usuário quebrado **não derruba** a ferramenta
  (usa o instalado e avisa no `--check-tools` e na tela); `Restricted` local deixou de ser tratado como
  bloqueio (só GPO bloqueia); a comparação de caminho é feita já normalizada (nome 8.3 × longo).
  Verificado com `--check-tools` em três cenários e em instalação real.
- **CFG-006 — texto dos Canais** — agora diz o comportamento real (UPD-002: GitHub primário, GitLab
  como fallback em caso de falha) em vez de "o primeiro que vale".
- **MKT-005 / CX-MKT-008** — o "Testar conexão" duplicado saiu: `probe: false` no manifesto desliga o
  botão da seção; o do editor de host continua.
- **CX-MKT-006 / CX-MKT-009** — `320 ms` (debounce da validação) e `45 min` (cache do JWT) viraram
  `mkt-serial.auth-debounce-ms` e `mkt-serial.jwt-cache-min`; o texto mostra o valor configurado e o
  debounce real usa a mesma chave.

### Removidos

- **Textos de "Dados e ferramentas"** — "Ferramentas do usuário: …", "Dados: …" e "Lista de NMs: …"
  saíram de vez; ficaram os três botões.
- **Sessão "Configurações e credenciais" do Consulta SSE** — ferramenta de base não tem credenciais
  nem serviço; o bloco deixou de existir (antes só não aparecia por estar vazio).
- **"Base de dados" do Consulta SSE** — arquivo, conteúdo, origem, rede interna, aviso, "Recarregar
  dados" e o parágrafo da ANATEL viraram comentário extra; **"Importar sse-rede.local.json…" fica
  sempre visível** porque é o único caminho pela UI para a lista de NMs.
- **"Assinatura local"** — virou comentário extra (leva o botão "Reassinar ferramentas" junto; a
  assinatura continua acontecendo sozinha no start).

### Pendências herdadas

- **UPD-001 / UPD-002 / UPD-003** conferidos: continuam fechados e o `CFG-006` alinhou o texto ao
  UPD-002.
- **IDEA-002** (IP interno em texto de UI): `grep 201.20.85.126` em código, config e docs = **0**; o
  host do inventário vem de `${CFG:mkt-serial.host}`.
- **PKG-002** (assinatura digital): não reaberto.
- **SQ-004** reavaliado: a causa raiz não era o roteamento da busca rápida, e sim o **nome do arquivo
  do script** — registrado na regra D1 de `docs/REGRAS-DE-FERRAMENTA.md`.

## 2.4.0 — 27/11/2026

**Resumo.** Seis frentes: (1) o **atualizador passou a baixar e instalar dentro do app**, com um botão
só e um fluxo compartilhado entre o aviso automático e Configurações; (2) a resolução de release
ganhou **dois canais (GitHub → GitLab)**, com o mesmo mecanismo no **instalador**; (3) **página
inicial com consulta direta** no card de cada ferramenta, sem os botões "Abrir"/"Testar"; (4)
**busca rápida sem a moldura branca**, sem botões nos estados de erro e com altura por conteúdo; (5)
**atalho de uma ferramenta funcionando em todas as invocações** (não só na primeira) e rótulo
renomeado para **"Atalho de ativação"**; (6) **card do SN sem título redundante**, com o sufixo `1`
destacado e tamanho de ícone global com preview.

### Adicionados

- **Fluxo único de atualização (UPD-001, UPD-002, UPD-003)** — `Services/UpdateFlow.cs` é a única
  máquina de estados (`Buscar atualizações → baixando com % → Instalar → instalar e reiniciar`),
  consumida pela tela de Configurações **e** pelo aviso de versão nova. Falha em qualquer etapa mostra
  motivo e volta o botão para "Tentar novamente"; reinício é forçado, sem confirmação (decisão de
  produto: consultas são rápidas).
- **Dois canais de release** — `UpdateService.Channels()`: ambiente (teste) → URL única legada →
  **GitHub → GitLab**, com `updater.github-repo` / `updater.gitlab-repo` no `config.local.json`
  (default embutido, GitLab self-hosted aceito). "Falha" é rede/DNS/timeout, 401/403, 429, 4xx-5xx,
  manifesto inválido ou pacote sem hash; o log registra canal usado e motivo do fallback. O
  **instalador** segue a mesma ordem (`CHANNEL` → `CHANNEL_FALLBACK`) e grava a origem no log do setup.
- **"O que mudou" automático (UPD-003)** — `CHANGELOG_PUBLIC.md` embarcado no pacote; no **primeiro
  início após atualizar** o popup abre sozinho com o resumo em linguagem de usuário, scroll no topo,
  e a versão vista é gravada só depois de exibir. Sem o arquivo, cai para o trecho do `PATCHLOG.md`.
- **Consulta direto no card da página inicial (HOME-001)** — cada card tem o campo do tipo que a
  ferramenta espera (IP, MAC, termo livre) e "Buscar" à direita; `Enter` faz o mesmo, campo vazio
  desabilita e formato inválido é barrado antes de consultar (mensagem no próprio card). A execução
  usa o mesmo caminho da busca rápida, sem duplicar validação.
- **Tamanho de ícone global (MKT-004)** — `IconScale` (Pequeno/Médio/Grande) aplicado em
  `ToolIcons.Create`, com bloco **Ícones** em Configurações e preview que muda no mesmo gesto.

### Corrigido

- **Atalho só funcionava uma vez por sessão (UX-002)** — causa real: o `TextChanged` da escrita que o
  próprio `ShowHud` faz na caixa de busca era entregue **depois** de `ShowFields()` e caía no ramo
  "voltou a digitar", fechando o painel recém-aberto. O eco passou a ser identificado
  (`_searchTextFromCode`); a matriz 2ª/3ª/10ª invocação × 3 ferramentas ficou 100 % verde.
- **Moldura branca na busca rápida e nas janelas das ferramentas (UI-005)** — não era XAML: é a
  moldura que o Windows 10 desenha na área não cliente (3px a 125 %). `UiKit.TrimFrame` recorta a
  janela no retângulo do cliente (`SetWindowRgn`), aplicado na busca, no aviso e na Consulta SSE.
- **Erro na busca rápida com botões (SQ-006)** — estados de erro passaram a ter **apenas texto**;
  saíram "Tentar de novo", "Verificar conexão", "Copiar detalhe" e "Fechar".
- **Card do SN (MKT-004)** — título redundante com o nome da ferramenta fora (via
  `output.hideTitle`), sufixo `1` em cor de destaque (`output.highlightSuffix`) e "Copiar"/"Manter
  aberto" só quando a consulta devolve SN.

### Removidos

- Botões "Abrir" e "Testar" dos cards da página inicial (substituídos por campo + "Buscar").
- Botão "Testar agora" da seção "Como executar" — e o `RunFromDashboardAsync`, que só ele usava.
- Campo somente-leitura da combinação no menu da ferramenta (prefixo técnico `ativo:`); o atalho
  vigente agora aparece só na linha de status.
- "Copiar"/"Manter aberto" do aviso de atualização (viraram "Baixar" → "Instalar e reiniciar").

### Verificado (comando e resultado real)

- `dotnet build -c Debug` → 0 erros; `AnalistaHub.exe --check-tools` → `{"ok": true, "ferramentas": 3, "problemas": []}`.
- `--tool-hotkey-repeat <id> 10` nas 3 ferramentas → 10/10 abrindo prontas para input
  (`evidence/f1-toolcfg003`).
- Canais: `--update-channels` mostra GitHub → GitLab; fallback provado com dois canais em pasta;
  hash divergente aborta o download (`evidence/f2-updater`).
- Estados do botão de atualização capturados (Idle/Sem versão/Instalar/Tentar novamente) e aviso de
  versão nova com "Baixar" (`evidence/f2-updater`).
- Início: IP inválido barrado no card, consulta real registrada no histórico e Consulta SSE aberta
  pelo card (`evidence/f3-inicio`).
- Busca rápida: nenhum pixel branco na moldura após o recorte; erro só com texto; alturas 268 → 424
  → 406 dip (`evidence/f4-busca`).
- Card do SN com e sem serial, e três tamanhos de ícone (`evidence/f5-mkt`).

### Pendente registrado

- `CFG-005` (toggle "Comentários extras") fica para o próximo patch log: o que são os comentários,
  quais tipos, onde aparecem e default on/off ainda não foram definidos.

## 2.3.0 — 25/11/2026

**Resumo.** Três entregas que tiram trabalho manual de quem instala e de quem usa o HUB em máquina de
terceiro: (1) um **instalador `.exe`** com o wizard padrão do Windows, que baixa o pacote publicado,
confere o SHA-256 e cria os atalhos; (2) a **lista de NMs passa a ser descoberta sozinha** — sem a
chave no `config.local.json`, o app procura a pasta compartilhada da equipe, e quando não acha avisa
na tela em vez de ficar sem NM em silêncio; (3) **assinatura local dos scripts das ferramentas**, para
quando a política de execução do PowerShell (`AllSigned`) vem por GPO e o `-ExecutionPolicy Bypass`
não resolve. Nesta rodada do mesmo patch entram ainda: (4) o **ícone do executável embutido** no
binário, com gate que barra release com ícone genérico; (5) **janela principal de tamanho fixo** —
acabou o reflow a cada arrasto e a área branca que aparecia ao esticar; (6) **clique da bandeja
configurável**, **SEM SN sem valor solto**, **host do inventário e lista de NMs editáveis na própria
ferramenta** e **busca da Consulta SSE priorizando sigla**.

### Adicionados

- **Instalador `AnalistaHub-Setup-<versão>.exe` (INST-001)** — wizard MUI2 em pt-BR com 5 páginas
  (boas-vindas, destino, opções, progresso, conclusão). Não embute o aplicativo: baixa o `.zip` do
  canal, confere `sha256` **e** tamanho do manifesto antes de gravar qualquer arquivo, e extrai na
  pasta escolhida. Dois modos no **mesmo** `.exe`: elevado → `C:\Program Files\Analista Hub` (todos os
  usuários); sem elevação → `%LOCALAPPDATA%\Programs\Analista Hub` (só para mim). Menu Iniciar é
  sempre criado; área de trabalho e barra de tarefas são checkboxes na mesma etapa (o pin é
  *best-effort*, e a conclusão ensina a fixar à mão quando o Windows recusa). Desinstalador registrado
  em *Aplicativos e recursos*, que **preserva** `%LOCALAPPDATA%\AnalistaHub` salvo se o usuário marcar
  a opção de remover. Linha de comando: `/S /D=<pasta>`. Build sem administrador e sem Visual Studio
  (`build\build-installer.ps1`, NSIS 3 portátil baixado uma vez).
- **Descoberta automática da lista de NMs (NET-005)** — ordem: `sse-rede.path` → `sse-rede.candidatos`
  (lista) → variável `ANALISTAHUB_SSE_REDE` (arquivo **ou** pasta) → `<app>\data\sse-rede.local.json` →
  `%LOCALAPPDATA%\AnalistaHub\sse-rede.local.json`. Cada candidato é **validado** antes de ser aceito
  (JSON, `k`/`uf`, linhas de acesso); candidato inválido é registrado e o próximo é testado. A
  descoberta tem orçamento de tempo (700 ms por candidato, 1,5 s no total) para a janela abrir mesmo
  com o share fora do ar, e a origem efetiva aparece na página da ferramenta, no ⚙ do painel e no
  `--check-tools`. Botão **Recarregar dados** relê sem fechar o app (`SseCatalog.Reload`).
- **Assinatura local das ferramentas (SIG-001)** — o app (ou o instalador, no modo todos os usuários)
  cria um certificado de assinatura de código com chave **não exportável**, ancora como raiz e
  publicador confiável no repositório do usuário (ou da máquina) e assina os `tools\*.ps1`. Roda no
  startup e assina só o que mudou; `--sign-tools [--force] [--machine]` faz o mesmo pela linha de
  comando. Estado em `%LOCALAPPDATA%\AnalistaHub\assinatura.json` e bloco *Configurações → Assinatura
  local* com o botão **Reassinar ferramentas**.
- **Ícone do executável embutido (PKG-001)** — `<ApplicationIcon>Assets\app.ico</ApplicationIcon>` no
  `.csproj`; `build\check-icon.ps1` extrai o ícone do PE e o `publish.ps1` **aborta** quando ele é o
  genérico (25 cores). Antes o ícone só existia em runtime (`AppWindow.SetIcon`), então Explorer e
  barra de tarefas mostravam ícones diferentes.
- **Clique esquerdo da bandeja configurável (CFG-004)** — Configurações → **Ícone da bandeja**, com os
  rótulos "Abrir janela principal" / "Abrir busca rápida" e descrição que muda junto. Padrão: janela
  principal. Duplo clique espelha a escolha; a ação é idempotente e uma guarda de 300 ms evita duas
  execuções. O tooltip do ícone acompanha o modo.
- **Casa na busca rápida (SQ-005)** — a lupa virou botão de casa ("Abrir janela principal"), acessível
  por Tab e com nome acessível; clicar fecha a busca e foca a janela principal.
- **Servidor do inventário pela UI (MKT-002)** — campo + **Salvar** + **Testar conexão** na página da
  ferramenta; grava `mkt-serial.host` e mantém `mkt-serial.url` coerente, com validação de IPv4/host
  e confirmação antes de substituir valor existente.
- **Importar a lista de NMs pela UI (SSE-002, absorve NET-002)** — botão **Importar
  sse-rede.local.json…** na página da Consulta SSE: valida o JSON, pede confirmação, guarda a lista
  anterior como `.bak` e recarrega. Diagnóstico: `--validate-rede` e `--import-rede [--force]`.
- **Atalho abre a ferramenta com o campo focado (UX-001)** — no modo "Aguardar input" o foco passou a
  ser garantido e registrado (`hud: … foco em campo-ip`), provado para `mkt-serial` e `mac-vendor`;
  `consulta-sse` continua abrindo o painel.

### Corrigido

- **Janela principal de tamanho fixo (UI-004)** — 1120×760 DIP (1400×950 px em 125 %), sem borda de
  redimensionar e sem maximizar; o conteúdo preenche a janela e acabou o branco puro que cobria até
  76 % da área ao esticar. Em 1366×768 o tamanho é limitado a 94 % da área útil. O retângulo real é
  guardado quando o DPI assenta e restaurado por um vigia de 300 ms se algo o mudar (cobre Win+↑).
- **SEM SN limpo (MKT-001)** — o aviso mostra **SEM SN** (azul) e `<IP> · Não registrado`; nenhum `0`
  solto e **nada é copiado** para a área de transferência nesse estado (o valor anterior é
  preservado). O vocabulário vem do manifesto (`output.zeroValue`).
- **Botões de erro (MKT-003 / MAC-001)** — IP inválido e "Endereço localmente administrado" não
  mostram mais "Copiar detalhe" (nem "Tentar de novo", no MAC); sobra a ação **Fechar**, e a faixa
  ocupa o lugar da lista para caber inteira.
- **Ranking da Consulta SSE (SSE-001)** — termo com cara de sigla (2–5, maiúsculo, sem espaço/dígito)
  prioriza a SIGLA: `ITA` traz ITATIBA/ITAARA/ITAPUCA/ITATI antes dos nomes que contêm "ita". Busca
  por nome completo inalterada. Diagnóstico: `--search-sse <termo> [--limit N]`.

### Decisão registrada — Program Files × atualização automática (§8)

Escolhida a opção **A**: no modo *todos os usuários* o instalador concede **Modify** ao grupo `Users`
na pasta do aplicativo (`icacls … /grant *S-1-5-32-545:(OI)(CI)M`). Sem isso a atualização automática
recusava a pasta (`UpdateService` responde "peça ao instalador para atualizar") e o modo Program Files
quebrava a atualização diária que hoje funciona no portátil. O efeito colateral está declarado em
`docs/INSTALADOR.md`: qualquer usuário do grupo `Users` pode alterar os arquivos da pasta — a proteção
"outros usuários não mexem" deixa de valer, e quem precisa dela deve usar o modo *só para mim*.

### Verificado (comando e resultado real)

- `build\build-installer.ps1 -Version 2.2.1` → `dist\setup\AnalistaHub-Setup-2.2.1.exe`, ProductName
  `Analista Hub`, ProductVersion `2.2.1`, sem admin.
- Instalação silenciosa `/S /D=<pasta>`: extraiu, criou atalho do Menu Iniciar, gravou a chave de
  desinstalação; `sha256` adulterado → **exit 2**, log `ERRO: hash nao confere com o publicado` e
  **nada gravado** no destino; desinstalação removeu pasta + atalho + registro e **preservou**
  `%LOCALAPPDATA%\AnalistaHub`.
- `--test consulta-sse taguatinga` com `sse-rede.candidatos` apontando primeiro para UNC inexistente e
  um JSON quebrado, depois para a pasta boa: usou o terceiro candidato (NM de teste), registrou os
  dois primeiros com o motivo, em 833 ms.
- Share fora do ar **sem** arquivo local: base pública, `rede_interna` = "lista de NMs inacessível —
  usando base pública (…)" em 598 ms.
- `--sign-tools`: `Get-AuthenticodeSignature` = **Valid** nos dois scripts reais; segunda execução
  "nenhum precisava"; arquivo alterado à mão foi reassinado sozinho; `--sign-tools` com política
  `Restricted` devolve `politica_bloqueia` (exit 1) sem tentar assinar; `ExportPolicy=None` e
  `ExportParameters` recusado (chave não exportável).
- **Instalador 2.3.0** — release `v2.3.0` publicada pelo workflow (tag → publish → gate → Setup →
  release). Setup baixado do release com `sha256` conferido
  (`053a60ed7cfa92954bd753b63cd107ecaed0a072f8eb7bb0ad6e43249c4b47f1`) e instalado em silêncio
  (`/S /D=<pasta>`): download de **86.213.904 bytes** conferido contra o manifesto, `tar` exit 0,
  `AnalistaHub.exe` presente com versão `2.3.0+dc3e81b`, atalho no Menu Iniciar; o desinstalador
  removeu pasta e atalho.
- **Bug do download corrigido no caminho** — o `Rodar` do `.nsi` devolve a **saída** do comando, não
  o código de saída; o loop comparava a mensagem do `curl` (`curl: (28) …`) com `"28"` e abortava na
  primeira transferência parcial, sempre com "download incompleto". `RodarCodigo` passou a devolver o
  código (e a saída vai para `%TEMP%\AnalistaHub-Setup.log`).
- Script novo sob `-ExecutionPolicy AllSigned`: **PSSecurityException** antes de assinar, roda depois
  (`script executou`).
- **PKG-001** — `check-icon.ps1` no `dist` 2.2.1: `cores=24, ok=false` (exit 1, ícone genérico); no
  build novo: `cores=138, ok=true` (exit 0) após `-t:Rebuild`.
- **UI-004** — antes (dist 2.2.1): conteúdo travado em ~1112×676 e branco puro de 6,45 % a 75,67 %
  ao crescer; depois: janela 1120×684, `WS_THICKFRAME`/`WS_MAXIMIZEBOX` ausentes, **0,28 % de branco
  puro**, `SC_MAXIMIZE` revertido em ≤ 300 ms (`evidence/ui-004-fixo-0453aed8-20261125_1435`).
- **CFG-004** — `--tray-click` com `"search"` → `ShowHud: visivel=True`; com `"window"` →
  `ShowMainWindow: hwnd=… visivel=True`. Captura do bloco "Ícone da bandeja" com os dois rótulos e
  sem "Ativado/Desativado"; UIA do interruptor: `ControlType.Button, Toggle=Off` (padrão).
- **SQ-005** — UIA `Invoke` no botão "Abrir janela principal" da busca → log `hud: casa clicada` +
  `ShowMainWindow`, e a HUD fecha (1 janela com título "Analista Hub" depois do clique).
- **MKT-001** — fixture devolvendo `value:"0"`: cartão com **SEM SN** azul, `10.0.0.1 · Não
  registrado`, rodapé "somente aviso" e clipboard ainda com a sentinela `SENTINELA-NAO-MEXER`.
- **MKT-003 / MAC-001** — UIA na HUD: `Tentar de novo` achados=0, `Copiar detalhe` achados=0;
  capturas com a faixa inteira e o botão **Fechar**.
- **MKT-002** — UIA digitou `999.999.999.999` → "IPv4 inválido…"; `10.0.0.1` → "Já configurado como
  …, clique em Salvar de novo"; 2º clique gravou `host=10.0.0.1` e
  `url=http://10.0.0.1:3113/api/auth_ep`; **Testar conexão** respondeu "sem resposta …:3113" em 3 s.
  `config.local.json` original restaurado ao fim.
- **SSE-002** — `--validate-rede` válido → `ok=true, 1 cidade`; inexistente → `ok=false` (exit 1);
  `--import-rede` sem `--force` → recusa; com `--force` → copiou e o `--check-tools` passou a ler
  **1 cidade**; lista original (161) restaurada.
- **SSE-001** — `--search-sse ITA` (250 resultados): topo ITA(SC, nome exato), ITATIBA, ITAARA,
  ITAPUCA, ITATI, ITANHAÉM; `sao paulo` → SPO primeiro; `taguatinga` → TAGA; `ALUMINIO` → AMIO.
- **UX-001** — `--tool-hotkey mkt-serial` → `campos abertos, foco em campo-ip`; `mac-vendor` →
  `foco em campo-mac`.

### Limites deste patch

- O `.exe` do app e o Setup continuam **sem assinatura Authenticode** → SmartScreen mostra "aplicativo
  não reconhecido". Fica para o item 5 do Patch Request 2.3 (certificado de CA).
- A assinatura local **não** é controle de segurança: qualquer processo do mesmo usuário pode assinar
  o que quiser com a mesma âncora. Ela satisfaz a política de execução, não prova autoria.
- Modo *todos os usuários* (Program Files) **não foi testado** nesta máquina: exige elevação, e a
  política de domínio não a concede ao usuário. O caminho `--sign-tools --machine` existe e está
  documentado, mas roda sem prova de execução.
- O modo `AllSigned` foi simulado com `-ExecutionPolicy AllSigned` no processo; falta validar em
  máquina com GPO equivalente (é o cenário real do `mac_vendor.ps1` bloqueado no 2.3).
- **DPI 125 %** da janela de tamanho fixo: medido no monitor 2 — 1400×950 px, **0,31 % de branco
  puro**, `SC_MAXIMIZE` revertido pelo vigia em ≤ 300 ms, e o retângulo é adotado ao trocar de
  monitor (`evidence/ui-004-fixo-dpi/`). Falta 150 %/200 %, que esta máquina não tem.
- **R7 (dívida antiga, não deste patch)** — `SC_CLOSE` (o caminho do Alt+F4 com a janela em foco)
  fecha a janela tanto no 2.2.1 quanto no 2.3; o app segue vivo na bandeja e reabre. O
  `test-janela-branca.py` cai nesse caminho quando não consegue focar e reporta `sobreviveu=False`.

## 2.2.1 — 24/11/2026

**Resumo.** Correções de invocação e de mensagem, mais duas mudanças pedidas no patch: o atalho da
ferramenta passa a ter comportamento explícito por ferramenta (abrir pedindo o valor ou consultar
direto a área de transferência), e o conceito de *gatilho* (`:mkt`, `:sse`) saiu do produto — a
ferramenta é encontrada pelo nome na busca ou pelo próprio atalho. O pacote também leva o **ping do
destino (NET-001)** da rodada 2.2, que não teve release própria (ver seção 2.2 abaixo).

### Corrigido

- **Consulta SSE pela busca rápida (SQ-004, P0)**: ciclar com ↑↓ a partir de "SN da RB pelo IP" e
  confirmar com `Enter` mandava a Consulta SSE para o caminho de execução de script e devolvia
  `Script da ferramenta não encontrado:` — truncado, porque ela é base local e não tem script.
  Agora ela fica só destacada na lista, o foco volta à busca e o `Enter` abre o painel.
  Verificado com `--hud "SN da RB" --fill 10.0.0.1 --cycle consulta-sse --submit` em 3 execuções:
  `fica na seleção (dataset ou sem campo)` + `ConsultaSse.ShowPanel: 30 resultado(s)`, sem linha de
  execução no histórico.
- **Mensagem duplicada no SN da RB pelo IP (NET-004)**: com IP inválido o analista via o popup do
  próprio script **e** um aviso "Não foi possível"; o detalhe vinha do fim de `%TEMP%\mkt_serial.log`
  sem marca de início, então citava a consulta anterior (`IP 255.255.255.252 sem SN (retorna 0)` para
  um IP nunca digitado — confirmado no histórico real). Agora: uma mensagem só (`Erro de consulta` +
  motivo), IP inválido recusado **antes** de executar e log lido apenas a partir da linha em que a
  execução começou. Verificado nos casos vazio, malformado e válido sem SN, com captura por HWND do
  aviso e histórico com a origem.
- **`0` sem contexto**: `0` é resposta, não erro. O aviso passou a mostrar `<IP> sem SN` (texto vindo
  do script) em vez de um zero solto, e a falha usa o cartão de alerta — antes ia pelo componente de
  sucesso, com ícone verde.
- **"Verificar conexão" em erro de digitação**: o botão passou a aparecer só em falha de rede.

### Adicionados

- **Comportamento do atalho por ferramenta (CFG-003)**: `Aguardar input` (padrão) ou
  `Consultar direto`, gravado em `settings.json` (`ShortcutBehavior`). Em *Consultar direto* a área
  de transferência é lida **no momento do atalho**; vazio/inválido cai para *Aguardar input* com um
  único aviso. Feedback `Consultando <valor>…` antes do resultado e histórico com a origem
  (`atalho/consult`, `atalho/ask`, `hud`, `painel`), mascarando campos declarados `sensitive`.
  Verificado: `ask` abre os campos sem executar; `consult` executou e gravou `origem: "atalho/consult"`.
- **Diagnósticos**: `--cycle <id>` (cicla até a ferramenta pelas mesmas setas) e `--tool-hotkey <id>`
  (dispara o atalho pelo caminho de produção). Os timers de diagnóstico ganharam referência forte: o
  `--submit` de 3800 ms não disparava em parte das execuções por coleta do GC.

### Removidos

- **Gatilho de ferramenta (CFG-002, breaking)**: campo na página da ferramenta, `trigger` nos
  manifestos, `TriggerPolicy`, `TriggerOverrides` em `settings.json` e `--set-trigger`. Configuração
  antiga carrega sem erro — o log registra `migração 2.2.1: N gatilho(s) de ferramenta ignorado(s)` e
  a primeira gravação limpa o arquivo. Verificado com o `settings.json` real (3 gatilhos): reescrito
  sem o campo e **sem nenhuma outra diferença**. `--check-tools` passou a recusar manifesto que ainda
  declare `trigger` (verificado: `ok:false`, exit 1; volta a `ok:true` sem o manifesto).
- **`legacyErrorPopup`** nos dois manifestos: `mkt_serial.ps1` e `mac_vendor.ps1` ganharam `-Mode hub`
  (JSON `{status,value,detail}`) — sem popup próprio e sem escrever erro como se fosse valor.
- **Serial real no `SPEC.md`** trocado por valor mascarado: o repositório é público.

### Limitações desta rodada

- "IP válido **com** SN" não foi executado (não há IP de inventário conhecido nesta máquina); o
  caminho é o mesmo do "sem SN", que foi provado.
- A gravação da preferência pelo clique no radio da tela não foi exercitada (WinUI não dispara
  `Click` sintético); leitura e persistência foram provadas pelo arquivo e pelo comportamento.
- `docs/REGRAS-DE-FERRAMENTA.md` R1/R2 reescritos: a unicidade de código curto deixou de existir.

## 2.2 — integrado no 2.2.1 (não publicado separadamente)

> Esta rodada de trabalho entrou no pacote **2.2.1**; não existe release v2.2.0.

**Resumo.** O campo de IP passa a pingar o destino enquanto o analista digita: uma linha com a latência
ao lado do campo e os dois últimos retornos no aviso de resultado. O ping é feito pela API do Windows —
nenhum processo é criado, então cancelar não deixa `ping.exe` órfão —, espera 400 ms depois da última
tecla, recomeça a cada edição e para sozinho depois de 100 disparos, para não virar tempestade de ICMP.

### Adicionados

- **Ping do destino (NET-001)**: campo de IP com `"ping": true` no manifesto (hoje o `:mkt`) mostra a
  latência ao lado do campo com opacidade 75% e leva os 2 últimos retornos para o aviso de resultado.
  Debounce e timeout configuráveis em Configurações → **Ping do destino**.
  Verificado com `--ping-sim --debounce 400` (debounce medido em ~412 ms, 1 eco cancelado por edição,
  trava em 100/100 com mensagem), `--ping 127.0.0.1 --count 2` (ICMP real, 0 ms) e captura por HWND
  das duas telas (HUD com `0 ms` e aviso com `ping · 0 ms · 0 ms`).
- **`--ping` e `--ping-sim`**: diagnóstico de ICMP real e da política de debounce/cancelamento/limite,
  este último com emissor falso (não depende de rede).
- **`docs/SUBFERRAMENTA-PING.md`** + regra **R14** em `docs/REGRAS-DE-FERRAMENTA.md`; gate
  `--check-tools` passa a recusar `ping` declarado fora de campo de IP.
- **Diagnóstico de tela**: `--hud <id> --fill <valor|a|b> [--submit]` preenche o campo (ou simula
  edições) e executa pelo mesmo caminho do Enter — prova a UI sem teclado sintético.

## 2.1 — 24/11/2026

**Resumo.** Esta versão tira o último resto de dependência do Espanso e prepara o projeto para ser
público. As ferramentas passam a viver dentro do próprio HUB (`tools/`), com um script ao lado do manifesto; a Consulta SSE deixa de carregar dado de rede interna na base versionada e passa a ler esses dados de um arquivo local; endereços de serviço e caminho de cofre saem dos manifestos e vão para a configuração da máquina. Na tela, a busca rápida para de repetir texto, a consulta abre limpa (sigla e estado primeiro) e o atalho global não deixa mais o usuário sem atalho quando o Windows
recusa a combinação escolhida.

### Adicionados

- **Scripts dentro do projeto**: `src/AnalistaHub/tools/*.ps1`, ao lado do manifesto; o campo `script` traz só o nome do arquivo e o app resolve na pasta da ferramenta.
- **Ícone por ferramenta**: campo `icon` aceita arquivo `.ico`/`.png` na pasta da ferramenta, com o glifo como reserva. Vale para barra lateral, título da ferramenta e lista da busca.
- **Configuração local**: `%LOCALAPPDATA%\AnalistaHub\config.local.json`, com `config.example.json` versionado; manifestos usam `${CFG:chave}` para endereço de serviço, url de validação e cofre.
- **Consulta SSE — dados extras** (menu ⚙ no painel **e** bloco na página da ferramenta): registro de NM por cidade, informação de fonte, resumo da base e **resultados por busca** (padrão 30, de 10 a 500).
- **Busca rápida — ocultar contagem** de ferramentas no rodapé (Configurações).
- **Base pública × rede interna**: `data/sse-cidades.json` (5.577 municípios, versionado) +
  `sse-rede.local.json` (161 cidades com NM · OLT · VPN, local e fora do git).
- **Comandos de diagnóstico**: `--try-hotkey <combo>`, `--hud [id]`, `--check-tools` passa a devolver `avisos` (o que falta de configuração local).
- **Regras permanentes** em `docs/REGRAS-DE-FERRAMENTA.md`: R9 (onde mora o script), R10 (ícone), R11 (troca de atalho transacional), R12 (descrição é frase, não painel de status).
- **Gate de publicação** ampliado: script fora da pasta da ferramenta, referência a `espanso`,
  ícone ausente, descrição com metadado e gatilho duplicado **bloqueiam** a publicação.
- **Higiene de pacote**: `publish.ps1` e `package-release.ps1` removem cache de token (JWT), cache de OUI, logs e backups antes de gerar o pacote.
- **`AGENTS.md`**: regra de reler o arquivo do disco antes de editar e preservar rótulos do usuário.

### Corrigido

- **Atalho global não ficava salvo ao abrir nova instância.** Causa real: a troca desregistrava o
  atalho antes de tentar o novo; quando o Windows recusava (outro programa já usa), o app ficava sem atalho nenhum e a mensagem dizia que o anterior continuava valendo. Agora a troca é transacional, o erro do Windows é traduzido, a gravação é atômica (temporário + troca) e o app relê o disco para confirmar.
- **Janela em branco ao voltar pelo ícone**: fechar a janela destruía o host XAML e qualquer janela
  recriada saía em branco. A janela principal não tem mais X (o fechamento real é pelo botão lateral ou pelo menu do ícone) e, se a janela morrer, o app reinicia o processo.
- **Busca rápida repetia a descrição** no rodapé ao abrir os campos e **ecoava o clipboard** na dica
  (`• agora: …`) — origem do campo duplicado que apareceu em `:mkt`, `:macv` e `:sse`.
- **Consulta SSE**: `refine a busca` saiu do rodapé; resumo da base, fonte e "somente cadastro · sem NM" passaram a ficar ocultos por padrão.
- **Catálogo**: arquivos de cache que nascem em `tools/` (`mkt_serial_token.json`, `mac_vendor_cache.json`) apareciam como "ferramenta com problema"; agora são ignorados.
- **Junção da rede interna** era por nome e colidia entre municípios homônimos de UFs diferentes (dava 160 cidades e 184 com NM); passou a usar nome + UF e voltou a 161 / 181.
- **Diagnóstico visual**: capturas por coordenada liam a janela de outro programa; passou a usar
  captura por janela (`PrintWindow`), imune a z-order.

### Removidos

- **Dependência do Espanso**: nenhum caminho `%APPDATA%\espanso` no catálogo. Os originais ficaram guardados em `%APPDATA%\espanso\scripts\_migrados-para-o-hub-20261124\` (recuperáveis), e os gatilhos `:mkt`/`:macv` **do Espanso** deixaram de funcionar por decisão do usuário.
- **Identificadores de infraestrutura** dos arquivos versionados: endereço do inventário, url de
  validação, caminho do cofre, nome da empresa nos rótulos e nomes de NM/OLT/VPN.
- **Caminho do cofre no script**: `mkt_serial.ps1` lê `$env:ANALISTAHUB_COFRE`; o HUB passa usuário e senha por variável de ambiente.
- **`-SkipScripts` no CI**: os scripts agora são versionados, então o gate do runner valida que eles
  existem.

### Como verificar

```powershell
& .\dist\AnalistaHub\AnalistaHub.exe --version                     # 2.1.0
& .\dist\AnalistaHub\AnalistaHub.exe --check-tools                 # ok + avisos vazios
& .\dist\AnalistaHub\AnalistaHub.exe --try-hotkey "Ctrl+Alt+F9"    # diz se a combinação está livre
& .\dist\AnalistaHub\AnalistaHub.exe --test mac-vendor "F4:8E:38"  # Dell Inc.
& .\dist\AnalistaHub\AnalistaHub.exe --sse sao                     # consulta com 30 resultados
```

### Decisões e limites

- O rótulo **`SIGLA ANATEL`** foi mantido (pedido do usuário para não alterar).
- O histórico do git foi reescrito nesta versão para remover os identificadores antigos; clones
  anteriores precisam ser refeitos.
- Endereços internos continuam existindo **apenas** na máquina do analista
  (`config.local.json` e `sse-rede.local.json`) — nem no repositório, nem no pacote publicado.
