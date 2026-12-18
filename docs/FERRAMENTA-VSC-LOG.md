# Ferramenta VSC Log Monitor (painel próprio)

Ferramenta do tipo **`kind: "panel"`** (VSC-001): não executa script e não tem base local — abre uma
janela do próprio HUB que lê o **Log Monitor do VSC** direto pelo endpoint que a página ASP usa.

Arquivos: `src/AnalistaHub/tools/vsc-log.json` (manifesto), `Services/VscLog.cs` (engine),
`Views/VscLogWindow.xaml(.cs)` (janela), `Views/ToolPanels.cs` (porta única de abertura).

---

## 1. Por que existe

O workflow manual era: abrir o `logmon.asp`, ligar de um número de teste, achar a linha com `Ctrl+F` (o DOM guarda só as últimas 2.500 linhas), copiar o **2º par de colchetes** da linha, clicar **Stop**, digitar o id no *Online filter* e **Apply**. Passos manuais, um VSC por vez, e o `Stop` congela o
cursor — se o CDR chega depois, não aparece.

O painel faz a mesma pergunta ("o que aconteceu com a ligação para o número X?") em um gesto:
o número, uma janela de tempo, e a resposta com rota, mídia e veredito.

## 2. De onde vêm os dados

```
GET http://<vsc>/voipadmin/logmon.asp                      -> logfile atual + pos (EOF)
GET http://<vsc>/voipadmin/logmon-reader.ashx?a=log&...    -> bloco de ~32 KB + X-Logmon-Pos
```

Propriedades medidas no alvo (protótipo em `vsc-recon/vsc_scan.py`, validado em 03/12/2026):

| Propriedade | Valor |
|---|---|
| Bloco por requisição | ~32 KB, sem sobreposição perdida (varredura usa stride 31.700 B) |
| `X-Logmon-Pos` | cursor de byte; cada resposta avança ~32 KB |
| Relógio do VSC | pode estar fora do relógio local (um dos aparelhos mediu **+3h**) — a janela é medida no relógio dele |
| `seq` | **não é único** (vários escritores): a ordem é a posição no arquivo |
| Sessão | 2º par de colchetes da linha (id da tentativa); o media relay cria filhas `<sess>-<ip>-<porta>-<n>` |
| Retenção | varia por aparelho (dias guardados e rotação por tamanho do arquivo) |

## 3. O que a tela mostra

| Área | Conteúdo |
|---|---|
| Cabeçalho | **só** o subtítulo e, à direita, **estado** (bolinha + o que está acontecendo), o **arquivo** em uso e, depois de uma consulta, o **estado do proxy SIP da região** (`Proxy: OK (SP, 134 ms)`) — sem ícone e sem o nome da janela (VSC-002). O título do Windows (barra de tarefas e Alt+Tab) é **`VSC Log Monitor`**, com o ícone do HUB (VSC-003) |
| Controles | **Número (DID)**, origem do teste (opcional), **janela** (5/15/30/60 min), **Consultar**, **Escutar**, um chip por servidor — **cada chip tem o ponto de status** (verde respondeu · vermelho falhou · cinza ainda não consultado), renovado **a cada 5 s** com a janela aberta (VSC-004; exceção consciente ao "sem polling recorrente" do UI-006). Sem chip marcado, o servidor é escolhido **pelo DDD**; clicar num ou mais chips força aqueles servidores (clique é toggle). Os botões `automática` e `todos` saíram (VSC-004/VSC-008) |
| Lista (esquerda) | uma linha por tentativa: hora, VSC, código final (verde/amarelo/vermelho), id curto, nº de rotas e linhas, marca **novo** quando veio da escuta |
| Detalhe (direita) | origem e pedido, **portabilidade** e nº de linhas de log, a lista de rotas tentadas (sem rótulo nem contador — VSC-009) com o código SIP (e a marca `CAUSA`), portas de áudio do relay, **CDR** e **veredito** |
| Ações | **ver N linhas cruas** (o log bruto da sessão) e **copiar evidência** (recorte pronto para o ticket) |

