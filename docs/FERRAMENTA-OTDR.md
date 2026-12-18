# Ferramenta Curvas OTDR (painel próprio)

Ferramenta do tipo **`kind: "panel"`** (OTDR-001), no mesmo molde do VSC Log Monitor: não executa
script e não usa rede. Ela abre uma janela do próprio HUB que lê curvas OTDR no formato
Bellcore/Telcordia (`.sor`) e mostra data de medição, parâmetros, eventos e o traço.

Arquivos:

| Arquivo | Papel |
|---|---|
| `src/AnalistaHub/tools/otdr.json` | manifesto (`id: otdr`) |
| `src/AnalistaHub/Services/OtdrSor.cs` | engine: leitura do `.sor` e catálogo de colunas |
| `src/AnalistaHub/Views/OtdrWindow.xaml(.cs)` | janela + `OtdrController` |
| `src/AnalistaHub/Views/ToolPanels.cs` | porta única de abertura (`OtdrToolId`) |
| `src/AnalistaHub/Services/SettingsService.cs` | `OtdrColumns`, `OtdrClockUtc`, `OtdrLastFolder` |
| `src/AnalistaHub/App.xaml.cs` | flags de estado `--otdr-panel` e `--otdr <caminhos>` |
| `src/AnalistaHub/Cli.cs` | diagnóstico sem interface `--otdr-scan` |

---

## 1. Por que existe

Até aqui, para saber quando uma curva foi medida, qual o comprimento da fibra ou onde está a perda,
era preciso abrir o arquivo no STV (SORTraceViewer), uma curva por vez, e ligar as colunas ocultas
da lista. O painel responde em um só lugar: abre a pasta do cabo inteira, mostra uma linha por curva
com as colunas que o analista escolhe e o traço com os eventos da linha selecionada.

## 2. Estudo do STV (análise do executável)

Análise **estática** do `STV.exe`: strings, imports, informações de versão e os 20 formulários
Lazarus embutidos, decodificados do recurso binário (`TPF0`). O programa **não foi executado** e
**nenhum código foi copiado**: o leitor do HUB segue a norma pública do formato.

### 2.1 Identificação

| Item | Valor |
|---|---|
| Produto | SORTraceViewer 6.0.5.8 ("OTDR trace viewer"), © Vaygant Dmitry |
| Tecnologia | Free Pascal + Lazarus (LCL 3.4.0), Windows x64, binário único de 5,4 MB |
| Interface | em russo no formulário, com textos em inglês nas mensagens e nos relatórios |
| Dependências | só DLLs do Windows (user32, gdi32, comdlg32, winspool…), sem .NET e sem rede |

### 2.2 Janela principal (`TMainForm`)

| Área | Controle | Conteúdo |
|---|---|---|
| Lista de traços | `SGFiles` | colunas visíveis: ícone, **Traço**, **Comprimento (km)**; ocultas por padrão: **FiberID**, **Date**, **Wavelen** — ligadas por menu de contexto do cabeçalho (`PopupMenuHeaders`) e ordenáveis (`PopupSortMenu`, `MISortByDateTime`) |
| Gráfico | `PanelRUp` / `unitgraphpanel` | traço principal, todos, ou ida+volta; cursores A/B; zoom; LSA |
| Eventos | `GridEvents` | Tipo, Nº, Distância (km), Perda (dB), Reflexão (dB), Atenuação (dB/km), Comentário |
| Parâmetros | `SGParams1`, `SGHeaders1` | pares Parâmetro/Valor; o cabeçalho é editável (Salvar/Cancelar) |

### 2.3 Funções (menus e ações)

