using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace WinToys.Services
{
    public static class MarkdownRenderer
    {
        private static readonly Brush TextBrush = CreateFrozenBrush(243, 244, 246);
        private static readonly Brush HeadingBrush = CreateFrozenBrush(255, 255, 255);
        private static readonly Brush MutedBrush = CreateFrozenBrush(148, 163, 184);
        private static readonly Brush CodeBgBrush = CreateFrozenBrush(20, 21, 27);
        private static readonly Brush CodeBorderBrush = CreateFrozenBrush(48, 52, 68);
        private static readonly Brush InlineCodeBgBrush = CreateFrozenBrush(42, 46, 61);
        private static readonly Brush InlineCodeFgBrush = CreateFrozenBrush(125, 211, 252);
        private static readonly Brush QuoteBorderBrush = CreateFrozenBrush(139, 92, 246);
        private static readonly Brush QuoteBgBrush = CreateFrozenBrush(36, 37, 48);
        private static readonly Brush LinkBrush = CreateFrozenBrush(56, 189, 248);
        private static readonly Brush DividerBrush = CreateFrozenBrush(58, 62, 78);
        private static readonly Brush TableHeaderBgBrush = CreateFrozenBrush(40, 42, 54);
        private static readonly Brush TableBorderBrush = CreateFrozenBrush(58, 62, 78);

        private static readonly FontFamily BodyFont = new FontFamily("Microsoft YaHei UI, Segoe UI");
        private static readonly FontFamily MonoFont = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI");

        public static FlowDocument Render(string markdown)
        {
            FlowDocument doc = new FlowDocument();
            doc.PagePadding = new Thickness(4, 2, 6, 4);
            doc.FontFamily = BodyFont;
            doc.FontSize = 14;
            doc.Foreground = TextBrush;
            doc.TextAlignment = TextAlignment.Left;

            if (string.IsNullOrWhiteSpace(markdown))
            {
                return doc;
            }

            string normalized = markdown.Replace("\r\n", "\n").Replace('\r', '\n');
            string[] lines = normalized.Split('\n');
            int i = 0;

            while (i < lines.Length)
            {
                string line = lines[i];
                string trimmed = line.Trim();

                if (trimmed.Length == 0)
                {
                    i++;
                    continue;
                }

                // 1. Fenced code block (```lang ... ```)
                if (trimmed.StartsWith("```", StringComparison.Ordinal))
                {
                    string lang = trimmed.Substring(3).Trim();
                    StringBuilder codeSb = new StringBuilder();
                    i++;
                    while (i < lines.Length)
                    {
                        if (lines[i].Trim().StartsWith("```", StringComparison.Ordinal))
                        {
                            i++;
                            break;
                        }
                        if (codeSb.Length > 0) codeSb.Append('\n');
                        codeSb.Append(lines[i]);
                        i++;
                    }
                    doc.Blocks.Add(BuildCodeBlock(lang, codeSb.ToString()));
                    continue;
                }

                // 2. Horizontal rule (---, ***, ___)
                if (IsHorizontalRule(trimmed))
                {
                    Border hr = new Border();
                    hr.Height = 1;
                    hr.Background = DividerBrush;
                    hr.Margin = new Thickness(0, 6, 0, 6);
                    doc.Blocks.Add(new BlockUIContainer(hr));
                    i++;
                    continue;
                }

                // 3. Heading (# ... ######)
                int headingLevel = GetHeadingLevel(trimmed);
                if (headingLevel > 0)
                {
                    string headingText = trimmed.Substring(headingLevel).Trim();
                    doc.Blocks.Add(BuildHeading(headingLevel, headingText));
                    i++;
                    continue;
                }

                // 4. Blockquote (> ...)
                if (trimmed.StartsWith(">", StringComparison.Ordinal))
                {
                    List<string> quoteLines = new List<string>();
                    while (i < lines.Length && lines[i].Trim().StartsWith(">", StringComparison.Ordinal))
                    {
                        string qLine = lines[i].Trim().Substring(1).TrimStart();
                        quoteLines.Add(qLine);
                        i++;
                    }
                    doc.Blocks.Add(BuildBlockquote(quoteLines));
                    continue;
                }

                // 5. Markdown Table (| ... |)
                if (trimmed.StartsWith("|", StringComparison.Ordinal) &&
                    i + 1 < lines.Length &&
                    IsTableSeparatorLine(lines[i + 1].Trim()))
                {
                    List<string[]> rows = new List<string[]>();
                    rows.Add(SplitTableRow(trimmed));
                    i += 2; // Skip header and separator
                    while (i < lines.Length && lines[i].Trim().StartsWith("|", StringComparison.Ordinal))
                    {
                        rows.Add(SplitTableRow(lines[i].Trim()));
                        i++;
                    }
                    doc.Blocks.Add(BuildTable(rows));
                    continue;
                }

                // 6. Unordered List (- , * , + )
                if (IsUnorderedListItem(line))
                {
                    List list = new List();
                    list.MarkerStyle = TextMarkerStyle.Disc;
                    list.Margin = new Thickness(0, 3, 0, 5);
                    list.Padding = new Thickness(20, 0, 0, 0);
                    while (i < lines.Length && IsUnorderedListItem(lines[i]))
                    {
                        string itemText = StripUnorderedMarker(lines[i]);
                        Paragraph p = CreateBaseParagraph(0, 2);
                        AddInlines(p.Inlines, itemText);
                        list.ListItems.Add(new ListItem(p));
                        i++;
                    }
                    doc.Blocks.Add(list);
                    continue;
                }

                // 7. Ordered List (1. , 2. )
                if (IsOrderedListItem(line))
                {
                    List list = new List();
                    list.MarkerStyle = TextMarkerStyle.Decimal;
                    list.Margin = new Thickness(0, 3, 0, 5);
                    list.Padding = new Thickness(22, 0, 0, 0);
                    while (i < lines.Length && IsOrderedListItem(lines[i]))
                    {
                        string itemText = StripOrderedMarker(lines[i]);
                        Paragraph p = CreateBaseParagraph(0, 2);
                        AddInlines(p.Inlines, itemText);
                        list.ListItems.Add(new ListItem(p));
                        i++;
                    }
                    doc.Blocks.Add(list);
                    continue;
                }

                // 8. Standard Paragraph (merge consecutive plain lines until blank or block start)
                StringBuilder paraSb = new StringBuilder();
                while (i < lines.Length)
                {
                    string cur = lines[i];
                    string curTrim = cur.Trim();
                    if (curTrim.Length == 0 ||
                        curTrim.StartsWith("```", StringComparison.Ordinal) ||
                        curTrim.StartsWith(">", StringComparison.Ordinal) ||
                        GetHeadingLevel(curTrim) > 0 ||
                        IsHorizontalRule(curTrim) ||
                        IsUnorderedListItem(cur) ||
                        IsOrderedListItem(cur))
                    {
                        break;
                    }
                    if (paraSb.Length > 0) paraSb.Append('\n');
                    paraSb.Append(cur);
                    i++;
                }

                if (paraSb.Length > 0)
                {
                    Paragraph p = CreateBaseParagraph(2, 6);
                    AddInlines(p.Inlines, paraSb.ToString());
                    doc.Blocks.Add(p);
                }
            }

            return doc;
        }

        private static Paragraph BuildHeading(int level, string text)
        {
            Paragraph p = new Paragraph();
            p.Foreground = HeadingBrush;
            p.FontWeight = FontWeights.Bold;
            p.LineHeight = 24;
            switch (level)
            {
                case 1:
                    p.FontSize = 18;
                    p.Margin = new Thickness(0, 6, 0, 6);
                    break;
                case 2:
                    p.FontSize = 16.5;
                    p.Margin = new Thickness(0, 5, 0, 5);
                    break;
                case 3:
                    p.FontSize = 15;
                    p.Margin = new Thickness(0, 4, 0, 4);
                    break;
                default:
                    p.FontSize = 14;
                    p.Margin = new Thickness(0, 3, 0, 3);
                    break;
            }
            AddInlines(p.Inlines, text);
            return p;
        }

        private static Section BuildCodeBlock(string lang, string code)
        {
            Section section = new Section();
            section.Background = CodeBgBrush;
            section.BorderBrush = CodeBorderBrush;
            section.BorderThickness = new Thickness(1);
            section.Padding = new Thickness(10, 8, 10, 8);
            section.Margin = new Thickness(0, 4, 0, 8);

            if (!string.IsNullOrWhiteSpace(lang))
            {
                Paragraph langPara = new Paragraph();
                langPara.Margin = new Thickness(0, 0, 0, 4);
                Run langRun = new Run(lang.ToLowerInvariant());
                langRun.FontFamily = MonoFont;
                langRun.FontSize = 11;
                langRun.Foreground = MutedBrush;
                langPara.Inlines.Add(langRun);
                section.Blocks.Add(langPara);
            }

            Paragraph codePara = new Paragraph();
            codePara.Margin = new Thickness(0);
            codePara.LineHeight = 19;
            Run codeRun = new Run(code);
            codeRun.FontFamily = MonoFont;
            codeRun.FontSize = 12.8;
            codeRun.Foreground = TextBrush;
            codePara.Inlines.Add(codeRun);
            section.Blocks.Add(codePara);

            return section;
        }

        private static Section BuildBlockquote(List<string> quoteLines)
        {
            Section section = new Section();
            section.Background = QuoteBgBrush;
            section.BorderBrush = QuoteBorderBrush;
            section.BorderThickness = new Thickness(3, 0, 0, 0);
            section.Padding = new Thickness(10, 5, 8, 5);
            section.Margin = new Thickness(0, 4, 0, 6);

            Paragraph p = CreateBaseParagraph(0, 0);
            p.Foreground = CreateFrozenBrush(209, 213, 219);
            AddInlines(p.Inlines, string.Join("\n", quoteLines.ToArray()));
            section.Blocks.Add(p);
            return section;
        }

        private static Table BuildTable(List<string[]> rows)
        {
            Table table = new Table();
            table.CellSpacing = 0;
            table.BorderBrush = TableBorderBrush;
            table.BorderThickness = new Thickness(1);
            table.Margin = new Thickness(0, 4, 0, 8);

            int colCount = 0;
            for (int r = 0; r < rows.Count; r++)
            {
                if (rows[r].Length > colCount) colCount = rows[r].Length;
            }
            for (int c = 0; c < colCount; c++)
            {
                table.Columns.Add(new TableColumn());
            }

            TableRowGroup trg = new TableRowGroup();
            for (int r = 0; r < rows.Count; r++)
            {
                TableRow tr = new TableRow();
                if (r == 0) tr.Background = TableHeaderBgBrush;

                for (int c = 0; c < colCount; c++)
                {
                    string cellText = (c < rows[r].Length) ? rows[r][c] : "";
                    Paragraph p = CreateBaseParagraph(0, 0);
                    p.FontSize = 13;
                    if (r == 0) p.FontWeight = FontWeights.SemiBold;
                    AddInlines(p.Inlines, cellText);

                    TableCell cell = new TableCell(p);
                    cell.BorderBrush = TableBorderBrush;
                    cell.BorderThickness = new Thickness(0.5);
                    cell.Padding = new Thickness(8, 5, 8, 5);
                    tr.Cells.Add(cell);
                }
                trg.Rows.Add(tr);
            }
            table.RowGroups.Add(trg);
            return table;
        }

        private static void AddInlines(InlineCollection inlines, string text)
        {
            if (string.IsNullOrEmpty(text)) return;

            int i = 0;
            StringBuilder plain = new StringBuilder();

            while (i < text.Length)
            {
                // 1. Inline code: `code`
                if (text[i] == '`')
                {
                    int close = text.IndexOf('`', i + 1);
                    if (close > i + 1)
                    {
                        FlushPlain(inlines, plain);
                        string codeText = text.Substring(i + 1, close - i - 1);
                        Span codeSpan = new Span(new Run(" " + codeText + " "));
                        codeSpan.FontFamily = MonoFont;
                        codeSpan.FontSize = 12.8;
                        codeSpan.Background = InlineCodeBgBrush;
                        codeSpan.Foreground = InlineCodeFgBrush;
                        inlines.Add(codeSpan);
                        i = close + 1;
                        continue;
                    }
                }

                // 2. Link: [label](https://...)
                if (text[i] == '[')
                {
                    int closeBracket = text.IndexOf(']', i + 1);
                    if (closeBracket > i + 1 && closeBracket + 1 < text.Length && text[closeBracket + 1] == '(')
                    {
                        int closeParen = text.IndexOf(')', closeBracket + 2);
                        if (closeParen > closeBracket + 2)
                        {
                            string label = text.Substring(i + 1, closeBracket - i - 1);
                            string url = text.Substring(closeBracket + 2, closeParen - closeBracket - 2).Trim();
                            Uri uri;
                            if (Uri.TryCreate(url, UriKind.Absolute, out uri) &&
                                (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                            {
                                FlushPlain(inlines, plain);
                                Hyperlink link = new Hyperlink(new Run(label));
                                link.NavigateUri = uri;
                                link.Foreground = LinkBrush;
                                link.Click += delegate(object s, RoutedEventArgs e)
                                {
                                    try
                                    {
                                        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
                                    }
                                    catch
                                    {
                                    }
                                };
                                inlines.Add(link);
                                i = closeParen + 1;
                                continue;
                            }
                        }
                    }
                }

                // 3. Bold+Italic: ***text***
                if (i + 2 < text.Length && string.Compare(text, i, "***", 0, 3, StringComparison.Ordinal) == 0)
                {
                    int close = text.IndexOf("***", i + 3, StringComparison.Ordinal);
                    if (close > i + 3)
                    {
                        FlushPlain(inlines, plain);
                        string inner = text.Substring(i + 3, close - i - 3);
                        Bold bold = new Bold();
                        bold.Foreground = HeadingBrush;
                        Italic italic = new Italic();
                        AddInlines(italic.Inlines, inner);
                        bold.Inlines.Add(italic);
                        inlines.Add(bold);
                        i = close + 3;
                        continue;
                    }
                }

                // 4. Bold: **text** or __text__
                if (i + 1 < text.Length &&
                    ((text[i] == '*' && text[i + 1] == '*') || (text[i] == '_' && text[i + 1] == '_')))
                {
                    string marker = text.Substring(i, 2);
                    int close = text.IndexOf(marker, i + 2, StringComparison.Ordinal);
                    if (close > i + 2)
                    {
                        FlushPlain(inlines, plain);
                        string inner = text.Substring(i + 2, close - i - 2);
                        Bold bold = new Bold();
                        bold.Foreground = HeadingBrush;
                        AddInlines(bold.Inlines, inner);
                        inlines.Add(bold);
                        i = close + 2;
                        continue;
                    }
                }

                // 5. Italic: *text* (require non-space after opening * to avoid matching multiplication)
                if (text[i] == '*' && i + 1 < text.Length && !char.IsWhiteSpace(text[i + 1]))
                {
                    int close = text.IndexOf('*', i + 1);
                    if (close > i + 1 && !char.IsWhiteSpace(text[close - 1]))
                    {
                        FlushPlain(inlines, plain);
                        string inner = text.Substring(i + 1, close - i - 1);
                        Italic italic = new Italic();
                        AddInlines(italic.Inlines, inner);
                        inlines.Add(italic);
                        i = close + 1;
                        continue;
                    }
                }

                if (text[i] == '\n')
                {
                    FlushPlain(inlines, plain);
                    inlines.Add(new LineBreak());
                    i++;
                    continue;
                }

                plain.Append(text[i]);
                i++;
            }

            FlushPlain(inlines, plain);
        }

        private static void FlushPlain(InlineCollection inlines, StringBuilder plain)
        {
            if (plain.Length == 0) return;
            inlines.Add(new Run(plain.ToString()));
            plain.Length = 0;
        }

        private static Paragraph CreateBaseParagraph(double topMargin, double bottomMargin)
        {
            Paragraph p = new Paragraph();
            p.Margin = new Thickness(0, topMargin, 0, bottomMargin);
            p.LineHeight = 22;
            return p;
        }

        private static int GetHeadingLevel(string trimmedLine)
        {
            int count = 0;
            while (count < trimmedLine.Length && count < 6 && trimmedLine[count] == '#')
            {
                count++;
            }
            if (count > 0 && count < trimmedLine.Length && char.IsWhiteSpace(trimmedLine[count]))
            {
                return count;
            }
            return 0;
        }

        private static bool IsHorizontalRule(string trimmed)
        {
            if (trimmed.Length < 3) return false;
            return Regex.IsMatch(trimmed, @"^([-*_])(\s*\1){2,}$");
        }

        private static bool IsUnorderedListItem(string line)
        {
            string t = line.TrimStart();
            return t.StartsWith("- ", StringComparison.Ordinal) ||
                   t.StartsWith("* ", StringComparison.Ordinal) ||
                   t.StartsWith("+ ", StringComparison.Ordinal);
        }

        private static string StripUnorderedMarker(string line)
        {
            string t = line.TrimStart();
            return t.Length >= 2 ? t.Substring(2).TrimStart() : t;
        }

        private static bool IsOrderedListItem(string line)
        {
            return Regex.IsMatch(line.TrimStart(), @"^\d+\.\s+");
        }

        private static string StripOrderedMarker(string line)
        {
            return Regex.Replace(line.TrimStart(), @"^\d+\.\s+", "");
        }

        private static bool IsTableSeparatorLine(string trimmed)
        {
            return trimmed.StartsWith("|", StringComparison.Ordinal) &&
                   Regex.IsMatch(trimmed, @"^\|[\s:\-\|]+\|?$");
        }

        private static string[] SplitTableRow(string trimmed)
        {
            string s = trimmed.Trim();
            if (s.StartsWith("|", StringComparison.Ordinal)) s = s.Substring(1);
            if (s.EndsWith("|", StringComparison.Ordinal)) s = s.Substring(0, s.Length - 1);
            string[] parts = s.Split('|');
            for (int i = 0; i < parts.Length; i++)
            {
                parts[i] = parts[i].Trim();
            }
            return parts;
        }

        private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
        {
            SolidColorBrush brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }
    }
}
