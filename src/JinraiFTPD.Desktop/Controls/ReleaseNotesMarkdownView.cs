// ============================================================================
// ファイル名 : ReleaseNotesMarkdownView.cs
// 機能概要   : Avalonia TextBlock 向けに安全な Markdown リリースノートブロックをインライン描画する添付プロパティ
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using JinraiFTPD.Core;

namespace JinraiFTPD.Desktop.Controls;

/// <summary>
/// [ReleaseNotesMarkdown] 外部ライブラリ不要で <see cref="ReleaseNotesBlock"/> を <see cref="TextBlock.Inlines"/> へ安全描画する添付プロパティ群です。
/// </summary>
public static class ReleaseNotesMarkdown
{
    private static readonly IBrush HeadingBrush = Brush.Parse("#F8FAFC");
    private static readonly IBrush Heading2Brush = Brush.Parse("#BAE6FD");
    private static readonly IBrush Heading3Brush = Brush.Parse("#7DD3FC");
    private static readonly IBrush BodyBrush = Brush.Parse("#CBD5E1");
    private static readonly IBrush CodeForeground = Brush.Parse("#FDE68A");
    private static readonly IBrush CodeBackground = Brush.Parse("#1E293B");
    private static readonly IBrush LinkForeground = Brush.Parse("#38BDF8");
    private static readonly FontFamily CodeFontFamily = new("Consolas");

    /// <summary>描画対象の <see cref="ReleaseNotesBlock"/> を指定する添付プロパティ。</summary>
    public static readonly AttachedProperty<ReleaseNotesBlock?> BlockProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, ReleaseNotesBlock?>(
            "Block",
            typeof(ReleaseNotesMarkdown));

    /// <summary>安全リンククリック時に実行するコマンドを指定する添付プロパティ。</summary>
    public static readonly AttachedProperty<ICommand?> LinkCommandProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, ICommand?>(
            "LinkCommand",
            typeof(ReleaseNotesMarkdown));

    static ReleaseNotesMarkdown()
    {
        BlockProperty.Changed.AddClassHandler<TextBlock>((tb, _) => RenderBlock(tb));
        LinkCommandProperty.Changed.AddClassHandler<TextBlock>((tb, _) => RenderBlock(tb));
    }

    public static ReleaseNotesBlock? GetBlock(TextBlock element) => element.GetValue(BlockProperty);
    public static void SetBlock(TextBlock element, ReleaseNotesBlock? value) => element.SetValue(BlockProperty, value);
    public static ICommand? GetLinkCommand(TextBlock element) => element.GetValue(LinkCommandProperty);
    public static void SetLinkCommand(TextBlock element, ICommand? value) => element.SetValue(LinkCommandProperty, value);

    private static void RenderBlock(TextBlock textBlock)
    {
        textBlock.Inlines ??= [];
        textBlock.Inlines.Clear();

        ReleaseNotesBlock? block = GetBlock(textBlock);
        if (block is null)
        {
            return;
        }

        ICommand? linkCommand = GetLinkCommand(textBlock);
        textBlock.TextWrapping = TextWrapping.Wrap;

        switch (block.Kind)
        {
            case ReleaseNotesBlockKind.Heading1:
                textBlock.FontSize = 15;
                textBlock.FontWeight = FontWeight.Bold;
                textBlock.Foreground = HeadingBrush;
                textBlock.Margin = new Thickness(0, 8, 0, 2);
                break;
            case ReleaseNotesBlockKind.Heading2:
                textBlock.FontSize = 14;
                textBlock.FontWeight = FontWeight.Bold;
                textBlock.Foreground = Heading2Brush;
                textBlock.Margin = new Thickness(0, 7, 0, 2);
                break;
            case ReleaseNotesBlockKind.Heading3:
                textBlock.FontSize = 13;
                textBlock.FontWeight = FontWeight.Bold;
                textBlock.Foreground = Heading3Brush;
                textBlock.Margin = new Thickness(0, 6, 0, 2);
                break;
            case ReleaseNotesBlockKind.Heading4:
                textBlock.FontSize = 12.5;
                textBlock.FontWeight = FontWeight.SemiBold;
                textBlock.Foreground = HeadingBrush;
                textBlock.Margin = new Thickness(0, 4, 0, 1);
                break;
            case ReleaseNotesBlockKind.BulletItem:
                textBlock.FontSize = 12;
                textBlock.FontWeight = FontWeight.Normal;
                textBlock.Foreground = BodyBrush;
                textBlock.Margin = new Thickness(8 + (block.IndentLevel * 14), 1, 0, 1);
                textBlock.Inlines.Add(new Run(block.IndentLevel > 0 ? "◦ " : "• ")
                {
                    Foreground = Heading3Brush,
                    FontWeight = FontWeight.Bold,
                });
                break;
            default:
                textBlock.FontSize = 12;
                textBlock.FontWeight = FontWeight.Normal;
                textBlock.Foreground = BodyBrush;
                textBlock.Margin = new Thickness(0, 2, 0, 2);
                break;
        }

        foreach (ReleaseNotesInline inline in block.Inlines)
        {
            switch (inline.Kind)
            {
                case ReleaseNotesInlineKind.Bold:
                    textBlock.Inlines.Add(new Run(inline.Text) { FontWeight = FontWeight.Bold, Foreground = HeadingBrush });
                    break;
                case ReleaseNotesInlineKind.Code:
                    textBlock.Inlines.Add(new Run($" {inline.Text} ")
                    {
                        FontFamily = CodeFontFamily,
                        Foreground = CodeForeground,
                        Background = CodeBackground,
                    });
                    break;
                case ReleaseNotesInlineKind.Link when ReleaseNotesMarkdownParser.IsSafeHttpsUrl(inline.Url, out string safeUrl):
                {
                    var linkBtn = new Button
                    {
                        Content = new TextBlock
                        {
                            Text = inline.Text,
                            Foreground = LinkForeground,
                            TextDecorations = TextDecorations.Underline,
                            FontSize = textBlock.FontSize,
                        },
                        Command = linkCommand,
                        CommandParameter = safeUrl,
                        Background = Brushes.Transparent,
                        BorderThickness = new Thickness(0),
                        Padding = new Thickness(0),
                        Margin = new Thickness(0),
                        MinWidth = 0,
                        MinHeight = 0,
                        Cursor = new Cursor(StandardCursorType.Hand),
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    ToolTip.SetTip(linkBtn, safeUrl);
                    textBlock.Inlines.Add(new InlineUIContainer(linkBtn) { BaselineAlignment = BaselineAlignment.Baseline });
                    break;
                }
                default:
                    textBlock.Inlines.Add(new Run(inline.Text));
                    break;
            }
        }
    }
}