| Grupo | Funções do STV |
|---|---|
| Arquivo | abrir, abrir traço reverso, recentes/pastas recentes, salvar, salvar como, salvar tudo, salvar tudo em pasta, fechar, fechar tudo |
| Exibir | só o traço principal, todos os traços, ida+volta (modo bidirecional) |
| Eventos | adicionar/remover marca, propriedades do evento, analisar de novo, corrigir emenda, reflexão e inclinação, definir fim de fibra |
| Relatório | imprimir um/todos, **XLSX** de um traço (`Event_table.xlsx`) e detalhado (`Detail_OTDR_Report.xlsx`, "experimental"), relatório PTE |
| Ferramentas | ação em grupo (**trocar data**, fuso horário, renomear por nº de fibra, índice de refração), parâmetros, redução de ruído, edição visual, cortar traço, criar traço/cabo sintético, captura de tela |
| Importar | EXFO `.trc`, JDSU `.msor`, VIAVI `.csor`, Fluke `.tst` → `.sor` |

Limites da versão gratuita, presentes como mensagens no binário: sem XLSX de todos os traços de uma
vez, sem renomeação automática e sem trocar o índice de refração em grupo.

### 2.4 O que vai para o HUB e o que fica de fora

| Função do STV | No HUB |
|---|---|
| Lista de traços com colunas ligáveis | **sim** — com **todos** os parâmetros como colunas (§4) |
| Data/hora com escolha de fuso | **sim** — "Hora local (arquivo em UTC)" × "Como gravada no OTDR" |
| Tabela de eventos | **sim** |
| Parâmetros da curva | **sim** (só leitura) |
| Gráfico do traço | **sim** — até 6 curvas sobrepostas, eventos marcados, leitura km/dB sob o mouse |
| Exportar | **Copiar tabela** (colunas visíveis, cola no Excel) e **copiar** a aba aberta |
| Editar/salvar `.sor`, trocar data, reanalisar, corrigir eventos, reduzir ruído | **não** — o painel só lê; alteração de arquivo de medição fica no STV/software do OTDR |
| Importar `.trc`/`.csor`/`.tst` | **não** — formatos proprietários; exportar como `.sor` no equipamento |
| Ida+volta, cursores A/B, LSA, impressão | **não** nesta versão |

A barra de botões do STV (Criar, Abrir, Salvar, Fechar, Imprimir, Tabela, Zoom, Configurações,
Principal, Todos) **não é reproduzida**: a janela usa os controles e o tema do HUB.

## 3. De onde vêm os dados

```
Map        "Map\0" (só v2) · revisão u16 · tamanho u32 · nº de blocos u16 · (nome\0, revisão, tamanho)…
GenParams  idioma · cabo · fibra · tipo de fibra (v2) · λ nominal · origem · destino · código do cabo
           · condição · offset do usuário · operador · comentário
SupParams  fabricante · OTDR · S/N · módulo · S/N do módulo · software · outros
FxdParams  DTS u32 (s desde 1970, UTC pela norma) · unidade · λ real (0,1 nm) · pulsos (ns) ·
           espaçamento · nº de pontos · IOR (×1e-5) · retroespalhamento (×-0,1 dB) · médias ·
           tempo de média (v2) · faixa · limiares de perda, reflexão e fim de fibra
KeyEvents  por evento: nº · tempo de ida (0,1 ns) · inclinação · perda · reflexão · código (8 bytes)
           · comentário; no fim: perda total · ORL
DataPts    nº de pontos · fator de escala · pontos u16 (0,001 dB)
Cksum      CRC-16/CCITT de tudo o que vem antes
```

Na v1 os blocos não repetem o nome no início; na v2 repetem, e o leitor confere o nome antes de ler.
Distância de evento = tempo × c ÷ IOR. Comprimento da fibra = evento "fim de fibra" (código `xE…`) ou,
sem ele, o último evento. Atenuação média = perda total ÷ comprimento.

Leitura em três passos: Map no início; outros `Map\0` no arquivo (contêiner com várias curvas, como o
`.msor`); e, se o Map estiver ilegível, a busca direta do bloco `FxdParams` (só data e λ). Bloco
truncado vira **aviso**, não erro: a curva entra com o que foi lido.

