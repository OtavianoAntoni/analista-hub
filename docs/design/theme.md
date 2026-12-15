# Tema e cor de destaque (UI-006)

Regra do produto, válida para **toda a interface** — telas existentes e novas:

> **Toda cor usada para destacar um elemento na UI tem a cor de destaque do Windows como
> referência.** Qualquer exceção precisa estar registrada aqui, com a justificativa.

## 1. Tokens (família)

Definidos em `src/AnalistaHub/App.xaml`, fora dos dicionários de tema (são a MESMA instância em
claro e escuro; a cor é recalculada em runtime):

| Token | Papel |
|---|---|
| `HubAccentBrush` | destaque base: título de seção, ícone/progresso em destaque, valor monoespaçado (`HubMonoValue` recebe a mesma cor) |
| `HubAccentHoverBrush` | estado de passagem do mouse |
| `HubAccentPressedBrush` | estado pressionado/selecionado |
| `HubTextOnAccentBrush` | texto/ícone sobre um bloco com fundo de destaque (ex.: selo `SIGLA ANATEL`, ícone do cabeçalho) |
| `HubMonoValue` | valor monoespaçado em destaque — mesmo valor de `HubAccentBrush` |

Quem calcula e grava: `Services/AccentTheme.cs` (`Apply`). Quem consome **nunca** usa cor literal:
`{StaticResource HubAccentBrush}` no XAML ou `Application.Current.Resources["HubAccentBrush"]` no
código. Como o brush é uma instância única e mutável, trocar `Brush.Color` repinta os elementos já
montados — não é preciso reconstruir a tela.

## 1.1 Saturação (15/12/2026)

O HUB mantém a **matiz** do destaque do Windows e reduz a saturação (HSL) em **7%**
(`AccentTheme.FatorSaturacao = 0.93`); o ajuste de contraste AA continua valendo depois disso. Um
teto fixo de 24% foi testado antes e deixou a cor fosca demais — voltou-se à saturação do sistema
menos os 7%. A saturação efetiva aparece em `--accent` (`fator_saturacao`, `saturacao_efetiva`).

## 1.2 Cobertura dos controles do WinUI

Os controles nativos (botão de destaque, ToggleSwitch, RadioButton, CheckBox, seleção de lista,
hyperlink, progresso, foco do TextBox) não usam os tokens do HUB: eles puxam `AccentFillColor*Brush`,
`AccentTextFillColor*Brush` e `SystemAccentColor*` do dicionário do WinUI. O HUB assume essas chaves:
declara em `App.xaml` (vale na criação do controle) e `AccentTheme` reescreve as **instâncias de brush
do próprio framework** a cada mudança de cor (`AplicarNosBrushesDoWinUI`, ~52 instâncias) — é o que
faz o toggle/botão/seleção acompanharem a cor ajustada **ao vivo**, sem reiniciar. O `--accent` mostra
quantas instâncias foram corrigidas (`brushes_winui_corrigidos`).

## 2. Ajuste de contraste (AA)

`AccentTheme.AjustarContraste` mantém matiz e saturação e mexe só na luminosidade até atingir
**4,5:1** (WCAG AA, texto normal) contra o cartão do tema ativo — escurece no tema claro, clareia
no escuro. Se nem o extremo alcançar o alvo (não acontece com cores sRGB comuns, mas está tratado),
aplica a cor escolhida pelo usuário **sem ajuste** (decisão do dono, 15/12/2026).

O texto sobre o destaque (`HubTextOnAccentBrush`) escolhe preto (`#0D1117`) ou branco pela
luminância do destaque, garantindo contraste no selo.

## 3. Atualização reativa (sem polling)

`AccentTheme.Watch(janela)` pendura um `SetWindowSubclass` na janela principal e escuta:

- `WM_DWMCOLORIZATIONCOLORCHANGED` (0x0320) — aviso real de mudança de cor de destaque/colorização;
- `WM_SETTINGCHANGE` (0x001A) — mudanças de tema pessoal (inclui "cores de destaque");
- `WM_THEMECHANGED` (0x031A).

O tratamento só agenda `AccentTheme.Apply` no `DispatcherQueue` (não mexe em XAML dentro do
`WndProc`). **Não existe timer nem polling**: o único disparo alternativo é a ativação da janela
(`MainWindow.Activated` → `Apply("foco")`), que é idempotente — quando a cor não mudou, nada é
tocado. O log (`hub.log`) registra a origem a cada mudança real:
`acento: origem=WM_DWMCOLORIZATIONCOLORCHANGED — #RRGGBB/tema=escuro/aa=6.12/ajustada=nao`.

