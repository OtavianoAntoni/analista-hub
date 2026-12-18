# Modo de teste — provar a UI sem interromper quem está trabalhando

O HUB é instância única e guarda preferências no perfil do usuário. Isso torna impossível "abrir uma
cópia para testar" sem mexer na sessão de quem está usando a máquina — e trazer a janela para frente
para capturar tela é justamente a interrupção que ninguém quer.

O modo de teste resolve os dois lados: **instância paralela, dados próprios, janela fora da tela**, e a
prova visual sai por captura de HWND (`PrintWindow`), que não depende de foco nem de z-order.

## Como ligar

```powershell
$env:ANALISTAHUB_TESTE = '1'
& .\AnalistaHub.exe --page settings
```

| Com `ANALISTAHUB_TESTE=1` | Efeito |
|---|---|
| pasta de dados | `%LOCALAPPDATA%\AnalistaHub-teste` (settings, histórico, caches, logs próprios) |
| mutex / sinal | `Local\AnalistaHub.SingleInstance.Teste` → roda **ao lado** do HUB do analista |
| atalho global e atalhos por ferramenta | não registram (não roubam `Ctrl+Alt+Space` de ninguém) |
| ícone de bandeja | não é criado |
| "O que mudou" no 1º início | não abre (não polui a captura) |
| título da janela | `Analista Hub (teste)` — distingue a janela na captura |
| posição | fora da tela (`-32000, -32000`, 1180×760), mas renderizando |

O modo **não** muda nada no build de produção: é ligado só pela variável de ambiente.

### Gesto que não dá para automatizar (janela na tela)

Para provar com a mão um gesto (arrastar um `.sor` do Explorer para a janela do `otdr`, por
exemplo), some `ANALISTAHUB_TESTE_TELA=1`:

```powershell
$env:ANALISTAHUB_TESTE = '1'
$env:ANALISTAHUB_TESTE_TELA = '1'
& .\AnalistaHub.exe --otdr-panel
```

Continua sendo a instância de teste (mutex, pasta de dados, sem bandeja e sem atalho global); só as
janelas nascem **na tela** e não em `-32000,-32000`.

## Capturar

```bash
python <skill desktop-ui-verification>/scripts/printwindow.py "Analista Hub (teste)" saida.png
```

Atalho que encadeia encerrar → subir → esperar → capturar (`build/capturar-teste.py`), sempre matando
**só** a instância de `bin\Debug` (a do dono roda de `dist\`):

```bash
python build/capturar-teste.py "Analista Hub (teste)" evidence/cfg007.png 2600 -- --page home --tool-hotkey vsc-log
```

O que vem depois de `--` são as flags do app (as da tabela abaixo).

- `PrintWindow(hwnd, PW_RENDERFULLCONTENT)` desenha a janela no nosso DC: funciona com a janela
  coberta **e fora da tela**, sem `SetForegroundWindow`.
- A saída traz `WxH cores=N`. `1–3` cores = branco/vazio; centenas = renderizado. **Nunca** julgue por
  captura de tela cheia (`ImageGrab` pega o que estiver por cima).
- Recorte por região do cliente para detalhe: `... saida.png 0 470 775 105 --zoom 2`.
- Alternativa quando o `printwindow.py` não estiver à mão: `computer_use` com `action='capture'` e
  `app='Analista Hub (teste)'` — também não rouba foco; use a árvore de acessibilidade como segunda
  testemunha.

## Navegar até o estado desejado (sem clique sintético)

Clique sintético em WinUI 3 não dispara `Click`, e `SendKeys` digita na janela de quem tem foco — que é
o analista. Use as flags de estado, que rodam depois do primeiro frame:

| Flag | Estado |
|---|---|
| `--page home\|settings\|<tool-id>` | janela principal na página pedida |
| `--extras on\|off` | liga/desliga os "comentários extras" (CFG-005) **antes** de montar a página |
| `--scroll <px>` | rola a página antes da captura (as páginas de ferramenta são mais altas que a janela) |
| `--sse [termo]` | painel da Consulta SSE, opcionalmente com o termo já digitado |
| `--accent-sim "#RRGGBB"` | força a cor de destaque do Windows (UI-006) **antes** de montar a janela — prova o token e o ajuste AA sem mexer na cor do Windows do dono |
| `--whatsnew-ui` | abre o diálogo "O que mudou" (resumo público) para captura (UPD-012) |
| `--md-preview <arquivo>` | abre o mesmo diálogo com um markdown qualquer — prova headings/código/link/HTML literal |
| `--query <termo>` | digita o termo na busca rápida pelo mesmo caminho da digitação (HUD) |
| `--preview-toast` | aviso flutuante de exemplo (cartão de resultado) |
| `--preview-update-toast` | aviso de atualização de exemplo (UPD-008: sem a legenda "fixo…") |
| `--tool-hotkey <id>` | dispara o atalho da ferramenta pelo caminho de produção — é o que prova bloqueio/redirect do CFG-007 com configuração vazia |
| `--vsc-panel` | abre a janela do VSC Log pelo `ToolPanels.Open` (prova o cabeçalho, VSC-002) |
| `--update-flow` | roda o fluxo de atualização como a tela o faz |

`--extras` é aplicado antes da janela existir: a página é construída na criação, então mudar o estado
depois não redesenharia nada. Duas flags no script (`-Flags '--extras,on'`) chegam como **uma** string
quando a chamada vem de outro processo — o `build/teste-ui.ps1` separa por vírgula.

Quando o estado não existir como flag, **crie a flag** (armando um `DispatcherQueueTimer` de ~900 ms) em
vez de partir para teclado/mouse sintéticos.

## Encerrar

```powershell
Stop-Process -Id <pid> -Force
```

Sempre encerre: instância esquecida segura o mutex de teste e contamina o próximo teste.

## Armadilhas

- **Não capture pelo título errado.** O HUB do analista e a instância de teste convivem na sessão; use
  `Analista Hub (teste)` (ou `--smallest` quando houver HUD).
- **Estado global é global.** O que é arquivo do Windows continua real na instância de teste: o toggle
  "Iniciar com o Windows" lê o `.lnk` da pasta Inicializar **de verdade**, e a lista de NMs vem da pasta
  de dados configurada. Isso é esperado — só não confunda com preferência do app.
- **Nada de `SetCursorPos`/`SetForegroundWindow`.** Os testes de janela antigos
  (`build/test-janela-branca.py`) mexem no cursor; use-os só quando o dono autorizar.
- **PrintWindow pode devolver frame intermediário**: se vierem partes faltando, espere 1–2 s e recapture
  antes de abrir defeito.
- **Instância de teste também assina os tools**: ela escreve `assinatura.json` na pasta de teste, não
  na do usuário — mas não aponte a instância de teste para a instalação publicada em uso.
