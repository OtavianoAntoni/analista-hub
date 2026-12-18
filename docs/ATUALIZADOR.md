# Atualizador — canais, diagnóstico e publicação

Doc de referência do canal de atualização depois do patch **2.5.3 (UPD-004 … UPD-008, UPD-011)**. O
comportamento normativo está em `SPEC.md` §7.2; aqui ficam o procedimento e o diagnóstico.

## 1. Como o app consulta

Cada canal é uma URL de **manifesto** (`latest.json`). A cadeia é tentada **em ordem**: o GitHub é o
primário e o GitLab só entra se o primário falhar (UPD-002) — não é corrida entre os dois, é
precedência.

| canal escolhido | GitHub (primário) | GitLab (fallback) |
|---|---|---|
| `main` | `https://github.com/<owner>/<repo>/releases/latest/download/latest.json` | `https://gitlab.com/<grupo>/<repo>/-/releases/permalink/latest/downloads/latest.json` |
| `beta` (ou outra branch) | `https://github.com/<owner>/<repo>/raw/beta/latest.json` | `https://gitlab.com/<grupo>/<repo>/-/raw/beta/latest.json` |

O MESMO canal vale para os dois provedores. O download é sempre um `.zip` com `sha256` publicado no
manifesto — canal não muda o caminho de verificação.

## 2. Onde o canal é gravado (e quem manda)

| ordem | lugar | quando vale |
|---|---|---|
| 1 | `settings.json` → `UpdateBranch` | escolha feita em Configurações → Atualizações |
| 2 | `config.local.json` → `updater.channel` | padrão da máquina; espelho da escolha da tela |
| 3 | `config.local.json` → `updater.branch` | chave antiga (até 2.4.1), só se as duas acima estiverem vazias |
| 4 | `main` | padrão de fábrica |

Trocar o canal na tela grava **os dois** arquivos (1 e 2) no mesmo gesto — é o que deixa o valor
verificável em `config.local.json` e impede os dois de divergirem.

> **Por que isso mudou:** até a 2.4.1 a ordem era a inversa (arquivo primeiro). Como o
> `config.example.json` versionado traz `"updater.branch": "main"`, quem copiou o modelo trocava o
> canal na tela e o app continuava consultando `main` — em runtime e depois de reiniciar.

## 3. Regras que o canal precisa respeitar

- **Pré-release só no canal que a publica.** No `main` um manifesto `-beta`/`-rc` é recusado; no `beta`
  é oferecido normalmente (ordenação SemVer: `2.5.0-beta.1 < 2.5.0`).
- **A versão publicada carrega o sufixo** (`2.5.6-beta.2`): o `latest.json` e a versão embutida no
  executável (`AssemblyInformationalVersion`) usam a mesma forma, então dá para manter o número e
  subir só o beta (`beta.1` → `beta.2`). Só o `VIProductVersion` do instalador continua numérico
  (4 números); o texto do Setup e o `ProductVersion` mostram o sufixo.
- **Sem rebaixamento silencioso.** Canal com versão anterior à instalada não baixa nada; a tela mostra
  a versão e o botão só instala depois de confirmação.
- **Troca de canal limpa o estado do canal antigo:** pacote baixado em `%LOCALAPPDATA%\AnalistaHub\update`,
  `PendingUpdateVersion`, `NotifiedUpdateVersion` e o resultado em cache.
- `UpdateFeedUrl` em `settings.json` (endereço fixo, legado) **desliga** a consulta por canal; o log
  avisa quando ele está presente.
- **Troca de pasta só com a pasta livre** (`UPD-013`). O `apply-update.cmd` só encosta na instalação
  se o rename atômico de `AnalistaHub` → `AnalistaHub.old` passar; se algum processo ainda usa um
  arquivo de dentro dela (inclusive uma instância reaberta durante a troca), tenta por até 60 s e
  então **aborta com a pasta intacta** (`exit /b 4`, log `pasta em uso ha 60s`). Enquanto a troca
  está agendada existe `%LOCALAPPDATA%\AnalistaHub\update\aplicando.lock`: com ele, o app não abre
  instância nova nem relança a si mesmo. Ele é apagado pelo script antes de abrir o app novo (e em
  todos os outros caminhos); órfão expira em 15 min. **Nunca** volte a fazer `robocopy` por cima da
  pasta viva: em 16/12/2026 isso deixou a instalação com metade de cada versão.