## 4. O que a tela mostra

| Área | Conteúdo |
|---|---|
| Controles | **Abrir…** (SplitButton: a ação abre arquivos `.sor`/`.msor`, a seta oferece **Escolher pasta…**), **Colunas**, **Filtrar** (procura em todas as colunas visíveis), **Hora**, **Copiar tabela**, **Limpar**. Arrastar arquivos ou pastas para a janela também abre (OTDR-002) |
| Tabela | uma linha por curva; clique no título ordena (▲/▼); **clique direito no título oculta a coluna**; seleção múltipla com Ctrl/Shift; ⚠ no nome quando há aviso |
| Traço | curvas selecionadas sobrepostas (até 6, cores na legenda), eventos da primeira marcados em linha tracejada com o número, leitura `km · dB` sob o mouse |
| Abas | **Eventos** (tabela), **Parâmetros** (todos, agrupados, texto selecionável), **Avisos** (arquivos não lidos, blocos truncados, checksum) — **copiar** leva a aba aberta |

### 4.1 Colunas (OTDR-002)

Cada parâmetro da curva é uma coluna. O analista mostra ou oculta em **Colunas** (caixas agrupadas,
com **Todas** e **Restaurar padrão**) ou pelo clique direito no título. A escolha fica gravada em
`settings.json` → `OtdrColumns` e vale nas próximas aberturas. A ordem é sempre a do catálogo, e
**Arquivo** é fixa (sem ela a linha não tem nome).

| Grupo | Colunas (★ = visível por padrão) |
|---|---|
| Arquivo | Arquivo ★ (fixa) · Pasta · Curva nº · Formato · Checksum |
| Medição | Data/hora ★ · λ (nm) ★ · Pulso (ns) ★ · Faixa (km) · Resolução (m) · IOR · Retroespalhamento (dB) · Médias · Tempo médio (s) · Pontos · Unidade |
| Resultado | Comprimento (km) ★ · Perda total (dB) ★ · Atenuação (dB/km) · ORL (dB) · Eventos ★ · Maior perda (dB) · Pior reflexão (dB) |
| Identificação | Cabo ★ · Fibra ★ · Tipo de fibra · Origem (A) · Destino (B) · Código do cabo · Condição · Operador · Comentário |
| Equipamento | Fabricante · OTDR · S/N do OTDR · Módulo · S/N do módulo · Software |
| Limiares | Limiar perda · Limiar reflexão · Limiar fim |

Coluna nova = uma linha em `OtdrSor.Columns` e o valor gravado com `Put(t, "<chave>", …)` no leitor
do bloco: a tela, o filtro, a ordenação, o "Copiar tabela" e o `--otdr-scan` passam a ter a coluna.

### 4.2 Hora

Pela norma o DTS é UTC; o padrão converte para a hora desta máquina. Alguns OTDRs gravam a hora
**local** no campo; para eles, **Como gravada no OTDR** mostra o número sem conversão. A escolha fica
em `settings.json` → `OtdrClockUtc`. É o mesmo problema que o STV resolve com o seletor de fuso da
ação em grupo.

## 5. Como abrir

Busca rápida → "Curvas OTDR" → `Enter`; card da página Início; atalho da ferramenta. Tudo passa por
`ToolPanels.Open`, como o VSC Log. A janela tem tamanho fixo de 1120×720 DIP (UI-004) e não rouba o
foco quando aberta por flag de teste.

### 5.1 Leitor padrão de `.sor` (OTDR-006)

- **Candidato** (`SettingsService.OtdrLeitorPadrao`): liga no toggle da seção **Leitor padrão**
  (Configurações → Curvas OTDR). Grava em HKCU, sem administrador,
  `Software\Classes\.sor\OpenWithProgids` → `AnalistaHub.sor`, o ProgId com
  `shell\open\command = "<pasta>\AnalistaHub.exe" "%1"` e `Applications\AnalistaHub.exe`.
  O registro é **reescrito a cada abertura do HUB** — o atualizador troca a pasta (UPD-013) e o
  caminho gravado precisa acompanhar. O modo de teste nunca escreve no registro.
