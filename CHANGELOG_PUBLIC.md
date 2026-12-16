# O que mudou — Analista Hub

> Resumo para quem usa o app. Uma seção por versão, no máximo ~10 itens, agrupados por tema.
> Sem ID interno, sem nome de arquivo, sem detalhe técnico — o texto detalhado fica no `PATCHLOG.md`.


## 2.4.5 — 16/12/2026

**Novidades**

- **VSC Log Monitor**: uma janela só para acompanhar o log dos VSCs e responder o que aconteceu com
  uma tentativa de ligação — rota tentada, portas de áudio e veredito. Os servidores são cadastrados
  na página da própria ferramenta.
- **Vários servidores do VSC de uma vez**: uma linha por servidor, só com o endereço se você quiser
  (sem precisar inventar um rótulo) — dá para colar a lista inteira.
- **Ferramenta sem configuração não abre vazia**: o app avisa o que falta, leva direto à página da
  ferramenta e destaca o campo que precisa ser preenchido.

**Correções**

- O aviso de nova versão **não mostra mais** o texto "fixo — feche quando quiser", e o rodapé do
  aviso não sai mais cortado (o botão "Baixar" aparecia fora da janela).
- A janela do VSC Log ficou mais limpa: sem ícone nem nome repetido no cabeçalho.
- Atualização por endereço não seguro (`http://` fora da própria máquina) deixou de ser aceita.
- As credenciais passaram a ser gravadas de tal forma que uma interrupção no meio da gravação não
  apaga o que já estava salvo.
- O log do app agora tem tamanho máximo e não perde linha quando duas rotinas escrevem ao mesmo tempo.
- Valores com aspas “tipográficas” (as curvas) não quebram mais o comando enviado às ferramentas.

## 2.4.4 — 15/12/2026

**Novidades**

- Toda a interface segue a **cor de destaque do Windows** — títulos, destaques, ícones, botões,
  chaves, seleção de lista e foco dos campos — e acompanha a mudança da cor com o aplicativo aberto,
  sem reiniciar. O tom fica 7% menos saturado que o do Windows e, se a cor escolhida deixar o texto
  difícil de ler, o app ajusta sozinho.
- Cada ferramenta ganhou um **botão de ligar/desligar no menu lateral** (discreto, menor e em cinza).
  Desligada, ela sai do Início e da busca rápida, o atalho dela avisa "Ferramenta desativada" e a
  página fica bloqueada com um botão **Reativar**.
- O **aviso de resultado** e o **painel da Consulta SSE** podem ser **arrastados** pela barra de
  cima. Em Configurações → **Janelas** você escolhe se o app deve lembrar onde você deixou cada um.
- Em Configurações → **Atualizações**, o botão **"O que mudou nesta versão"** agora mostra o texto
  formatado (títulos, listas e negrito), do mesmo jeito que o aviso que abre depois de atualizar.

**Correções**

- **Atualização que parava no meio do download ("tamanho obtido… esperado…")**: o download agora
  continua de onde parou e, se o arquivo publicado não bater com as informações da versão, a tela
  diz o motivo em vez de acusar download incompleto. Quem tentou atualizar para a 2.4.3 vai
  conseguir agora.
- O servidor e as credenciais do Consulta SN ficaram mais simples: o campo do servidor **grava com
  Enter** (ou junto com "Testar conexão"), e o botão **Apagar** remove usuário e senha de uma vez,
  perguntando antes.
- O comportamento do atalho virou um **botão único com o nome do estado ao lado** — "Aguardar input"
  ou "Consultar direto" — com a explicação embaixo. O mesmo desenho vale para o clique no ícone da
  bandeja.
- A página do Consulta SN ficou mais limpa: "Como executar", "Arquivos" e os endereços técnicos só
  aparecem se você ligar **Comentários extras** em Configurações.

## 2.4.3 — 08/12/2026

**Novidades**

- Cada ferramenta mostra um **indicador de estado** com motivo escrito: verde quando está tudo certo,
  laranja quando falta alguma coisa na máquina (arquivo, tabela de NMs, senha) e vermelho quando o
  serviço não responde. Clicar no indicador testa na hora e leva direto à área que precisa de ajuste.
- A **Consulta SSE** agora avisa "Sem tabela NM" quando a lista de NMs não está na máquina.
- As **credenciais expiram a cada 5 meses**: a partir de 3 semanas antes você é avisado na tela inicial,
  na tela da ferramenta e na busca rápida; no dia do vencimento a ferramenta pede a senha de novo.

**Correções**

- Trocar o canal de atualização **não rola mais a página para o topo** — a posição em que você estava
  continua igual.