- **Asset publicado é imutável** (`UPD-011`). O pacote é self-contained e **não é reprodutível byte a
  byte**: cada build da mesma tag gera outro zip, de outro tamanho. A release tem quatro peças que
  precisam contar a mesma história — o zip, o `latest.json` do release, o `<zip>.sha256` e o
  `latest.json` da branch do canal — e elas só nascem juntas na mesma execução do `release.yml`.
  **Nunca** reenvie um asset à mão (`gh release upload --clobber`): o zip de um build com o manifesto
  e o `.sha256` de outro é exatamente o que quebrou o `v2.4.3` (o instalador baixava 85852601 bytes e
  esperava 86453998). Precisa republicar? Rode o workflow de novo (`workflow_dispatch`), que recria a
  release inteira.
- **Gate de coerência**: o job termina conferindo o que ficou publicado — `build/check-release.ps1`
  compara zip × manifesto do release × `.sha256` × manifesto da branch e **falha** se discordarem.
  Rodar à mão em qualquer release publicada:
  `powershell -File build\check-release.ps1 -Tag v2.4.3`.

## 4. Diagnóstico (sem abrir a tela)

```
AnalistaHub.exe --update-channels          canal efetivo, origem do valor e URL de cada provedor
AnalistaHub.exe --update-channels          (JSON: canal, origem, escolha_na_tela, canais[])
AnalistaHub.exe --set-channel beta         troca o canal gravando settings.json + config.local.json
AnalistaHub.exe --check-update             consulta de verdade: canal usado, URL, versão, rebaixamento
```

O `hub.log` (`Abrir log` em Configurações → Sobre) passa a registrar, em cada verificação:

```
update: canal «beta» — origem: Configurações
update: consulta «GitHub · beta» (GitHub) — https://github.com/<owner>/<repo>/raw/beta/latest.json
update: consulta «GitLab · beta» (GitLab) — https://gitlab.com/<grupo>/<repo>/-/raw/beta/latest.json
update: GET «GitHub · beta» — https://github.com/<owner>/<repo>/raw/beta/latest.json
update: canal «GitHub · beta» falhou — HTTP 404 em <url> — nenhum manifesto publicado nesse canal …
```

Leitura rápida das mensagens:

| mensagem | significa |
|---|---|
| `HTTP 404 em <url> — nenhum manifesto publicado nesse canal` | a URL está certa, mas o arquivo não existe: branch sem `latest.json` ou pipeline não publicou |
| `manifesto publica pré-release … — o canal main só instala versão estável` | manifest errado no canal errado |
| `publica X, anterior à instalada Y — rebaixamento bloqueado` | canal "atrás" da versão instalada (normal ao voltar de beta para main) |

## 5. Publicar uma versão no canal

O canal vem da **tag** (`.github/workflows/release.yml`):

```
git tag v2.4.2 && git push origin v2.4.2              # canal main  (release "latest")
git tag v2.4.2-beta.1 && git push origin v2.4.2-beta.1 # canal beta  (pré-release)
```

O job publica a release e grava o `latest.json` **na raiz da branch do canal**
(`main` ou `beta`). Branch `beta` precisa existir antes do primeiro beta.

### 5.1 Espelho GitLab (o fallback do app)

O release no GitLab **é automático** desde 16/12/2026: o próprio `.github/workflows/release.yml`,
depois do gate de coerência, espelha o que o GitHub publicou. O app lê o permalink
`…/-/releases/permalink/latest/downloads/latest.json`, que só existe depois de criar o release lá.

**Configuração, uma vez só:** criar um *project access token* no GitLab (scope `api`, role
**Developer** ou maior) e guardá-lo em GitHub → Settings → Secrets and variables → Actions →
`GITLAB_TOKEN`. A partir daí nenhum comando manual carrega token:

```
tag v2.5.5          → release no GitHub (primário) → job "Espelhar no GitLab" (canal main)
tag v2.5.6-beta.1   → pré-release no GitHub        → job "Espelhar manifesto do canal beta"
```

- **main:** o job roda `build/gitlab-release.ps1 -Version <x.y.z> -Ref <commit>`: baixa o zip do
  release do GitHub, confere o `sha256` contra o manifesto, sobe zip + `latest.json` (com a `url`
  apontando para o permalink do GitLab) no *generic package registry*, cria a tag no GitLab se ela
  ainda não existir (apontando para `-Ref`; no CI é o commit da tag), cria o release com *direct
  asset links* e verifica o permalink.
- **beta:** grava `latest.json` na branch `beta` do GitLab (é de lá que o app lê
  `/-/raw/beta/latest.json`); o pacote do beta continua no release do GitHub.
- **Sem o segredo** o release principal **não falha**: o job só avisa
  (`::warning::GITLAB_TOKEN ausente`) e o espelho é pulado.
- **Manualmente** (republicar uma versão que já existe, por exemplo depois de trocar o token):

```powershell
$env:GITLAB_TOKEN = 'glpat-...'      # scope api E role Developer no projeto
powershell -ExecutionPolicy Bypass -File build\gitlab-release.ps1 -Version 2.4.2
```

