using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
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
    // Selectable native text fallback for plain, oversized or unsupported HTML
    // messages. Full HTML layout is handled separately by EmailHtmlPresenter.
    internal static class EmailBodyPresenter
    {
        // A pathological page can contain thousands of one-character styled
        // spans. Building that many XAML elements freezes a 1 GB phone, so the
        // page falls back to a single selectable plain-text block.
        private const int MaxElements = 3000;

        internal static FrameworkElement Build(IReadOnlyList<BodyLine> lines,
            Func<string, CancellationToken, Task<Uri>> resolveImage = null, Brush foreground = null)
        {
            if (lines == null || lines.Count == 0) return new StackPanel();
            foreground = foreground ?? Brush("AppPrimaryTextBrush");
            int estimate = lines.Count;
            for (int i = 0; i < lines.Count && estimate <= MaxElements; i++)
                estimate += lines[i].Spans.Count;
            if (estimate > MaxElements) return PlainText(lines, foreground);

            var panel = new StackPanel();
            int images = 0;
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
                    if (!span.IsImage || resolveImage == null || images >= 24)
                    { fragment.Spans.Add(span); continue; }
                    if (fragment.Spans.Count > 0)
                    {
                        panel.Children.Add(LineElement(fragment, foreground));
                        fragment = new BodyLine { QuoteDepth = line.QuoteDepth };
                    }
                    images++;
                    panel.Children.Add(ImageElement(span, resolveImage));
                }
                if (fragment.Spans.Count > 0) panel.Children.Add(LineElement(fragment, foreground));
            }
            return panel;
        }

        private static FrameworkElement ImageElement(BodySpan span, Func<string, CancellationToken, Task<Uri>> resolve)
        {
            var host = new StackPanel { Margin = new Thickness(0, 4, 0, 8) };
            var label = new TextBlock { Text = DisplayText(span), TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("AppSecondaryTextBrush") };
            // Readable view uses bounded previews rather than expanding every
            // logo to the phone width. Authored dimensions survive the records.
            double width = span.ImageWidth > 0 ? Math.Min(span.ImageWidth, 300) : 120;
            var picture = new Image { Width = width, MaxHeight = 300, Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Left };
            if (span.ImageWidth > 0 && span.ImageHeight > 0) picture.Height = width * span.ImageHeight / span.ImageWidth;
            host.Children.Add(label); host.Children.Add(picture);
            var cancellation = new CancellationTokenSource();
            picture.ImageOpened += (sender, args) => label.Visibility = Visibility.Collapsed;
            picture.ImageFailed += (sender, args) => { picture.Source = null; label.Visibility = Visibility.Visible; };
            host.Unloaded += (sender, args) => { cancellation.Cancel(); picture.Source = null; };
            _ = LoadImageAsync(picture, span.ImageSource, resolve, cancellation.Token);
            return host;
        }
        private static async Task LoadImageAsync(Image image, string source,
            Func<string, CancellationToken, Task<Uri>> resolve, CancellationToken token)
        {
            try
            {
                Uri uri = await resolve(source, token);
                if (uri != null && !token.IsCancellationRequested)
                    image.Source = new BitmapImage { DecodePixelWidth = 320, UriSource = uri };
            }
            catch (Exception) { /* Keep the image's alt label when unavailable. */ }
        }

        private static FrameworkElement LineElement(BodyLine line, Brush foreground)
        {
            bool quoted = line.QuoteDepth > 0;
            var block = new TextBlock
            {
                FontSize = 15,
                LineHeight = 22,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
                Foreground = quoted ? Brush("AppSecondaryTextBrush") : foreground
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
                        link.Inlines.Add(StyledRun(label.ToString(), styled, link.Foreground));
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
            foreach (var span in line.Spans)
                if (span.FontPixels > 15) block.LineHeight = Math.Max(block.LineHeight, Math.Ceiling(span.FontPixels * 1.45));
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

        private static FrameworkElement PlainText(IReadOnlyList<BodyLine> lines, Brush foreground)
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
                Foreground = foreground
            };
        }

        private static bool SameFormat(BodySpan a, BodySpan b) =>
            b.MarkerLevel < 0 &&
            a.Face == b.Face && a.FontPixels == b.FontPixels &&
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
            if (span.FontPixels > 0) run.FontSize = span.FontPixels;
            else if (span.Large) run.FontSize = 17;
            string family = span.Mono ? "Consolas" : MailFonts.Name(span.Face);
            if (family != null) run.FontFamily = new FontFamily(family);
            return run;
        }

        private static Brush Brush(string key)
        {
            var resources = Application.Current?.Resources;
            // A missing theme/app entry must not throw from native IMap.Lookup.
            // Keep the normal app/theme lookup when the requested brush exists.
            try
            {
                if (resources != null && resources.ContainsKey(key))
                {
                    var brush = resources[key] as Brush;
                    if (brush != null) return brush;
                }
            }
            catch (System.Runtime.InteropServices.COMException) { }
            catch (System.Collections.Generic.KeyNotFoundException) { }
            return new SolidColorBrush(Windows.UI.Colors.Gray);
        }

        private static async System.Threading.Tasks.Task OpenLink(Uri target)
        {
            try { await Launcher.LaunchUriAsync(target); }
            catch (Exception) { /* A handler for the scheme is optional. */ }
        }
    }
}
