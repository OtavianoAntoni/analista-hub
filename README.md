# Analista Hub

Aplicativo Windows que reúne as ferramentas do analista em um só lugar: uma **busca rápida**
aberta por atalho global e uma **janela principal** onde cada ferramenta diz o que faz, como
executar e o que exige.

A ferramenta em si continua sendo um script (PowerShell, Python, `.exe`). O HUB cuida de entrada,
execução, credenciais, verificação de conexão e apresentação do resultado.

## As janelas

### Busca rápida

Um campo flutuante que abre com `Ctrl+Alt+Space` por cima de qualquer janela. Digite o nome (ou
parte do nome) da ferramenta, use `↑` `↓` para escolher e `Enter` para abrir — `Esc` fecha. Cada
linha mostra o ícone, o nome, a descrição curta e uma bolinha de estado que avisa quando algo
está faltando naquela ferramenta.

Serve para não sair do que você está fazendo: é a porta de entrada do dia a dia.

### Janela principal

A janela do aplicativo, aberta pelo ícone da bandeja, pelo atalho da área de trabalho ou logo
depois da busca rápida. Tem navegação lateral com:

- **Início** — as ferramentas em cartões, com a bolinha de estado de cada uma e os avisos do dia
  (credencial perto de vencer, comunicação com o serviço, ferramenta quebrada).
- **Página da ferramenta** — para que serve, quais campos preencher, o que ela exige (credencial,
  conexão) e onde o resultado vai aparecer. É onde você digita o dado e executa.
- **Configurações** — atalho global, tema, pasta de dados da equipe, canal e atualizações.

O resultado da execução volta como aviso flutuante perto do cursor, na área de transferência ou
digitado na janela ativa, conforme a ferramenta declara.

## As ferramentas

| Ferramenta | O que faz |
|---|---|
| **Consulta SSE** | Dado uma cidade, sigla Anatel ou UF, devolve a Sigla Anatel e o estado de qualquer município do Brasil e, onde houver planilha do SSE, também **NM (NMS)**, **OLT (modelo)** e **VPN**. Tem janela própria de resultados: digite, `↑↓`, `Enter` copia. Funciona sem rede, sem VPN e sem credencial. |
| **Consulta SN** | Consulta o **Serial Number** da RB (MikroTik) no inventário e devolve o SN+1 — o próximo da sequência. Precisa de credencial do inventário. |
| **MACVendor** | Dado um MAC, devolve o **fabricante** do prefixo (base do `api.macvendors.com`), com cache local. Aceita qualquer separador; se o campo estiver vazio, usa o que estiver na área de transferência. |
| **VSC Log Monitor** | Consulta a tentativa de ligação de um número no log do VSC e mostra a rota, a mídia e o veredito. Janela própria do HUB, com um filtro por VSC configurado. |

Ferramentas novas entram sem recompilar: basta um arquivo `.json` em
`%LOCALAPPDATA%\AnalistaHub\tools\`.

## Instalação

Baixe o instalador da última versão em
**[Releases](https://github.com/OtavianoAntoni/analista-hub/releases/latest)** (`AnalistaHub-Setup-<versão>.exe`)
ou use o pacote portátil `.zip`, que não pede administrador nem instala runtime.

## Documentação técnica

Compilar, empacotar, publicar release, atualização automática, formato do manifesto de ferramenta,
credenciais, base local (`kind: "dataset"`), estrutura de pastas e linha de comando de diagnóstico:
**[Documentacao_Tecnica.md](Documentacao_Tecnica.md)**.

Especificação de comportamento: `SPEC.md`. Regras que toda ferramenta segue:
`docs/REGRAS-DE-FERRAMENTA.md`.

## Aviso

Os manifestos embutidos apontam para serviços **internos** de uma rede corporativa. Este
repositório existe para desenvolvimento e não deve ser tornado público sem revisar esses endereços.
