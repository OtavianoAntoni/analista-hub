# Antivírus no endpoint (Kaspersky) — o que fazer quando o `.ps1` da ferramenta desaparece

Vale para o PKG-005: usuário com **Kaspersky Endpoint Security** relata *"Manifesto com problema"* no card
da ferramenta, e o motivo é `script da ferramenta não encontrado`. O `.json` está lá, o `.ps1` não.

## Sintoma e diagnóstico

| O que aparece | O que significa |
|---|---|
| Card/bolinha **laranja** com "Script da ferramenta não encontrado" | o manifesto foi lido, o arquivo do script não está no disco |
| Página da ferramenta com o bloco **"Script não encontrado"** | mesma causa, com o caminho procurado e o botão do diagnóstico |
| `AnalistaHub.exe --check-tools` reprovando | o gate aponta ferramenta por ferramenta |
| `%TEMP%\AnalistaHub-Setup.log` sem erro de extração | a instalação copiou o arquivo; ele desapareceu depois |

**Relatório de ambiente:** menu do ícone da bandeja → **"Gerar diagnóstico de ambiente…"** (ou
`AnalistaHub.exe --diagnostico --out <arquivo>`). O relatório sai do próprio executável assinado — não
existe `.ps1` de diagnóstico solto para o antivírus quarentenar. Ele lista, para cada pasta de
ferramentas: arquivos, permissão de escrita, assinatura de cada `.ps1` (sem o nome do titular), a
política de execução do PowerShell e os avisos estruturais.

## O que o app já faz (não depende de whitelist)

1. **Assina localmente** cada `.ps1` com o certificado da instalação (`Services/ToolSigning.cs`) — script
   assinado tem menos chance de quarentena do que script baixado sem assinatura.
2. **Detecta na abertura**: se alguma ferramenta está com manifesto quebrado ou script ausente, o
   `hub.log` registra `diagnostico: ferramenta com problema na abertura — …` com a hora. É o que permite
   provar depois que o arquivo existia às 09:00 e não existia às 11:00.
3. **Explica e oferece o relatório** na página da ferramenta (bloco "Script não encontrado").
4. **Reinstalar pelo pacote** repõe o arquivo (o `.zip` publicado é conferido pelo `check-package.ps1`,
   que exige cada script declarado dentro do pacote).

## O que depende do time de segurança (não é código)

- **Console do Kaspersky (KSC)**: confirmar se `mac_vendor.ps1` (`mkt_serial.ps1`) foi
  **quarentenado** na máquina afetada, e em que horário. Sem isso, "antivírus removeu" continua hipótese.
- **Whitelist / exclusão**: liberar por **hash** ou por **certificado de assinatura** a pasta de
  ferramentas do Analista Hub (`%LOCALAPPDATA%\Programs\Analista Hub\tools` e
  `%LOCALAPPDATA%\AnalistaHub\tools`). Preferir o certificado: sobrevive à atualização do script.
- **KSN**: submeter os executáveis/scripts como confiáveis, para o comportamento deixar de ser
  "desconhecido" na frota inteira.

## O que foi decidido NÃO fazer (2.4.3)

Trocar a execução de `powershell -File` para PowerShell **in-process** reduziria o gatilho
comportamental, mas adiciona uma dependência pesada (`System.Management.Automation`) e muda o modelo de
execução de todas as ferramentas. Ficou fora do 2.4.3 por decisão de produto: primeiro medir com o
relatório e a whitelist.
