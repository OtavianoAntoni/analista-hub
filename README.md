# Analista Hub
<img width="1280" height="720" alt="QuickSearchFirstImpression-ezgif com-video-to-gif-converter" src="https://github.com/user-attachments/assets/d034ff04-b6f6-4d77-a9c1-9fa8d329b515" />

Aplicativo Windows que reúne as ferramentas de análise em um só lugar: uma **busca rápida**
aberta por atalho global e uma **janela principal** onde cada ferramenta diz o que faz, como
executar e o que exige.

## Instalação

Baixe o instalador da última versão em **[Releases](https://github.com/OtavianoAntoni/analista-hub/releases/latest)** (`AnalistaHub-Setup-<versão>.exe`) ou use o pacote portátil `.zip`, que não pede administrador nem instala runtime.

## As ferramentas
- Consulta SN: Devolve o Serial Number pelo IP digitado
- MACVendor: Devolve o Fabricante do MAC consultado
- Consulta SSE: Lista Anatel com todas as siglas de cidades Brasileiras 

## As janelas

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
<img width="1280" height="720" alt="QuickSearchFirstImpression-ezgif com-video-to-gif-converter" src="https://github.com/user-attachments/assets/e3b4d965-bac2-4e74-aa4e-c76d5fd43c27" />