`-DryRun` mostra o plano sem escrever. O token nunca é impresso.

**Token:** scope não basta — o *role* do token no projeto precisa ser **Developer (30)** ou maior.
Um project access token criado como Guest tem `api` e mesmo assim leva 403 em
`POST /releases` e em `PUT /packages/generic/…`. Se o script falhar com 403 nesses dois, é isso.
Project access tokens **expiram** (no máximo 1 ano): quando vencer, gere outro e troque o segredo no
GitHub — é o único momento em que alguém mexe no token.

Estado verificado em 04/12/2026 (antes do patch): existiam as releases `v2.1.0 … v2.4.1`, **nenhuma
beta**, e `latest.json` **só na branch `main`** — por isso o canal beta respondia 404. Antes de
esperar o canal beta funcionando, publique um beta (tag acima) e confirme:

```powershell
curl.exe -s -o NUL -w "%{http_code}`n" https://github.com/<owner>/<repo>/raw/beta/latest.json   # 200
curl.exe -s -o NUL -w "%{http_code}`n" https://gitlab.com/<grupo>/<repo>/-/raw/beta/latest.json # 200
```


## 5.1 Instalação automática depois do download (UPD-006)

O fluxo não para em 100%: terminar o download **dispara a instalação e o reinício** (decisão de
produto do 2.4 — consulta é rápida, reabrir é barato). A preferência é
`settings.json → AutoInstallUpdate` (ligada por padrão) e tem interruptor em
Configurações → Atualizações ("Instalar e reiniciar ao terminar o download").

Etapas, todas registradas no `hub.log`:

```
update: Idle → Checking — Consultando os canais de atualização…
update: Checking → Downloading — Baixando a versão <x>…
update: Downloading → Verifying — Conferindo o pacote (SHA-256)…
update: Verifying → Ready — Versão <x> baixada e conferida. Pode instalar e reiniciar.
update: pacote pronto — disparando instalação automática
update: Ready → Installing — Instalando e reiniciando…
update: reiniciando — o script troca a pasta e reabre o app
```

Falha em qualquer ponto termina em `Failed` com a mensagem na tela e o botão em "Tentar novamente";
o estado guarda versão e canal para a nova tentativa. Nada fica "preso em 100%".

Diagnóstico do fluxo inteiro, sem interface e sem trocar a pasta do programa:

```
AnalistaHub.exe --update-flow
```

Rodando da pasta de build a instalação é recusada de propósito (`não se aplica rodando de pasta de
build`), então o comando prova o caminho automático — consulta, download, conferência, "pronto" e o
disparo da instalação — sem tocar em `dist\AnalistaHub`.

## 5.2 O pacote publicado não pode sair sem o canal (UPD-007)

A `2.5.0-beta` chegou ao beta **sem** a seleção de canal: o zip foi gerado a partir de um build anterior
ao merge do 2.4.2 (o binário publicado não tinha `updater.channel` nem `--update-channels`). Não era
regressão de código — era artefato velho.

Por isso `build/publish.ps1` agora roda, depois do gate de catálogo:

```
AnalistaHub.exe --update-channels   # exit 0 e a lista "canais" no JSON
```

Se o binário publicado não responder por essa cadeia, a publicação **falha**. Antes de publicar um
beta, confira também a versão do pacote com `AnalistaHub.exe --version` — `dist\` pode conter build de
outra árvore de trabalho.

## 6. Prova automatizada

```
python build/test-canal-update.py [--exe <AnalistaHub.exe>]
python build/test-update-flow.py [--exe <AnalistaHub.exe>]     # UPD-006: verificando → instalando
python build/test-upd011-app.py                                # UPD-011: retomada (Range) e manifesto divergente
python build/test-upd011-installer.py <Setup.exe> reread|abort # UPD-011: o mesmo, no instalador (/S)
python build/repro-upd011.py <url> <tamanho> <rotulo>          # laço do curl do instalador, com log por tentativa
powershell -File build\check-release.ps1 -Tag v2.4.3           # coerência do que está publicado
```

Sobe um servidor HTTP local imitando GitHub e GitLab e roda o app em modo CLI com dados de teste
(`ANALISTAHUB_TESTE=1` → `%LOCALAPPDATA%\AnalistaHub-teste`). Cobre: persistência da troca nos dois
arquivos, canal sobrevivendo a processo novo, `updater.branch` legado sem sequestrar a escolha, path
da branch nos dois provedores, fallback GitLab, pré-release aceita no beta e recusada no main,
rebaixamento bloqueado, 404 com a URL completa, download com SHA-256 e limpeza do estado na troca.