Vereditos: `ATENDIDA (200) · Ns tarifados` · `FALHA 603 — Decline (recusada)` (com `N rotas recusaram` quando há mais de uma) · `SEM RESPOSTA SIP — disconnect N` · `INCOMPLETA — sessão ainda aberta` · `REGISTRO OK/COM FALHA — <motivo>`.

### 3.1 Escolha de servidor e limite da escuta (VSC-004 · VSC-005)

- **Automático por DDD**: por padrão o analista não escolhe nada. O número informado tem o DDD
  comparado com o mapa `DDDs` de cada linha da frota (Configurações → Servidores do VSC); o
  aparelho que atende aquele DDD é o consultado. DDD fora do mapa = consulta em **todos**.
- **Forçar servidor**: clicar num chip de servidor marca aquele aparelho para a consulta (o clique
  é *toggle*: dá para marcar mais de um). Chip marcado manda; nenhum chip marcado volta ao
  automático por DDD. Os antigos botões `automática` e `todos` não existem mais.
- **Escutar** (`VSC-004`): liga a leitura contínua do log e mira **só** o servidor do DDD do número
  (o chip dele fica marcado). O laço consulta a cada 2 s.
- **Limite de 2 h** (`VSC-005`): cada sessão de escuta tem teto configurável em
  `settings.json` → `VscListenMaxHours` (padrão **2**; `0` desliga o teto). Ao completar, a escuta
  para sozinha, o log registra `escuta encerrada pelo teto de N h` e aparece o aviso **Escuta
  encerrada — Limite de N h atingido**. Ligar o Escutar de novo começa uma sessão nova.
- **Comunicação a cada 5 s** (`VSC-004`): com o painel aberto, cada servidor é sondado por HTTP
  (`VscLog.StateAsync`, timeout de 3 s, uma rodada por vez) e o ponto do chip é repintado. É uma
  exceção consciente ao "sem polling recorrente" do UI-006 — só roda com o painel visível.
- **Dot no Início** (`HOME-004`): o card do VSC Log Monitor na página Início agrega a frota —
  **verde** todos responderam, **laranja** (`ToolHealth.Partial`) algum não respondeu, **vermelho**
  nenhum respondeu (com um servidor só, "todos" = vermelho), **cinza "Sem config"** quando não há
  servidor cadastrado. A medida é a mesma sonda HTTP (timeout de 3 s); com a página Início aberta
  roda a cada 60 s, e com o painel aberto cada 5 s — o mesmo resultado, publicado em
  `VscLog.PublicarDisponibilidade`, repinta o card na hora. Desativada no menu lateral, a
  precedência é `OFF > config incompleta > OK` (CFG-008) e o dot fica cinza "desativada".

## 4. Configuração: os servidores ficam na máquina, nunca no repositório

O repositório é público e **não traz endereço nenhum**. Os VSC são informados **na própria
ferramenta**: Configurações → *VSC Log Monitor* → bloco **Servidores do VSC** (uma linha por servidor), com **Salvar servidores**.

Duas formas por linha (VSC-001):