## 4. Fallback

`UISettings.GetColorValue(UIColorType.Accent)` é a fonte. Se falhar (ou vier preta/transparente),
lê `HKCU\Software\Microsoft\Windows\DWM\AccentColor` (0xAABBGGRR); se ainda falhar, usa o azul do
HUB (`#3FA7D6`, `AccentTheme.Reserva`) e marca `UsandoReserva` no diagnóstico e no log.

## 5. Exceções (não seguem a cor de destaque)

| Cor | Onde | Por quê |
|---|---|---|
| `HubOk` `#FF6CD68A` / `#FF1B6B3A`, `HubWarn` `#FFE8B84B` / `#FF8A5A00`, `HubBad` `#FFE87A7A` / `#FFB4232C`, `HubUnknown` `#FF8A8A8A` / `#FF555555` | bolinha de estado, avisos, erros (`App.xaml`, tema claro/escuro) | **semânticas**: verde = ok, amarelo = atenção, vermelho = erro, cinza = desconhecido. Alinhadas a `SQ-008`/`HOME-002` — cor de destaque não mudaria o significado |
| `#33FF5C5C` | faixa de erro da busca rápida (`Views/CommandHud.xaml`) | semântica (erro) |
| `#FFFF9F9F` | aviso de atalho global na janela principal (`MainWindow.xaml`) | semântica (aviso) |
| `#FFB4232C` (`HubDangerButton`) | botão destrutivo (`App.xaml`) | semântica (ação irreversível) |
| superfícies/estruturais (`HubPageBackground`, `HubCardBackground`, `HubStroke`, `HubHudBackground`, `HubTile`, `HubDimText`, `#F21B1D26`…) | fundo, cartão, borda, texto apagado | neutras de estrutura — o par claro/escuro já está nos dicionários de tema |
| `Assets/app.ico` / `app.png` | ícone do produto | **marca** |
| `AccentFillColorDefaultBrush` e afins (botão `AccentButtonStyle`, indicador de seleção do menu, `ToggleSwitch` ligado) | controles do WinUI | o WinUI já usa a cor de destaque do Windows e calcula o par fundo/texto dele; sobrescrever com o nosso tom ajustado quebraria o contraste que o próprio controle escolhe |
| ícone da bandeja/Windows, avatar | sistema | **terceiros** |

## 5.1 Exceção: toggle da lista de ferramentas (15/12/2026)

O `ToggleSwitch` de cada item do menu lateral **não** segue o destaque: usa o cinza dos subtítulos
(`HubNavToggleOn` = `TextFillColorSecondary`: `#C5FFFFFF` no escuro, `#9E000000` no claro) e o texto
da página no botão. Sobrescrito só no `DataTemplate` do item (`ToggleSwitch.Resources` →
`ToggleSwitchFillOn*`, `ToggleSwitchStrokeOn*`, `ToggleSwitchKnobFillOn*`); os demais `ToggleSwitch`
do app continuam na cor de destaque.

## 6. Títulos de seção

Caixa alta + `HubAccentBrush`: `MainWindow.AddBlock` aplica `ToUpperInvariant()` no cabeçalho (vale
para "Para que serve", "Como executar", "Visibilidade"…), e o cabeçalho do painel de dados extras da
Consulta SSE (`Views/SseExtras.cs`) usa o mesmo padrão. O selo **SIGLA ANATEL** já está em caixa
alta e passou a usar `HubTextOnAccentBrush`.

## 7. Checklist para componente novo

1. Destaque → `HubAccentBrush` (+ hover/pressed quando houver estado).
2. Texto sobre destaque → `HubTextOnAccentBrush`.
3. Precisa de cor fora da família? Então é **semântica, marca ou terceiros** — e entra na tabela §5
   antes do merge (o mesmo vale para mudar uma exceção existente).
4. Não crie `Timer`/`DispatcherQueueTimer` para acompanhar tema ou destaque: use o token.

## 8. Verificação

```
AnalistaHub.exe --accent                      # JSON: sistema, efetiva, contraste, reserva, forcada
AnalistaHub.exe --accent --accent-sim "#2A2C33"   # força uma cor e mostra o ajuste AA aplicado
ANALISTAHUB_TESTE=1 AnalistaHub.exe --page home --accent-sim "#FF7A1FA2"   # captura por HWND
```

O modo de teste (`--accent-sim`) força a cor **antes** de montar a janela — é assim que a prova
visual confere o token sem trocar a cor do Windows de quem está trabalhando na máquina.
