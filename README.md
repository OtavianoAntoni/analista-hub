# Analista Hub

Aplicativo Windows que reúne as ferramentas de análise em um só lugar: uma **busca rápida**
aberta por atalho global e uma **janela principal** onde cada ferramenta diz o que faz, como
executar e o que exige.

## Instalação

Baixe o instalador da última versão em **[Releases](https://github.com/OtavianoAntoni/analista-hub/releases/latest)** (`AnalistaHub-Setup-<versão>.exe`) ou use o pacote portátil `.zip`, que não pede administrador nem instala runtime.

## As ferramentas

<img width="643" height="306" alt="Consulta-SN-janela" src="https://github.com/user-attachments/assets/61c49b78-344b-426a-9af2-cbe3ed95ced8" />
- **Consulta SN:** Devolve o Serial Number pelo IP digitado
<img width="643" height="306" alt="MACVendor" src="https://github.com/user-attachments/assets/58318832-1266-4fdb-87a6-ce7f8bea3607" />
- **MACVendor:** Devolve o Fabricante do MAC consultado
<img width="746" height="559" alt="Consulta-SSE-completa" src="https://github.com/user-attachments/assets/2744eaf6-e634-44e4-a541-7b08c0d60321" />
- **Consulta SSE:** Lista Anatel com todas as siglas de cidades Brasileiras 

## As janelas
<img width="643" height="266" alt="Palette-busca" src="https://github.com/user-attachments/assets/3920ee1f-72b3-4152-a1c8-7887e4229089" />
### Busca rápida

Um campo flutuante que abre com `Ctrl+Alt+Space` ou seu atalho customizado por cima de qualquer janela. Digite o nome (ou parte do nome) da ferramenta, use `↑` `↓` para escolher e `Enter` para abrir — `Esc` fecha. 
Cada linha mostra o ícone, o nome, a descrição curta e uma bolinha de estado que avisa quando algo está faltando naquela ferramenta.

> 💡 Serve para não sair do que você está fazendo: é a porta de entrada do dia a dia.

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

## Documentação técnica

Compilar, empacotar, publicar release, atualização automática, formato do manifesto de ferramenta, credenciais, base local (`kind: "dataset"`), estrutura de pastas e linha de comando de diagnóstico: **[Documentacao_Tecnica.md](Documentacao_Tecnica.md)**.

Especificação de comportamento: `SPEC.md`. Regras que toda ferramenta segue: `docs/REGRAS-DE-FERRAMENTA.md`.

## Aviso

Os manifestos embutidos apontam para serviços **internos** de uma rede corporativa. Este
repositório existe para desenvolvimento e não deve ser tornado público sem revisar esses endereços.