- **Padrão de fato**: desde o Windows 8 a escolha do usuário vive em `UserChoice`, com hash; nenhum
  programa pode gravar isso por fora. O botão **Tornar padrão no Windows…** chama
  `IApplicationAssociationRegistrationUI::LaunchAdvancedAssociationUI("AnalistaHub.sor")` — a tela
  do Windows já apontada para o HUB, onde o usuário confirma. Se o COM falhar, abre
  `ms-settings:defaultapps`.
- **Sugestão**: quando o HUB ainda não é o leitor padrão, a janela do OTDR mostra um banner discreto
  com **Ativar** e **Agora não**; "Agora não" cala até o HUB ser fechado (não grava preferência). A
  consulta é refeita a cada abertura da ferramenta.
- **Desligar o toggle** não apaga as entradas (decisão registrada); a **desinstalação** apaga
  (`DeleteRegKey`/`DeleteRegValue` no `AnalistaHub.nsi`), sem tocar em `UserChoice`.

### 5.2 Checagem rápida (OTDR-008)

Duplo clique no `.sor` (`"AnalistaHub.exe" "%1"`) e a flag `--otdr-check <caminho>` abrem a janela
pequena de checagem: **horário da curva** em destaque (**verde** se ≤ 48 h em relação ao relógio do
computador, **vermelho** se mais velha), nome do arquivo como subtítulo, botão **abrir OTDR** (sem
cor de destaque — exceção explícita ao UI-006) e a linha "baseado no relógio do computador". Fecha
com `Esc`, clique fora, botão Fechar ou X; várias curvas saem na mesma janela, uma abaixo da outra.
O log registra a classificação: `OtdrQuickCheck: 1 curva(s) de «…» · verde dd/MM/yyyy HH:mm:ss`.

## 6. Como verificar sem interface

```powershell
# mesma engine do painel, JSON com parâmetros, eventos e avisos
AnalistaHub.exe --otdr-scan "C:\Medicoes\CABO-01"
AnalistaHub.exe --otdr-scan F001_1550.sor F001_1310.sor --bruto

# instância de teste (regra 4: sem foco, fora da tela, captura por HWND)
$env:ANALISTAHUB_TESTE = 1
AnalistaHub.exe --otdr-panel
AnalistaHub.exe --otdr "C:\Medicoes\CABO-01"
```

`--test otdr` responde apontando o `--otdr-scan`, como o `--test vsc-log` aponta o `--vsc-scan`.

```powershell
# OTDR-002: prova a recepção de um arquivo/pasta solto na janela, sem arrastar o mouse de ninguém
AnalistaHub.exe --otdr-panel --otdr-drop "C:\Medicoes\CABO-01\F001_1550.sor"
```

O arrasto do Explorer é atendido pelo `FileDrop` (`Services/FileDrop.cs`): `DragAcceptFiles` liga
`WS_EX_ACCEPTFILES` e o `WM_DROPFILES` chega com um `HDROP`, lido por `DragQueryFile`. O `Drop` do
WinRT ficou como reserva — foi ele que estourou `COMException 0x80040064 (DV_E_FORMATETC)` em
`GetStorageItemsAsync` (log de 16/12 e 18/12), por isso o `RootGrid` não tem `AllowDrop`.

## 7. Verificação feita

Engine (`OtdrSor.cs`) compilada e executada no .NET 8 (via PowerShell 7) contra curvas geradas pela
norma, com Map, todos os blocos e checksum CRC calculado:

