using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.UI.Text;
using MdBlock = Markdig.Syntax.Block;
using MdInline = Markdig.Syntax.Inlines.Inline;

namespace AnalistaHub.Services;

/// <summary>
/// UPD-012 — markdown do "O que mudou".
///
/// Antes cada linha física do CHANGELOG_PUBLIC virava um <see cref="TextBlock"/> (só `**negrito**` e
/// `- item`): frase quebrada em duas linhas aparecia partida em dois blocos. Agora o texto passa por
/// um parser de verdade (Markdig) e o AST é convertido em elementos do WinUI:
///
///   • headings — `#` é 16 px (aceite do UPD-012); os demais em escala coerente;
///   • listas (com aninhamento), negrito, itálico, código inline, bloco de código e links;
///   • **HTML não é interpretado** (decisão do dono, 15/12/2026): `<b>` sai como texto literal —
///     nada de sanitizador, nada de injeção pela tela.
///
/// Tabelas e imagens ficaram fora do subset (decisão de 15/12/2026): viram texto simples.
/// </summary>
public static class MarkdownView
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .DisableHtml()          // HTML sai como literal
        .Build();

    /// <summary>Monta o painel com o markdown renderizado.</summary>
    public static StackPanel Render(string? markdown)
    {
        var painel = new StackPanel { Spacing = 2 };
        if (string.IsNullOrWhiteSpace(markdown)) return painel;

        var doc = Markdown.Parse(markdown.Replace("\r\n", "\n").Replace('\r', '\n'), Pipeline);
        AdicionarBlocos(painel, doc, nivel: 0);
        return painel;
    }

    /// <summary>Texto do heading conforme o nível (H1 = 16 px, o do aceite).</summary>
    private static double TamanhoDoHeading(int level) => level switch
    {
        1 => 16,
        2 => 14,
        _ => 13
    };

    private static void AdicionarBlocos(StackPanel pai, ContainerBlock blocos, int nivel)
    {
        foreach (var bloco in blocos)
            AdicionarBloco(pai, bloco, nivel);
    }

    private static void AdicionarBloco(StackPanel pai, MdBlock bloco, int nivel)
    {
        switch (bloco)
        {
            case HeadingBlock h:
            {
                var tb = new TextBlock
                {
                    FontSize = TamanhoDoHeading(h.Level),
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, h.Level == 1 ? 2 : 8, 0, 2)
                };
                if (h.Inline is not null) AdicionarInlines(tb.Inlines, h.Inline);
                pai.Children.Add(tb);
                break;
            }

            case ParagraphBlock p:
            {
                var tb = new TextBlock
                {
                    FontSize = 12.5,
                    TextWrapping = TextWrapping.Wrap,
                    IsTextSelectionEnabled = true,
                    Margin = new Thickness(0, 1, 0, 1)
                };
                if (p.Inline is not null) AdicionarInlines(tb.Inlines, p.Inline);
                pai.Children.Add(tb);
                break;
            }

            case ListBlock lista:
            {
                var numero = 0;
                foreach (var item in lista.OfType<ListItemBlock>())
                {
                    numero++;
                    var marcador = lista.IsOrdered ? $"{numero}." : "•";
                    var linha = new Grid { Margin = new Thickness(nivel * 14, 1, 0, 1) };
                    linha.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
                    linha.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                    var marca = new TextBlock
                    {
                        Text = marcador,
                        FontSize = 12.5,
                        Opacity = 0.75,
                        VerticalAlignment = VerticalAlignment.Top
                    };
                    linha.Children.Add(marca);

                    var conteudo = new StackPanel { Spacing = 2 };
                    AdicionarBlocos(conteudo, item, nivel + 1);
                    Grid.SetColumn(conteudo, 1);
                    linha.Children.Add(conteudo);
                    pai.Children.Add(linha);
                }
                break;
            }

            case CodeBlock codigo:
            {
                var texto = ExtrairTextoDeCodigo(codigo);
                var caixa = new Border
                {
                    Background = new SolidColorBrush(UiKit.Card),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(10, 8, 10, 8),
                    Margin = new Thickness(0, 4, 0, 4),
                    Child = new TextBlock
                    {
                        Text = texto,
                        FontFamily = new FontFamily("Consolas"),
                        FontSize = 11.5,
                        TextWrapping = TextWrapping.Wrap,
                        IsTextSelectionEnabled = true
                    }
                };
                pai.Children.Add(caixa);
                break;
            }

            case QuoteBlock citacao:
            {
                var dentro = new StackPanel { Spacing = 2 };
                AdicionarBlocos(dentro, citacao, nivel);
                var caixa = new Border
                {
                    BorderThickness = new Thickness(3, 0, 0, 0),
                    BorderBrush = new SolidColorBrush(UiKit.SubtleStroke),
                    Padding = new Thickness(10, 2, 0, 2),
                    Margin = new Thickness(0, 4, 0, 4),
                    Child = dentro
                };
                pai.Children.Add(caixa);
                break;
            }

            case ThematicBreakBlock:
            {
                pai.Children.Add(new Border
                {
                    Height = 1,
                    Background = new SolidColorBrush(UiKit.SubtleStroke),
                    Margin = new Thickness(0, 6, 0, 6)
                });
                break;
            }

            case LeafBlock folha when folha.Inline is not null:
            {
                var tb = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
                AdicionarInlines(tb.Inlines, folha.Inline);
                pai.Children.Add(tb);
                break;
            }

            case ContainerBlock container:
                AdicionarBlocos(pai, container, nivel);
                break;
        }
    }

    private static string ExtrairTextoDeCodigo(CodeBlock bloco) =>
        string.Join("\n", bloco.Lines.Lines.Take(bloco.Lines.Count).Select(l => l.ToString()));

    private static void AdicionarInlines(InlineCollection alvo, ContainerInline raiz)
    {
        foreach (var inline in raiz)
        {
            switch (inline)
            {
                case LiteralInline literal:
                    alvo.Add(new Run { Text = literal.Content.ToString() });
                    break;

                case EmphasisInline enfase:
                {
                    // DelimiterCount 2 (ou 3) = negrito; 1 = itálico
                    var negrito = enfase.DelimiterCount >= 2;
                    var italico = enfase.DelimiterCount == 1 || enfase.DelimiterCount == 3;
                    foreach (var filho in enfase)
                    {
                        var run = RunDe(filho, negrito, italico);
                        if (run is not null) alvo.Add(run);
                    }
                    break;
                }

                case CodeInline codigo:
                    alvo.Add(new Run
                    {
                        Text = codigo.Content,
                        FontFamily = new FontFamily("Consolas")
                    });
                    break;

                case LinkInline link:
                {
                    // Imagens ficam fora do subset: mostra o texto alternativo.
                    if (link.IsImage)
                    {
                        var alt = link.FirstChild is LiteralInline l ? l.Content.ToString() : link.Url ?? "";
                        alvo.Add(new Run { Text = alt });
                        break;
                    }

                    var url = link.Url ?? "";
                    var permitido = url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                                    url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                                    url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase);
                    if (!permitido)
                    {
                        // link sem esquema seguro: vira texto (o que está entre parênteses é o próprio endereço)
                        foreach (var filho in link)
                        {
                            var run = RunDe(filho, false, false);
                            if (run is not null) alvo.Add(run);
                        }
                        break;
                    }

                    var hyperlink = new Hyperlink { NavigateUri = new Uri(url) };
                    foreach (var filho in link)
                    {
                        var run = RunDe(filho, false, false);
                        if (run is not null) hyperlink.Inlines.Add(run);
                    }
                    alvo.Add(hyperlink);
                    break;
                }

                case AutolinkInline auto when auto.IsEmail ||
                                             auto.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase):
                {
                    var urlStr = auto.IsEmail ? "mailto:" + auto.Url : auto.Url;
                    var hyperlink = new Hyperlink { NavigateUri = new Uri(urlStr) };
                    hyperlink.Inlines.Add(new Run { Text = auto.Url });
                    alvo.Add(hyperlink);
                    break;
                }

                case LineBreakInline quebra:
                    if (quebra.IsHard) alvo.Add(new LineBreak());
                    else alvo.Add(new Run { Text = " " });
                    break;

                case HtmlInline html:
                    // DisableHtml já transforma em literal; se algum escapar, sai como texto.
                    alvo.Add(new Run { Text = html.Tag });
                    break;

                case ContainerInline container:
                    foreach (var filho in container)
                    {
                        var run = RunDe(filho, false, false);
                        if (run is not null) alvo.Add(run);
                    }
                    break;
            }
        }
    }

    /// <summary>Run simples para filhos de ênfase/link (mantém negrito/itálico e o literal).</summary>
    private static Run? RunDe(MdInline inline, bool negrito, bool italico)
    {
        string? texto = inline switch
        {
            LiteralInline l => l.Content.ToString(),
            CodeInline c => c.Content,
            HtmlInline h => h.Tag,
            LineBreakInline => " ",
            _ => null
        };
        if (texto is null) return null;

        var run = new Run { Text = texto };
        if (negrito) run.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        if (italico) run.FontStyle = FontStyle.Italic;
        if (inline is CodeInline) run.FontFamily = new FontFamily("Consolas");
        return run;
    }
}
