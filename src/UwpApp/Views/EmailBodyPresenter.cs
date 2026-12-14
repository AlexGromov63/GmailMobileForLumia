using System;
using System.Collections.Generic;
using System.Text;
using Windows.System;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Documents;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using GmailMobile.Localization;
using GmailMobile.Services;

namespace GmailMobile.Views
{
    // Maps decoded body lines to UWP text elements. Links open through the
    // system launcher; images use the platform bitmap decoder. No email script
    // or active HTML is executed.
    internal static class EmailBodyPresenter
    {
        // A pathological page can contain thousands of one-character styled
        // spans. Building that many XAML elements freezes a 1 GB phone, so the
        // page falls back to a single selectable plain-text block.
        private const int MaxElements = 3000;

        internal static FrameworkElement Build(IReadOnlyList<BodyLine> lines, Func<string, Uri> resolveImage = null)
        {
            if (lines == null || lines.Count == 0) return new StackPanel();
            int estimate = lines.Count;
            for (int i = 0; i < lines.Count && estimate <= MaxElements; i++)
                estimate += lines[i].Spans.Count;
            if (estimate > MaxElements) return PlainText(lines);

            var panel = new StackPanel();
            int imageCount = 0;
            for (int i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                if (line.Rule)
                {
                    panel.Children.Add(new Border
                    {
                        Height = 1,
                        Background = Brush("AppDividerBrush"),
                        Margin = new Thickness(0, 7, 0, 9)
                    });
                    continue;
                }
                if (line.IsBlank)
                {
                    if (i < lines.Count - 1) panel.Children.Add(new Border { Height = 10 });
                    continue;
                }
                var fragment = new BodyLine { QuoteDepth = line.QuoteDepth, MarkerLevel = line.MarkerLevel };
                foreach (var span in line.Spans)
                {
                    Uri source = span.IsImage && imageCount < 24 ? resolveImage?.Invoke(span.ImageSource) : null;
                    if (source == null) { fragment.Spans.Add(span); continue; }
                    if (fragment.Spans.Count > 0)
                    {
                        panel.Children.Add(LineElement(fragment));
                        fragment = new BodyLine { QuoteDepth = line.QuoteDepth };
                    }
                    imageCount++;
                    panel.Children.Add(ImageElement(span, source));
                }
                if (fragment.Spans.Count > 0) panel.Children.Add(LineElement(fragment));
            }
            return panel;
        }

        private static FrameworkElement ImageElement(BodySpan span, Uri source)
        {
            var host = new StackPanel { Margin = new Thickness(0, 4, 0, 8) };
            var fallback = new TextBlock { Text = DisplayText(span), TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("AppSecondaryTextBrush") };
            host.Children.Add(fallback);
            var image = new Image { Stretch = Stretch.Uniform, MaxHeight = 720,
                HorizontalAlignment = HorizontalAlignment.Left };
            host.Children.Add(image);
            var bitmap = new BitmapImage { DecodePixelWidth = 720 };
            image.ImageOpened += (sender, args) => fallback.Visibility = Visibility.Collapsed;
            image.ImageFailed += (sender, args) => { image.Source = null; fallback.Visibility = Visibility.Visible; };
            // Detaching a page releases decoded pixels and stops retaining the source.
            host.Unloaded += (sender, args) => image.Source = null;
            image.Source = bitmap;
            bitmap.UriSource = source;
            return host;
        }