| Caso | Resultado |
|---|---|
| v2, 1550 nm, DTS 03/11/2026 17:45:12 UTC | `03/11/2026 14:45:12` (UTC-3), checksum confere |
| v2 e v1, 4 e 3 eventos | distâncias 0 / 4,200 / 9,876 / 12,345 km exatas; tipo de cada evento certo |
| parâmetros | λ, pulso, IOR 1,46850, retro -80,0 dB, faixa 20 km, resolução 2 m, perda total, ORL, cabo, fibra, G.652, origem/destino, operador, equipamento e limiares lidos |
| contêiner com 2 curvas | duas linhas (`1 de 2`, `2 de 2`), cada uma com seu λ e data |
| 1 byte alterado | **checksum não confere** (aviso, curva ainda lida) |
| arquivo cortado no meio do DataPts | curva lida sem traço + aviso do bloco truncado |
| arquivo que não é `.sor` | recusado: "não parece uma curva OTDR Bellcore (.sor)" |

Janela, `App.xaml.cs`, `Cli.cs`, `ToolPanels.cs` e `SettingsService.cs`: sintaxe C# conferida pelo
Roslyn e XAML bem-formado. **Não compilados nem abertos**: o WinUI só compila no Windows.

## 8. Pendente (antes de publicar)

1. `dotnet build -c Debug` e `AnalistaHub.exe --check-tools` verdes — **feito em 16/12/2026** (0 erros;
   gate: 5 ferramentas, 0 problemas; `--otdr-scan` na curva real FOCO7000).
2. Instância de teste com `--otdr <pasta>` e captura por HWND — **feito em 16/12/2026**
   (`evidence/otdr-panel/panel2.png`, 1120×720, 869 cores; estado vazio em `empty.png`).
3. **Curvas reais** de cada OTDR da equipe, comparadas com o STV:
   - hora (UTC × gravada) — §4.2;
   - comprimento e distância dos eventos — a conversão segue a norma e o pyOTDR; um fator 2
     errado apareceria como o dobro/metade da distância do STV;
   - eixo do traço (resolução) e escala dos pontos;
   - checksum: alguns fabricantes calculam diferente; se "não confere" aparecer em toda curva de um
     modelo, a coluna perde valor para ele.
4. `.msor` real da JDSU (o contêiner foi testado com arquivo sintético).
5. Entrada no `PATCHLOG.md` com a versão da publicação.

### 8.1 Curva real de 16/12/2026 (FOCO7000-T43F)

`JNE_NID RX.sor` (sha256 `75c2066c55512d5c…`), v2 rev 200, 1625 nm, 39.947 bytes: `Map` com 8 blocos,
`FxdParams` em 209, DTS `1797361240` = 15/12/2026 19:00:40 UTC → **16:00:40** na hora local (UTC-3);
`SupParams` = FOCO7000-T43F / S/N BMO2510140020021 / software G250424_01_RL; `KeyEvents` com 9 eventos
(8 não reflexivos + fim de fibra em 49,9436 km); comprimento 49,944 km, perda total 24,149 dB,
ORL 33,624 dB; checksum gravado **0x0000** (o equipamento não calcula) → coluna mostra
"não gravado pelo OTDR". `Cksum` tem 8 bytes (nome + CRC), como a v2 manda.

O que continua **sem prova** nesta curva: se o DTS é UTC de verdade (falta comparar com a coluna
**Date** do STV) e se as distâncias dos eventos batem com o STV.

## 9. Limites conhecidos (declarados)

- Só lê `.sor` (v1/v2) e `.msor`. EXFO `.trc`, VIAVI `.csor` e Fluke `.tst` aparecem em **Avisos**
  com a orientação de exportar como `.sor`.
- Não edita, não salva e não reanalisa: o que o OTDR gravou é o que aparece.
- Pastas são lidas sem subpastas.
- O traço desenha a primeira escala do `DataPts` (a que todos os OTDRs gravam); curvas com várias
  escalas ficam com as demais ignoradas.
- O script `otdr_data.ps1` do plano anterior **não é mais necessário**: a coluna Data/hora do painel
  e o `--otdr-scan` cobrem o mesmo uso.