- Quando o download da atualização termina, o app **instala e reinicia sozinho** (como previsto). Quem
  preferir instalar no botão desliga isso em Configurações → Atualizações.
- Se a atualização não puder ser aplicada, a tela diz **o motivo** e oferece "Tentar novamente" — não
  fica mais parada em 100%.

**Para quem dá suporte**

- O app tem um **diagnóstico de ambiente** agora: menu do ícone → "Gerar diagnóstico de ambiente…".
  Sai um arquivo com o que está instalado, o que falta e a assinatura dos scripts — sem senha, sem IP e
  sem o nome de quem usa a máquina.


## 2.4.2 — 04/12/2026

**Novidades**

- A escolha do canal de atualização (estável ou beta) agora vale na hora e continua valendo depois de
  fechar e abrir o app.
- Em Configurações → Atualizações aparece qual canal está em uso.

**Correções**

- Trocar o canal podia continuar consultando o canal anterior — o app ficava preso no canal de antes,
  mesmo reiniciando. Corrigido: a escolha da tela é a que vale.
- Quando o canal escolhido ainda não tem versão publicada, o aviso agora mostra o endereço consultado e
  explica o que falta, em vez de só dizer "não foi possível".
- Voltar do canal beta para o estável não instala uma versão mais antiga sem você confirmar.
- Ao trocar de canal, o pacote já baixado do canal anterior é descartado — não dá para instalar um
  arquivo que veio do outro canal.

## 2.4.1 — 03/12/2026

**Novidades**

- O instalador agora pergunta se o Analista Hub deve abrir junto com o Windows (já vem marcado). Dá
  para mudar depois, em Configurações → Inicialização.
- Novo botão **Comentários extras** em Configurações. Desligado (o padrão), os textos de ajuda técnica
  — caminhos de arquivo, detalhes internos, dicas — ficam escondidos e a tela fica limpa. Ligando,
  tudo volta.
- Em Configurações → Atualizações dá para escolher de qual **branch** o app se atualiza: `main`
  (versão estável) ou `beta` (versões de teste).

**Correções**

- Quando um script de ferramenta não está na máquina, o aviso agora explica o motivo e o que fazer —
  e se o problema for um arquivo seu incompleto, o app usa o da instalação em vez de quebrar.
- A instalação confere se todos os scripts das ferramentas chegaram ao disco e avisa quando algum
  ficou pelo caminho (antivírus ou política da máquina).
- O texto sobre os canais de atualização agora diz o que acontece de verdade: o GitHub é o principal e
  o GitLab só entra se o principal falhar.
- O botão "Testar conexão" que aparecia duplicado no SN da RB foi removido.

**Simplificação**

- Vários textos técnicos saíram das telas por padrão: assinatura local, caminhos de pasta, detalhes de
  cache e limites de uso. Continuam disponíveis em **Comentários extras**.
- A base do Consulta SSE ficou mais limpa: fica à vista só o botão para importar a lista de NMs.

## 2.4.0 — 27/11/2026

**Novidades**

- A atualização acontece dentro do app: o aviso de versão nova tem o botão **Baixar** e, quando o
  download termina e é conferido, o mesmo botão vira **Instalar e reiniciar**.
- Se o repositório principal estiver fora do ar, o app — e o instalador — buscam a atualização no
  repositório alternativo.
- Na página inicial, cada ferramenta tem o campo de consulta direto no cartão: digite e clique em
  **Buscar** (ou pressione Enter).
- Na primeira vez que o app abre depois de atualizar, ele mostra sozinho o resumo do que mudou.
- Dá para escolher o tamanho dos ícones (Pequeno, Médio, Grande) em Configurações, com prévia na hora.

**Melhorias**

- O serial da RB aparece sem título repetido, com o **1** somado em destaque. Os botões **Copiar** e
  **Manter aberto** só aparecem quando a consulta traz um serial.
- O atalho de cada ferramenta agora se chama **Atalho de ativação**, e a tela ficou mais limpa.

**Correções**

- O atalho da ferramenta voltou a abrir pronto para digitar em **todas** as vezes — não só na
  primeira depois de ligar o computador.
- A busca rápida não tem mais a borda branca em volta, e a janela acompanha o conteúdo.
- As mensagens de erro da busca rápida ficaram só com o texto, sem botões.

## 2.3.0 — 25/11/2026

**Novidades**

- Instalador no padrão do Windows, com conferência de integridade do pacote antes de gravar.
- O app encontra sozinho a lista de NMs da equipe, sem precisar preencher caminho.

**Melhorias**

- Assinatura local das ferramentas, para quando a política do PowerShell exige scripts assinados.
- Ícone próprio no executável e janela principal de tamanho fixo.
- A busca da Consulta SSE passou a priorizar a sigla digitada.
