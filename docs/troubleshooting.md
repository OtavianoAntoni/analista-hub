# Diagnóstico de instalação e de ferramentas

Como responder a "a ferramenta não funciona nesta máquina" sem adivinhar. Vale para o suporte e
para quem publica a release.

## 1. O comando de diagnóstico: `--check-tools`

`AnalistaHub.exe` é um executável de janela (WinExe): chamado do `cmd` ele **não imprime nada**, porque
não herda o console. O jeito certo é redirecionar a saída:

```powershell
$exe = "$env:LOCALAPPDATA\Programs\Analista Hub\AnalistaHub.exe"   # ou onde estiver instalado
$p = Start-Process $exe -ArgumentList '--check-tools' -Wait -PassThru `
       -RedirectStandardOutput "$env:TEMP\check-tools.json"
"exit: $($p.ExitCode)"
Get-Content "$env:TEMP\check-tools.json" -Raw
```

- **exit 0** = catálogo utilizável · **exit 1** = há problema (a lista vem em `problemas`).
- A saída é sempre gravada também em `%LOCALAPPDATA%\AnalistaHub\cli-last.json` — use quando o
  stdout se perder (é a reserva que o próprio `build/check-tools.ps1` usa).
- Não precisa fechar o HUB: argumentos de CLI são tratados antes da trava de instância única.
- Para a máquina do usuário final existe o duplo clique **`Diagnostico AnalistaHub.cmd`**, que coleta
  isso mais o conteúdo das pastas, a assinatura de cada `.ps1` e o log do instalador num `.txt`.

## 2. As duas pastas `tools/`

| Pasta | Papel | Quem escreve |
|---|---|---|
| `<instalação>\tools` | catálogo que veio no pacote | instalador / atualizador |
| `%LOCALAPPDATA%\AnalistaHub\tools` | catálogo **do usuário**, sobrepõe o instalado por `id` | o próprio analista |

Um manifesto na pasta do usuário **substitui** o instalado de mesmo `id`
(`ToolCatalog.cs`). Desde a 2.4.1, se esse manifesto estiver quebrado (por exemplo, sem o `.ps1` ao
lado) o HUB **ignora o do usuário e usa o instalado**, e mostra o aviso:

> Aviso do catálogo — ignorei o manifesto da pasta do usuário (`…`): script não encontrado: `…`. Usei o
> manifesto instalado (`…`).

## 3. Sintomas e causa

| Sintoma | Causa provável | O que fazer |
|---|---|---|
| Card "com problema": `script não encontrado: …\tools\mac_vendor.ps1` | o `.ps1` não está no disco (não veio no pacote, ou foi removido depois) | rodar o `.cmd` de diagnóstico; conferir o histórico do antivírus; reinstalar |
| O `.json` existe e o `.ps1` não, logo após instalar | agente de endpoint/antivírus removendo `.ps1` (caso de campo de 02/12) | pedir ao TI exceção para `<instalação>\tools\*.ps1`; `--check-tools` confirma |
| `assinatura: politica_bloqueia` | GPO proíbe scripts PowerShell (`MachinePolicy`/`UserPolicy`) | só o TI resolve; reinstalar e assinar não adiantam |
| `assinatura: invalida`/`somente_leitura` | assinatura precisa ser refeita ou a pasta é somente leitura | `AnalistaHub.exe --sign-tools` / instalar no perfil do usuário |
| `configuração local ausente: <chave>` (aviso) | `config.local.json` sem a chave do serviço | Configurações → Configuração local |
| Duas pastas `tools/` com o mesmo manifesto | sombreamento (acima) | remover o manifesto da pasta do usuário |

`Restricted` **local** não é bloqueio: o HUB chama o PowerShell com `-ExecutionPolicy Bypass`, que
sobrepõe o padrão do Windows. Só política de GPO é inviolável.

## 4. Antes de publicar: o pacote tem os scripts?

O gate de catálogo roda na **pasta** publicada, antes de zipar — ele nunca vê o zip. Desde a 2.4.1
existe um segundo gate, no CI, que abre o zip final:

```powershell
powershell -ExecutionPolicy Bypass -File build\check-package.ps1 -Zip dist\release\AnalistaHub-<versao>-win-x64.zip
```

Ele exige, para cada `tools/*.json`, o script que o manifesto declara (ou a base, no caso de
`kind: dataset`), e que `AnalistaHub.exe` esteja na raiz. Exit 0/1.

O instalador também confere depois de extrair: grava no log
(`%TEMP%\AnalistaHub-Setup.log`) quantos `.ps1` chegaram ao destino e o resultado de
`--check-tools`; se as ferramentas não estiverem íntegras, avisa na tela em vez de dizer que a
instalação "deu certo".

## 5. Caso de campo (02/12/2026)

Instalação limpa em `%LOCALAPPDATA%\Programs\Analista Hub`, pacote `2.4.0` com `sha256` correto,
`tar: exit=0` no log — e `tools/` com apenas os três `.json`. O mesmo zip, extraído com o mesmo
`tar.exe` em outra máquina, entrega os dois `.ps1`. Conclusão: o pacote estava íntegro; os arquivos
foram removidos **no host**. Foi o que gerou: o gate de pacote no CI, a conferência no instalador e o
aviso de "manifesto do usuário ignorado".