| Linha             | Item gravado      |                                                                    |        |                                                                     |
| ----------------- | ----------------- | ------------------------------------------------------------------ | ------ | ------------------------------------------------------------------- |
| `192.0.2.10`      | `192.0.2.10`      | `192.0.2.10` — sem rótulo, o endereço é o nome do servidor na tela |        |                                                                     |
| `192.0.2.11:8080` | `192.0.2.11:8080` | `192.0.2.11:8080`                                                  |        |                                                                     |
| `VSC 1`           | 192.0.2.12        | 30                                                                 | 11,21` | rótulo, endereço, teto de janela e DDDs (os dois últimos opcionais) |

O **5º campo** (VSC-006) é o proxy/SBC SIP daquela região — `host[:porta]`, porta 5060 quando omitida.
Ele é opcional; sem ele a linha continua válida e o painel apenas não sonda proxy. Campos opcionais no
meio vão vazios (`||`); os do fim podem ser omitidos:

```text
SP|192.0.2.102|10|11,44|sip1.exemplo.com    todos os campos
SP|192.0.2.102||11,44|sip1.exemplo.com      sem teto (campo vazio no meio)
SP|192.0.2.102|10|11,44                     sem proxy
```

Colar uma lista de endereços, um por linha, funciona: até a 2.5.0 o editor exigia `RÓTULO|endereço`
e recusava a linha sem rótulo — o relato "aceita apenas 1 servidor, a quebra de linha não vale" vinha daí. Hoje **todas** as linhas são validadas antes de gravar e a mensagem lista cada linha errada; a mesma validação roda sem interface em `AnalistaHub.exe --vsc-servers "<texto>"`.

O mesmo dado também pode ser escrito direto em `%LOCALAPPDATA%\AnalistaHub\config.local.json` (arquivo da máquina, fora do git):

```json
{
  "vsc-log.vscs": ["VSC 1|192.0.2.10", "VSC 2|192.0.2.11:8080|10", "VSC 3|192.0.2.12|5"]
}
```

- Formato de cada item: `RÓTULO|endereço[:porta]|teto_em_min` (porta 80 quando omitida; teto opcional).
- O rótulo é o que aparece no chip. A tela grava a mesma chave, separando os itens por `;`.
- **Sem a chave o painel não abre** (CFG-007): a ferramenta declara `requiredConfig` no manifesto, então abrir o VSC Log com a frota vazia nega a abertura, avisa o que falta, leva à página da ferramenta e destaca o bloco **Servidores do VSC**. É a mesma regra que vale para a Consulta SN sem servidor de inventário. Preencher e voltar abre normalmente (sem reiniciar).
- Endereço de exemplo é o da faixa de documentação (`192.0.2.0/24`, RFC 5737) de propósito.

### Teto de janela por aparelho (R8) — é custo, não limitação técnica

Cada VSC escreve em ritmo próprio. Um aparelho movimentado chega a ~25 KB/s (~6.600 linhas/min): **um minuto de log custa ~15 s de leitura**, então uma janela de 30 minutos nele seria uma consulta de minutos e centenas de requisições — inviável na prática, mesmo sendo tecnicamente possível.

Por isso o teto é declarado por aparelho (último campo da linha). Sem teto declarado vale **30 min**.
O painel e o `--vsc-scan` **aplicam o teto e dizem que aplicaram** (`janela 5/10/30 min (teto do aparelho)`), em vez de fingir que leram a janela pedida.

### Gentileza com o aparelho (também R8)

- **Concorrência 2** por VSC (rajadas de 8 conexões coincidiram com aparelho parando de responder HTTP).
- **Retry com backoff exponencial + jitter** (~0,5 s, 1 s) em reset/timeout; resposta HTTP do app
  (4xx/5xx) **não** repete.
- **Teto de blocos por consulta** (~38 MB): acima disso a consulta é recusada com motivo, em vez de arrastar o servidor.
- Se um aparelho não responde, a escuta o **pula por 1 min** em vez de insistir a cada ciclo.

## 5. Roteamento por DDD: um aparelho, não três (VSC-005)

O chip **automática** (padrão) olha o DDD do número e consulta **só o aparelho daquela região**. Os
chips por servidor são a escolha manual; **todos** força a varredura da frota inteira.

- O mapa DDD→aparelho é declarado **por aparelho**, no último campo da linha da frota
  (`RÓTULO|endereço|teto|DDDs`, ex.: `11,44`). Fica na máquina, nunca no repositório.
- Número **sem DDD** (curto demais) ou **DDD fora do mapa** → consulta todos, e a tela diz por quê.
- Número que não aparece no aparelho roteado → a lista vazia diz que procurou só na região e oferece o chip **todos**. Isso é de propósito: consulta roteada custa um terço, e quem decide ampliar é o analista.
- A escuta (`Escutar`) usa a mesma rota: um cursor, um aparelho.

### Precisão medida (não estimada)

Mapa montado a partir de **três janelas reais de log** (cada DDD vai para o aparelho que mais o vê,
com pelo menos 20 ocorrências e 5× o segundo colocado). Validação com **50 números reais de cada aparelho**, sorteados da própria amostra:

| Aparelho | Números | Rota para o mesmo aparelho | Rota para outro | Fora do mapa (consulta todos) |
| -------- | ------- | -------------------------- | --------------- | ----------------------------- |
| VSC 1    | 50      | 48 (96 %)                  | 0               | 2                             |
| VSC 2    | 50      | 50 (100 %)                 | 0               | 0                             |
| VSC 3    | 50      | 46 (92 %)                  | 1               | 3                             |

**144 de 150 (96 %)** caem no aparelho onde o número realmente aparece. O único desvio é tráfego de outra região atravessando o aparelho — daí a oferta do chip **todos** na lista vazia.

Ponta a ponta (CLI sem `--vsc`): 6 números reais, **6/6 consultaram exatamente o aparelho esperado**; em 4 deles a sessão estava dentro da janela pedida.

### Proxy SIP da região — "Proxy: OK" no cabeçalho (VSC-006)

Todo diagnóstico de voz começa perguntando se o tronco está de pé. O painel responde isso sozinho:
quando o analista clica **Consultar**, ele manda o mesmo `OPTIONS` anônimo do script guiado
(`userscripts/sip-probe.py`) para o proxy declarado no **5º campo** da linha do aparelho roteado e
mostra o veredito no cabeçalho. **Não sonda na escuta** (não bate no SBC a cada ciclo) e **não
sonda sem proxy configurado**.

| Estado | Cor | Critério medido |
|---|---|---|
| `Proxy: OK (SP, 134 ms)` | verde | o proxy respondeu SIP (UDP **ou** TCP) — `200`, `401`, `403`, `407`…; `Server:` vai para a evidência |
| `Proxy: sem resposta SIP (SP — ICMP responde)` | amarelo | ICMP responde, mas não houve resposta SIP: caminho existe, o SBC não atende esta origem |
| `Proxy: sem caminho (SP — sem SIP e sem ICMP (DNS ok))` | vermelho | nem SIP nem ICMP (ou DNS não resolveu) |
| `Proxy: não configurado (SP)` | cinza | a linha da frota não declara proxy |

O recorte copiado (**copiar evidência**) leva a linha do proxy junto do cabeçalho, com endereço e
tempo: `Proxy SP (sip1.exemplo.com): SIP/2.0 200 Ok · 134 ms · Server: VSC`. É o que sustenta
"não era o SBC" na conversa com o NOC.

**Por que três níveis e não dois** (medido nesta rede, 09/12/2026): o pool público do proxy responde
ICMP e aceita TCP, mas **descarta** o `OPTIONS` vindo da estação do analista — só o SBC interno
responde `200 Ok`. Pintar o pool de vermelho seria mentir sobre o caminho; pintar de verde seria
mentir sobre o SIP. O amarelo é a verdade: *há caminho, não há prova SIP daqui*.

**TCP aberto não conta como vida.** Nesta rede o proxy corporativo completa o handshake TCP para
qualquer destino — medido: `192.0.2.1:5060` (faixa de documentação, RFC 5737) "conecta". Por isso a
evidência de vida é **resposta SIP** ou **ICMP**, nunca o simples `connect()`.

**DNS do nome**: se o DNS da estação não conhece o proxy, a sonda resolve pelo **DNS público**
(`8.8.8.8`, depois `1.1.1.1`) e a evidência registra `ip … (DNS público; o interno não conhece o
nome)`. Caso real medido: o proxy de RJ/MG/ES existe publicamente e o DNS corporativo devolve
NXDOMAIN — o clássico "proxy não resolve" que o guia de telefonia manda desconfiar do DNS, não do SBC.
Nome que não resolve em nenhum dos dois vira vermelho com o motivo escrito.

**Motivo do ICMP vai escrito.** Antes de dar vermelho por "sem caminho", a sonda diz *qual* foi o
status, em português: `rota em loop — TTL expirado no caminho`, `ICMP sem resposta`,
`host inalcançável`, `rede inalcançável`. Isso importa porque **`ping.exe` conta TTL-expirado como
pacote recebido** (`6/6, 0% de perda`) e esconde exatamente o loop: um destino inalcançável parece
"com caminho" no resumo do ping.

## 6. Interpretação do número (VSC-003)

O log traz o número **como foi discado**. Digitar `11999990000`, `5511999990000` ou
`+55 11 99999-0000` leva ao mesmo lugar: as variantes (com/sem `55`, com/sem o 9º dígito) são geradas e procuradas.

## 7. Como verificar sem interface

```powershell
# consulta retroativa: mesma engine do painel, saída em JSON (inclui o texto da evidência)
AnalistaHub.exe --vsc-scan 11999990000 --minutes 30 [--origem 5511…] [--vsc "VSC 1"]