        private static FrameworkElement LineElement(BodyLine line)
        {
            bool quoted = line.QuoteDepth > 0;
            var block = new TextBlock
            {
                FontSize = 15,
                LineHeight = 22,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
                Foreground = quoted ? Brush("AppSecondaryTextBrush") : Brush("AppPrimaryTextBrush")
            };
            for (int i = 0; i < line.Spans.Count;)
            {
                var span = line.Spans[i];
                if (span.MarkerLevel >= 0)
                {
                    // List markers read better muted, with a small gap before
                    // the item text.
                    var marker = StyledRun(DisplayText(span), span, block.Foreground);
                    marker.Foreground = Brush("AppSecondaryTextBrush");
                    block.Inlines.Add(marker);
                    block.Inlines.Add(new Run { Text = "\u2002" });
                    i++;
                    continue;
                }
                if (span.Link != null && Uri.TryCreate(span.Link, UriKind.Absolute, out Uri target))
                {
                    var link = new Hyperlink { Foreground = Brush("AppLinkBrush"), TextDecorations = TextDecorations.Underline };
                    int j = i;
                    while (j < line.Spans.Count && line.Spans[j].MarkerLevel < 0 && line.Spans[j].Link == span.Link)
                    {
                        // One Hyperlink, but keep each source fragment's style.
                        var styled = line.Spans[j];
                        var label = new StringBuilder();
                        int stop = j;
                        while (stop < line.Spans.Count && line.Spans[stop].MarkerLevel < 0 &&
                            line.Spans[stop].Link == span.Link && SameFormat(styled, line.Spans[stop]))
                            label.Append(DisplayText(line.Spans[stop++]));
                        link.Inlines.Add(StyledRun(label.ToString(), styled, block.Foreground));
                        j = stop;
                    }
                    link.Click += (sender, args) => _ = OpenLink(target);
                    block.Inlines.Add(link);
                    i = j;
                    continue;
                }
                // Coalesce adjacent plain spans with identical formatting into
                // one Run instead of creating an element per source fragment.
                var text = new StringBuilder(DisplayText(span));
                int end = i + 1;
                while (end < line.Spans.Count && line.Spans[end].Link == null && SameFormat(span, line.Spans[end]))
                    text.Append(DisplayText(line.Spans[end++]));
                block.Inlines.Add(StyledRun(text.ToString(), span, block.Foreground));
                i = end;
            }
            double indent = line.MarkerLevel >= 0 ? 6 + 14 * line.MarkerLevel : 0;
            block.Margin = new Thickness(indent, 0, 0, 3);
            if (!quoted) return block;
            // Quoted text gets a subtle accent bar and muted color, in the
            // style of a modern mail client.
            return new Border
            {
                BorderThickness = new Thickness(3, 0, 0, 0),
                BorderBrush = Brush("AppQuoteBarBrush"),
                Padding = new Thickness(10 + 8 * Math.Min(line.QuoteDepth - 1, 3), 0, 0, 1),
                Margin = new Thickness(indent, 0, 0, 3),
                Child = block
            };
        }

        private static FrameworkElement PlainText(IReadOnlyList<BodyLine> lines)
        {
            var text = new StringBuilder();
            foreach (var line in lines)
            {
                if (line.Rule)
                {
                    text.Append("\u2500\u2500\u2500\u2500");
                    text.Append('\n');
                    continue;
                }
                if (line.IsBlank)
                {
                    text.Append('\n');
                    continue;
                }
                foreach (var span in line.Spans) text.Append(DisplayText(span));
                text.Append('\n');
            }
            return new TextBlock
            {
                Text = text.ToString(),
                FontSize = 15,
                LineHeight = 22,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
                Foreground = Brush("AppPrimaryTextBrush")
            };
        }

        private static bool SameFormat(BodySpan a, BodySpan b) =>
            b.MarkerLevel < 0 &&
            a.Bold == b.Bold && a.Italic == b.Italic && a.Underline == b.Underline &&
            a.Mono == b.Mono && a.Secondary == b.Secondary && a.Large == b.Large;

        // Image placeholders are stored with their alt text so the current UI
        // language is applied at render time, not when the message was parsed.
        private static string DisplayText(BodySpan span)
        {
            if (!span.IsImage) return span.Text;
            string alt = span.ImageAlt;
            if (string.IsNullOrEmpty(alt)) return AppStrings.Current.ReaderInlineImageOnly;
            if (alt.Length > 120) alt = alt.Substring(0, 120);
            return string.Format(AppStrings.Current.Culture, AppStrings.Current.ReaderInlineImage, alt);
        }

        private static Run StyledRun(string text, BodySpan span, Brush foreground)
        {
            var run = new Run { Text = text, Foreground = foreground };
            if (span.Secondary) run.Foreground = Brush("AppSecondaryTextBrush");
            if (span.Bold) run.FontWeight = FontWeights.SemiBold;
            if (span.Italic) run.FontStyle = FontStyle.Italic;
            if (span.Underline) run.TextDecorations = TextDecorations.Underline;
            if (span.Large) run.FontSize = 17;
            if (span.Mono) run.FontFamily = new FontFamily("Consolas");
            return run;
        }

        private static Brush Brush(string key)
        {
            object value = Application.Current.Resources[key];
            return value as Brush ?? new SolidColorBrush(Windows.UI.Colors.Gray);
        }

        private static async System.Threading.Tasks.Task OpenLink(Uri target)
        {
            try { await Launcher.LaunchUriAsync(target); }
            catch (Exception) { /* A handler for the scheme is optional. */ }
        }
    }
}
