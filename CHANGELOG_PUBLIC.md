# O que mudou — Analista Hub

> Resumo para quem usa o app. Uma seção por versão, no máximo ~10 itens, agrupados por tema.
> Sem ID interno, sem nome de arquivo, sem detalhe técnico — o texto detalhado fica no `PATCHLOG.md`.

## 2.5.2 — 09/12/2026

**Novidades**

- **O painel do VSC Log agora diz se o proxy da região está de pé.** Ao consultar um número, o app
  testa o proxy daquela região e mostra no cabeçalho: verde para "respondeu", amarelo para "o caminho
  existe mas o proxy não respondeu ao teste", vermelho para "não há caminho" — e cinza quando o proxy
  ainda não foi informado.
- **O proxy entra na evidência do chamado.** O texto copiado passa a trazer a linha do teste, com o
  endereço e o tempo de resposta: é o que sustenta "o tronco estava no ar" na conversa com o NOC.
- **Um teste do proxy fora do painel**, para quando se quer só a resposta: `--sip-probe`.

**Correções**

- A lista de servidores do VSC não perde mais os DDDs das regiões quando o proxy é informado na mesma
  linha.
- Abrir o painel já consultando e abrir já escutando voltaram a funcionar pela linha de comando, como o
  guia descreve.

## 2.5.1 — 04/12/2026

**Novidades**

- **Atualização sem intervenção**: quando o download termina, o app instala e reabre sozinho. Se
  preferir decidir na hora, há um interruptor em Configurações → Atualizações.
- **Aviso de configuração faltando**: abrir uma ferramenta que ainda não tem o servidor (ou a lista de
  servidores) configurado não abre uma tela vazia — o app avisa o que falta, leva direto ao lugar de
  preencher e destaca o campo.
- **Vários servidores do VSC de uma vez**: uma linha por servidor, só com o endereço se quiser; dá
  para colar a lista inteira.

**Correções**

- A atualização não para mais em "100%" esperando um clique.
- O aviso de nova versão não mostra mais o texto "fixo — feche quando quiser", e o rodapé do aviso não
  fica mais cortado.
- A janela do VSC Log ficou mais limpa, sem ícone nem nome repetido no cabeçalho.
- O pacote da versão de teste voltou a trazer a escolha de canal (estável/teste) nas Configurações.

## 2.5.0 — 04/12/2026

**Novidades**

- **VSC Log Monitor**: uma janela só para acompanhar o log SIP dos VSCs enquanto ele chega, com
  filtros — sem precisar disparar consulta para ver o que está entrando.
- Endurecimento de segurança: o app recusa canal de atualização por endereço não seguro e passou a
  gravar as credenciais de forma que uma interrupção no meio da gravação não apague o que já estava
  salvo. O log do app agora tem tamanho máximo e não perde linha quando duas rotinas escrevem juntas.

**Correções**

- Valores com aspas “tipográficas” (as curvas) podiam quebrar o comando enviado às ferramentas;
  agora são tratados como texto comum.
- Atualização por `http://` (fora da própria máquina) deixou de ser aceita.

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