# abre o painel já consultando (não rouba o foco)
AnalistaHub.exe --vsc 11999990000 --minutes 30

# abre o painel já escutando; --rewind N volta N bytes no log (prova o ciclo da escuta)
AnalistaHub.exe --vsc-live 11999990000 --rewind 700000

# prova de vida do proxy, sem painel: mesmo OPTIONS do script guiado, saída em JSON
# (códigos de saída iguais aos do script: 0 respondeu SIP · 1 silêncio com caminho · 2 DNS/entrada)
AnalistaHub.exe --sip-probe sip1.exemplo.com [--timeout 2000]
```

Modo de teste isolado (`ANALISTAHUB_TESTE=1`): dados em `%LOCALAPPDATA%\AnalistaHub-teste`, sem bandeja/atalho global, janela em `(-32000,-32000)` e título com sufixo `(teste)` — dá para rodar ao lado do HUB do dono e capturar por HWND (`PrintWindow`) sem interromper ninguém.

## 8. Limites conhecidos (declarados)

- **Um arquivo por consulta**: se a chamada cruzar a rotação (nomes `Monitor-AAAAMMDD-HHhMM`), a parte do arquivo anterior não é lida; o painel avisa quando a janela começa antes do arquivo atual.
- **Escuta só do que vem depois**: o cursor começa no fim do arquivo (com 32 KB de folga). Chamada encerrada antes de ligar a escuta não aparece — para isso existe a consulta por janela.
- **O painel só lê**: nenhuma credencial é digitada, guardada ou enviada por esta ferramenta. O que o endpoint do VSC expõe é assunto de infraestrutura, tratado fora deste repositório.
- **Rota por DDD não é garantia total**: medido 96 % (144/150). Chamada que aparece num aparelho de outra região (trânsito/portabilidade) não é encontrada pela rota — a lista vazia oferece o chip **todos** justamente para isso.
- **Mapa desatualizado envelhece**: o mapa foi medido numa janela de log; DDD novo que apareça no futuro entra como "fora do mapa" (consulta todos) até alguém informá-lo na tela de configuração.
- **O proxy não se descobre pela região**: medido em 09/12/2026, `sip1.<região>.alloha.com` é **CNAME para `alloha.com`** em todas as regiões menos `sudeste1` — o nome regional aponta para o mesmo pool público, então o endereço do proxy **tem de ser informado** na linha da frota. Derivar do DDD daria falso positivo de "proxy OK" testando o pool errado.
- **DNS curinga esconde erro de digitação**: `naoexiste.alloha.com` também resolve (curinga do domínio), então nome errado não cai em "DNS falhou" — cai no amarelo/vermelho de transporte. Quem confirma é o NOC.
- **A sonda prova o tronco, não o número**: `200 Ok` diz que o SBC está no ar e alcançável daqui. Não diz que o número do cliente registra, nem que a chamada completa — para isso existem o log e o veredito.
- **Sonda só na consulta**: abrir o painel ou ligar a escuta não sonda o proxy. O estado mostrado é o do momento do último **Consultar**.
