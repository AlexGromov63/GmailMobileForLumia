using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using GmailMobile.Localization;
using GmailMobile.Models;
using GmailMobile.Services;
using GmailMobile.ViewModels;
using GmailMobile.Views;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Windows.Networking.Sockets;
using Windows.Security.Credentials;
using Windows.Storage;

internal static class Program
{
    private static int passed, failed;
    private static readonly MailAccount Account = new MailAccount("me@example.com", "abcdefghijklmnop");
    private static readonly int[] Chunks = { 1, 3, 7, 64, 8192, 65536, 65537 };
    private static async Task Main()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        await Check("C# 7.3 syntax, project references, XAML resources and localization", SourceChecks);
        await Check("MIME plain UTF-8 and legacy charsets", () => MimeCases());
        await Check("MIME attachments preserve exact bytes", () => AttachmentCases());
        await Check("Empty and unsupported MIME alternatives", () => AlternativeCases());
        await Check("Reader paging, progress, original preservation and cleanup", DocumentCases);
        await Check("Reader cancellation and stale-file cleanup", CancellationCases);
        await Check("IMAP category search and UID-based preview", ImapPreview);
        await Check("IMAP download, mark-read, move and UIDVALIDITY protection", ImapMutations);
        await Check("IMAP literal folder names", ImapLiteralFolders);
        await Check("SMTP UTF-8 headers, body wrapping and recipient validation", SmtpCases);
        await Check("Credential restoration, rejection and empty-vault sign-out", AuthCases);
        await Check("Composer readiness, failure, retry and success", ComposeCases);
        await Check("Mailbox selection and navigation cancellation", MailboxCases);
        await Check("Account subtitle and sign-out confirmation", AccountHeaderCases);
        await Check("Mailbox UID pagination, cyclic categories and bounded cache", MailboxPagingCases);
        await Check("Reader retry, paging commands, cancel and close", ReaderCases);
        await Check("Body records, links and inert HTML", BodyCases);
        await Check("HTML layout markup, progressive CID resources and download batches", HtmlLayoutCases);
        await Check("Native Pivot markup and qualified package asset families", AssetAndPivotCases);
        await ApplicationData.Current.TemporaryFolder.DeleteAsync();
        Console.WriteLine("Checks: " + passed + " groups passed; " + failed + " failed.");
        if (failed > 0) Environment.ExitCode = 1;
    }
    private static async Task Check(string name, Func<Task> run)
    {
        try { await run(); passed++; Console.WriteLine("PASS " + name); }
        catch (Exception ex) { failed++; Console.WriteLine("FAIL " + name + ": " + ex); }
        finally { StreamSocket.Replies.Clear(); StreamSocket.DelayMilliseconds = 0; }
    }
    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    private static void Equal<T>(T expected, T actual, string message) => Assert(Equals(expected, actual), message + " (expected " + expected + ", actual " + actual + ")");
    private static async Task Throws<T>(Func<Task> action) where T : Exception
    {
        try { await action(); } catch (T) { return; }
        throw new Exception("Expected " + typeof(T).Name);
    }
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src/UwpApp/GmailMobile.csproj"))) dir = dir.Parent;
        if (dir == null) throw new Exception("Run checks from the source checkout.");
        return dir.FullName;
    }
    private static Task SourceChecks()
    {
        string root = Path.Combine(Root(), "src/UwpApp");
        foreach (var file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories).Where(p => !p.Contains("/obj/") && !p.Contains("/bin/")))
        {
            string source = File.ReadAllText(file);
            var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp7_3));
            Assert(!tree.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error), "Syntax: " + file);
            Assert(!source.Contains("Array.ConvertAll"), "Array.ConvertAll is unavailable on UWP: " + file);
            // UWP has no string-path StreamReader/StreamWriter constructor;
            // those compile on .NET but fail with CS1503 on Windows.
            Assert(!Regex.IsMatch(source, @"new\s+StreamReader\s*\(\s*(?!new\s+FileStream\s*\()"),
                "StreamReader must wrap a FileStream (no UWP string-path constructor): " + file);
            Assert(!Regex.IsMatch(source, @"new\s+StreamWriter\s*\(\s*"""),
                "StreamWriter must wrap a Stream (no UWP string-path constructor): " + file);
        }
        XNamespace ms = "http://schemas.microsoft.com/developer/msbuild/2003";
        var project = XDocument.Load(Path.Combine(root, "GmailMobile.csproj"));
        string runtimeIdentifiers = (string)project.Descendants(ms + "RuntimeIdentifiers").FirstOrDefault() ?? "";
        Assert(runtimeIdentifiers.Split(';').Contains("win10") && runtimeIdentifiers.Contains("win10-arm") && runtimeIdentifiers.Contains("win10-x86"),
            "PackageReference restore needs declared UAP runtime identifiers");
        Assert(project.Descendants(ms + "Content").Any(e => (string)e.Attribute("Include") == @"Properties\Default.rd.xml"),
            ".NET Native directives must be Content so they enter the package payload");
        foreach (var item in project.Descendants().Where(e => new[] { "Compile", "Page", "ApplicationDefinition", "AppxManifest", "None" }.Contains(e.Name.LocalName)))
            Assert(File.Exists(Path.Combine(root, item.Attribute("Include").Value.Replace('\\', '/'))), "Missing project file: " + item);
        // Reverse direction: every shipping source file must actually be in the
        // project. This is what catches a new view file that code-behind calls.
        var compiled = new HashSet<string>(project.Descendants(ms + "Compile")
            .Select(e => ((string)e.Attribute("Include")).Replace('\\', '/')), StringComparer.OrdinalIgnoreCase);
        var intentionallyExcluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Helpers/EmailParser.cs",    // legacy parser used only by the old test project
            "Helpers/SimpleJson.cs",     // legacy JSON helper used only by the old test project
            "Services/OAuthCredentials.cs" // git-ignored local credentials; app uses app passwords
        };
        foreach (var file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains("/obj/") && !p.Contains("/bin/")))
        {
            string relative = file.Substring(root.Length + 1).Replace('\\', '/');
            Assert(compiled.Contains(relative) || intentionallyExcluded.Contains(relative),
                "Shipping source not in UWP project: " + relative);
        }
        var xamls = Directory.GetFiles(root, "*.xaml", SearchOption.AllDirectories);
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var keys = new HashSet<string>(xamls.SelectMany(f => XDocument.Load(f).Descendants().Attributes(x + "Key")).Select(a => a.Value));
        foreach (var path in xamls)
        {
            string text = File.ReadAllText(path);
            foreach (Match m in Regex.Matches(text, @"\{(?:StaticResource|ThemeResource) (App\w+|Strings|\w+Converter)\}"))
                Assert(keys.Contains(m.Groups[1].Value), "Missing resource: " + m.Groups[1].Value);
            foreach (Match m in Regex.Matches(text, @"\{Binding (\w+), Source=\{StaticResource Strings\}"))
                Assert(typeof(AppStrings).GetProperty(m.Groups[1].Value) != null, "Missing string binding: " + m.Groups[1].Value);
        }
        // SymbolIcon has no FontSize and never scales its glyph, so a fixed
        // Width or Height clips the icon instead of resizing it.
        foreach (var path in xamls)
            foreach (var icon in XDocument.Load(path).Descendants().Where(e => e.Name.LocalName == "SymbolIcon"))
                Assert(icon.Attribute("Width") == null && icon.Attribute("Height") == null,
                    "SymbolIcon must size to its glyph, not a fixed box: " + path);
        foreach (var language in new[] { "en", "ru" })
        {
            AppStrings.Current.SetLanguage(language);
            foreach (var property in typeof(AppStrings).GetProperties().Where(p => p.PropertyType == typeof(string) && p.Name != "LanguageCode"))
                Assert(!string.IsNullOrEmpty((string)property.GetValue(AppStrings.Current)), "Empty localized property: " + property.Name);
        }
        AppStrings.Current.SetLanguage("en");
        return Task.CompletedTask;
    }
    private static string Parse(string message, int chunk, Action<List<MessageAttachment>, List<string>> inspect = null, bool preferHtml = false)
    {
        string dir = Path.Combine(ApplicationData.Current.TemporaryFolder.Path, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var output = new StringBuilder(); var attachments = new List<MessageAttachment>(); var warnings = new List<string>();
        try
        {
            using (var reader = new MimeStreamReader(dir, s => output.Append(s), warnings.Add, attachments, CancellationToken.None, preferHtml: preferHtml))
            {
                byte[] data = Encoding.Latin1.GetBytes(message);
                for (int i = 0; i < data.Length; i += chunk)
                {
                    byte[] part = data.Skip(i).Take(chunk).ToArray(); reader.Feed(part, part.Length);
                }
                reader.Finish();
            }
            inspect?.Invoke(attachments, warnings);
            return output.ToString();
        }
        finally { Directory.Delete(dir, true); }
    }
    // The normal presenter path returns a StackPanel whose first child is the
    // text block for the first body line.
    private static Windows.UI.Xaml.Controls.TextBlock RenderedText(Windows.UI.Xaml.FrameworkElement root) =>
        (Windows.UI.Xaml.Controls.TextBlock)((Windows.UI.Xaml.Controls.StackPanel)root).Children[0];
    private static string Octets(string text) => Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(text));
    private static string Part(string content, string type = "text/plain; charset=utf-8", string transfer = "8bit") =>
        "Content-Type: " + type + "\r\nContent-Transfer-Encoding: " + transfer + "\r\n\r\n" + content;
    private static string Multi(params string[] parts) => "Content-Type: multipart/alternative; boundary=B\r\n\r\n--B\r\n" + string.Join("\r\n--B\r\n", parts) + "\r\n--B--\r\n";

    // Decodes a presentation stream exactly like the reader page does: fixed
    // slices with a holdback for a record that spans a page boundary.
    private static List<BodyLine> Paged(string stream, int pageSize)
    {
        var decoder = new EmailBodyDecoder();
        var lines = new List<BodyLine>();
        for (int i = 0; i < stream.Length; i += pageSize)
        {
            int take = Math.Min(pageSize, stream.Length - i);
            foreach (var line in decoder.Decode(stream.Substring(i, take), flush: i + take >= stream.Length))
                lines.Add(line);
        }
        return lines;
    }

    private static string Text(List<BodyLine> lines)
    {
        var text = new StringBuilder();
        foreach (var line in lines)
        {
            if (line.IsBlank) continue;
            if (line.Rule) { text.Append("────\n"); continue; }
            foreach (var span in line.Spans) text.Append(span.Text);
            text.Append('\n');
        }
        return text.ToString();
    }

    private static string SpanText(List<BodyLine> lines, int lineIndex, int spanIndex)
    {
        var line = lines[lineIndex];
        Assert(spanIndex < line.Spans.Count, "Missing span " + lineIndex + "/" + spanIndex);
        return line.Spans[spanIndex].Text;
    }

    private static Task MimeCases()
    {
        foreach (int chunk in Chunks)
        {
            Equal("Привет 😀\n", Text(Paged(Parse(Part(Octets("Привет 😀")), chunk), 256)), "UTF8 chunk " + chunk);
            string legacy = Encoding.Latin1.GetString(Encoding.GetEncoding("windows-1251").GetBytes("Привет"));
            Equal("Привет\n", Text(Paged(Parse(Part(legacy, "text/plain; charset=windows-1251"), chunk), 256)), "Legacy charset");
            Equal("Привет\n", Text(Paged(Parse(Part("=D0=9F=D1=80=D0=B8=\r\n=D0=B2=D0=B5=D1=82", transfer: "quoted-printable"), chunk), 256)), "Quoted printable");
            Equal("Привет 😀\n", Text(Paged(Parse(Part(Convert.ToBase64String(Encoding.UTF8.GetBytes("Привет 😀")), transfer: "base64"), chunk), 256)), "Base64");
            string html = Parse(Part("<head>hidden</head><p>A &amp; B</p><!--comment--><script>evil()</script><div>C</div>", "text/html"), chunk);
            Assert(!html.Contains("hidden") && !html.Contains("evil(") && !html.Contains("<!--"), "HTML must not leak markup or scripts");
            Equal("A & B\nC\n", Text(Paged(html, 256)), "HTML conversion");
            Equal("plain\n", Text(Paged(Parse(Multi(Part("plain"), Part("<b>html</b>", "text/html")), chunk), 256)), "Alternative duplication");
            string longLine = new string('x', 8192) + "--B\r\ncontinued";
            string longOutput = Text(Paged(Parse(Multi(Part(longLine)), chunk), 4096));
            Assert(longOutput.Contains(new string('x', 8192) + "--B") && longOutput.Contains("continued"), "Mid-line boundary must not truncate");
            string forwarded = Parse(Part(Part("forwarded"), "message/rfc822"), chunk);
            Assert(forwarded.Contains("forwarded"), "Forwarded body missing");
        }
        var preview = MailMime.Parse(Encoding.UTF8.GetBytes("Subject: =?UTF-8?B?0J/RgNC40LLQtdGC?=\r\nFrom: Person <a@example.com>\r\nDate: Mon, 14 Dec 2026 12:00:00 +0300\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nТекст"));
        Equal("Привет", preview.Subject, "Preview subject"); Equal("Текст", preview.Body, "Preview text");
        Assert(preview.Timestamp != default(DateTime), "Preview date");
        return Task.CompletedTask;
    }
    private static Task AttachmentCases()
    {
        foreach (int chunk in Chunks)
        foreach (string transfer in new[] { "binary", "8bit", "base64", "quoted-printable" })
        foreach (string payload in new[] { "abc", "abc\r\n", "", "a\0b\r\nc" })
        {
            string encoded = transfer == "base64" ? Convert.ToBase64String(Encoding.Latin1.GetBytes(payload)) : transfer == "quoted-printable" ? string.Concat(payload.Select(c => "=" + ((byte)c).ToString("X2"))) : payload;
            string attachment = "Content-Disposition: attachment; filename*=utf-8''%D1%82%D0%B5%D1%81%D1%82.bin\r\n" + Part(encoded, "application/octet-stream", transfer);
            Parse(Multi(Part("body"), attachment).Replace("multipart/alternative", "multipart/mixed"), chunk, (items, warnings) =>
            {
                Equal(1, items.Count, "Attachment count"); Equal("тест.bin", items[0].Name, "Filename");
                Assert(File.ReadAllBytes(items[0].Path).SequenceEqual(Encoding.Latin1.GetBytes(payload)), "Attachment byte mismatch: " + transfer + ", chunk " + chunk);
                Equal((long)payload.Length, items[0].Size, "Attachment size");
            });
        }
        return Task.CompletedTask;
    }
    private static Task AlternativeCases()
    {
        foreach (int chunk in Chunks)
        {
            Assert(Parse(Multi(Part("broken", transfer: "unknown"), Part("readable")), chunk).Contains("readable"), "Unsupported alternative blocked readable text");
            Assert(Parse(Multi(Part(""), Part("<p>fallback</p>", "text/html")), chunk).Contains("fallback"), "Empty alternative blocked readable text");
            Assert(Parse(Multi(Part(" \r\n"), Part("<p>fallback</p>", "text/html")), chunk).Contains("fallback"), "Whitespace alternative blocked readable text");
            Assert(Parse(Multi(Part("!!!", transfer: "base64"), Part("readable")), chunk).Contains("readable"), "Malformed alternative blocked readable text");
            foreach (var message in new[] {
                Multi(Part("plain"), Part("<b>html</b>", "text/html")),
                Multi(Part("<b>html</b>", "text/html"), Part("plain")) })
                Equal("html\n", Text(Paged(Parse(message, chunk, preferHtml: true), 256)), "Reader HTML preference");
            Equal("plain\n", Text(Paged(Parse(Multi(Part("plain"), Part("" , "text/html")), chunk, preferHtml: true), 256)), "Reader plain fallback");
            var imageRecords = Parse(Part("<p>before<img src='cid:logo%40mail' alt='Logo'>after</p>", "text/html"), chunk);
            var imageSpans = Paged(imageRecords, 7).SelectMany(line => line.Spans).Where(span => span.IsImage).ToList();
            Assert(imageSpans.Count == 1 && imageSpans[0].ImageSource == "cid:logo%40mail", "Image source lost across pages");
            // Plain text must win even when the HTML representation comes first.
            Equal("plain\n", Text(Paged(Parse(Multi(Part("<b>html</b>", "text/html"), Part("plain")), chunk), 256)), "HTML-first alternative");
            string htmlOnly = Text(Paged(Parse(Multi(Part("<p>html only</p>", "text/html")), chunk), 256));
            Equal("html only\n", htmlOnly, "Single HTML alternative");
        }
        return Task.CompletedTask;
    }
    private sealed class ProgressLog : IProgress<ReaderProgress>
    {
        internal readonly List<ReaderProgress> Values = new List<ReaderProgress>();
        public void Report(ReaderProgress value) => Values.Add(value);
    }
    private static async Task DocumentCases()
    {
        var progress = new ProgressLog();
        var doc = await MessageDocument.CreateAsync(CancellationToken.None, progress);
        string body = new string('a', MessageDocument.PageChars - 1) + "😀" + new string('b', MessageDocument.PageChars - 2) + "😀" + new string('c', MessageDocument.PageChars);
        byte[] original = Encoding.UTF8.GetBytes("Content-Type: text/plain; charset=utf-8\r\n\r\n" + body);
        for (int i = 0; i < original.Length; i += 8192) await doc.AppendAsync(original.Skip(i).Take(8192).ToArray(), original.Length);
        Assert(progress.Values.Any(p => p.FirstPage.Length > 0), "Progressive preview missing before finish");
        doc.Finish(); Assert(doc.Complete, "Document incomplete");
        var decoder = new EmailBodyDecoder();
        var decoded = new List<BodyLine>();
        for (long page = 0; page < doc.Pages; page++)
            foreach (var line in decoder.Decode(await doc.ReadPageAsync(page), flush: page + 1 >= doc.Pages))
                decoded.Add(line);
        Equal(body, SpanText(decoded), "Exact page reconstruction");
        Assert(File.ReadAllBytes(doc.RawPath).SequenceEqual(original), "Original modified");
        string folder = Path.GetDirectoryName(doc.RawPath); await doc.DeleteAsync();
        Assert(!Directory.Exists(folder), "Reader files leaked"); await doc.DeleteAsync();
    }
    private static async Task CancellationCases()
    {
        using (var token = new CancellationTokenSource())
        {
            var doc = await MessageDocument.CreateAsync(token.Token, null); token.Cancel();
            await Throws<OperationCanceledException>(() => doc.AppendAsync(new byte[] { 1 }, 1));
            await doc.DeleteAsync();
        }
        var stale = await ApplicationData.Current.TemporaryFolder.CreateFolderAsync("reader-stale");
        var opened = await ApplicationData.Current.TemporaryFolder.CreateFolderAsync("opened-recent");
        await MessageDocument.CleanupTemporaryFilesAsync();
        Assert(!Directory.Exists(stale.Path), "Stale reader survived"); Assert(Directory.Exists(opened.Path), "Recent exported attachment removed");
    }
    private static void Reply(string value) => StreamSocket.Replies.Enqueue(Encoding.Latin1.GetBytes(value));
    private static string Open(int count = 1) => "* OK ready\r\nA1 OK login\r\n* " + count + " EXISTS\r\n* OK [UIDVALIDITY 7]\r\nA2 OK examined\r\n";
    private static string Fetch(string body, int uid = 9, int size = -1, int origin = 0) => "* 1 FETCH (UID " + uid + " FLAGS () RFC822.SIZE " + (size < 0 ? body.Length : size) + " BODY[]<" + origin + "> {" + body.Length + "}\r\n" + body + ")\r\n";
    private static async Task ImapPreview()
    {
        string body = Part("preview"); Reply(Open(20) + "* SEARCH 1 2 4 9\r\nA3 OK search\r\n" + Fetch(body) + "A4 OK fetch\r\n");
        using (var imap = new GmailImap())
        {
            var emails = await imap.FetchAsync(Account, "INBOX", 2, "social");
            Equal(1, emails.Length, "Preview count"); Equal("INBOX:7:9", emails[0].Id, "Stable ID"); Equal("preview", emails[0].Body, "Preview body");
        }
        string sent = StreamSocket.Connections.Last().Written;
        Assert(sent.Contains("UID FETCH 4,9 ") && sent.Contains("category:social"), "Category limit or query incorrect");
        Reply(Open(0)); using (var imap = new GmailImap()) Equal(0, (await imap.FetchAsync(Account, "INBOX", 25)).Length, "Empty mailbox");
    }
    private static async Task ImapMutations()
    {
        string body = Part("message"); Reply(Open() + Fetch(body) + "A3 OK fetched\r\n");
        var bytes = new List<byte>();
        using (var imap = new GmailImap()) await imap.DownloadAsync(Account, "INBOX:7:9", CancellationToken.None, (b, total) => { bytes.AddRange(b); return Task.CompletedTask; });
        Equal(body, Encoding.Latin1.GetString(bytes.ToArray()), "Download differs");
        Reply(Open() + "* 1 FETCH (UID 9)\r\nA3 OK fetch\r\nA4 OK stored\r\n");
        using (var imap = new GmailImap()) await imap.MarkReadAsync(Account, "INBOX:7:9");
        Assert(StreamSocket.Connections.Last().Written.Contains(@"+FLAGS.SILENT (\Seen)"), "Read flag absent");
        Reply(Open()); using (var imap = new GmailImap()) await Throws<IOException>(() => imap.MarkReadAsync(Account, "INBOX:8:9"));
        Reply(Open() + "A3 OK fetched\r\n"); using (var imap = new GmailImap()) await Throws<IOException>(() => imap.MarkReadAsync(Account, "INBOX:7:9"));
        Reply("* OK ready\r\nA1 OK login\r\n* CAPABILITY IMAP4rev1 MOVE\r\nA2 OK capabilities\r\n* LIST (\\Trash) \"/\" \"[Gmail]/Trash\"\r\nA3 OK list\r\n* OK [UIDVALIDITY 7]\r\nA4 OK selected\r\nA5 OK moved\r\n");
        using (var imap = new GmailImap()) await imap.TrashAsync(Account, "INBOX:7:9");
        Assert(StreamSocket.Connections.Last().Written.Contains("UID MOVE 9 \"[Gmail]/Trash\""), "Move command absent");
    }
    private static async Task ImapLiteralFolders()
    {
        Reply("* OK ready\r\nA1 OK login\r\n* LIST (\\Sent) \"/\" {12}\r\n[Gmail]/Sent\r\nA2 OK list\r\n* 0 EXISTS\r\n* OK [UIDVALIDITY 7]\r\nA3 OK examined\r\n");
        using (var imap = new GmailImap()) Equal(0, (await imap.FetchAsync(Account, "SENT", 25)).Length, "Literal-name sent folder");
    }
    private static async Task SmtpCases()
    {
        Reply("220 ready\r\n250-server\r\n250 AUTH PLAIN\r\n235 accepted\r\n250 sender\r\n250 recipient\r\n354 send data\r\n250 queued\r\n");
        string subject = new string('Я', 30) + "😀", body = "Привет\n.line\r\n" + new string('x', 200);
        await GmailSmtp.SendAsync(Account, "a@example.com; a@example.com", subject, body);
        string sent = StreamSocket.Connections.Last().Written;
        Equal(1, Regex.Matches(sent, "RCPT TO:").Count, "Duplicate recipient");
        int dataStart = sent.IndexOf("Content-Transfer-Encoding: base64\r\n\r\n", StringComparison.Ordinal) + "Content-Transfer-Encoding: base64\r\n\r\n".Length;
        string encoded = sent.Substring(dataStart, sent.Length - dataStart - 5);
        Assert(encoded.Split(new[] { "\r\n" }, StringSplitOptions.None).All(line => line.Length <= 76), "Body line too long");
        Equal(body.Replace("\r\n", "\n").Replace("\n", "\r\n"), Encoding.UTF8.GetString(Convert.FromBase64String(encoded)), "Body encoding");
        string header = sent.Substring(sent.IndexOf("Subject: ", StringComparison.Ordinal) + 9).Split(new[] { "\r\nMIME-Version" }, StringSplitOptions.None)[0];
        string decoded = string.Concat(Regex.Matches(header, @"=\?UTF-8\?B\?([^?]*)\?=").Cast<Match>().Select(m => Encoding.UTF8.GetString(Convert.FromBase64String(m.Groups[1].Value))));
        Equal(subject, decoded, "Subject encoding");
        await Throws<ArgumentException>(() => GmailSmtp.SendAsync(Account, "bad\r\nRCPT TO:<x@example.com>", "subject", "body"));
    }
    private static async Task AuthCases()
    {
        PasswordVault.Entries.Clear(); await AuthService.SignOutAsync(); await AuthService.InitializeAsync(); Assert(!AuthService.IsAuthenticated, "Empty-vault initialization");
        PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", Account.Address, Account.Password));
        await AuthService.InitializeAsync(); Assert(AuthService.IsAuthenticated, "Saved account not restored");
        AuthService.Reject(new MailAccount("another@example.com", Account.Password)); Assert(AuthService.IsAuthenticated, "Stale account rejection signed out current user");
        AuthService.Reject(AuthService.Current); Assert(!AuthService.IsAuthenticated, "Rejected account retained");
        await AuthService.InitializeAsync(); Assert(!AuthService.IsAuthenticated, "Rejected credential restored");
        await AuthService.SignOutAsync();
    }
    private static async Task SignIn()
    {
        await AuthService.SignOutAsync(); Reply(Open()); Assert(await AuthService.SignInAsync(), "Sign-in failed");
    }
    private static async Task ComposeCases()
    {
        await SignIn();
        int executions = 0;
        new GmailMobile.Helpers.RelayCommand(() => executions++, () => false).Execute(null);
        Equal(0, executions, "Disabled command executed");
        var vm = new ComposeEmailViewModel { To = "a@example.com", Subject = "subject", Body = "body" };
        Assert(!vm.SendCommand.CanExecute(null), "Send enabled before draft restoration");
        Assert(!await vm.SendAsync(), "Send ran before draft restoration");
        vm.IsReady = true; Assert(vm.SendCommand.CanExecute(null), "Send not enabled");
        Reply("220 ready\r\n250 hello\r\n235 accepted\r\n250 from\r\n550 rejected\r\n");
        Assert(!await vm.SendAsync() && !vm.IsSending && !string.IsNullOrEmpty(vm.LastError), "Send failure lost error or stayed busy");
        bool success = false; vm.SendSucceeded += () => success = true;
        Reply("220 ready\r\n250 hello\r\n235 accepted\r\n250 from\r\n250 to\r\n354 data\r\n250 queued\r\n");
        Assert(await vm.SendAsync() && success && !vm.IsSending, "Send retry failed");
    }
    private static async Task MailboxCases()
    {
        await SignIn();
        Reply(Open(0)); var vm = new MainPageViewModel(); vm.Activate();
        await WaitForIdle(vm); Equal(0, vm.Emails.Count, "Empty inbox");
        Assert(!vm.IsLoading && vm.ShowEmptyState, "Mailbox stayed busy");
        var row = new Email(); vm.Emails.Add(row);
        var changes = new List<string>(); row.PropertyChanged += (sender, args) => changes.Add(args.PropertyName);
        int connections = StreamSocket.Connections.Count;
        AppStrings.Current.SetLanguage("ru");
        Equal(AppStrings.Current.NoSubject, row.DisplaySubject, "Cached subject not localized");
        Assert(changes.Contains(nameof(Email.DisplaySubject)) && changes.Contains(nameof(Email.DisplayDate)), "Cached row bindings not notified");
        Assert(!vm.IsLoading && StreamSocket.Connections.Count == connections, "Language switch requested network data");
        AppStrings.Current.SetLanguage("en");
        StreamSocket.DelayMilliseconds = 50; Reply(Open(0));
        Task load = vm.LoadEmailsAsync(); vm.Deactivate(); await load;
        Assert(!vm.IsLoading && vm.LastError == null, "Cancelled navigation surfaced error");
        StreamSocket.Replies.Clear(); StreamSocket.DelayMilliseconds = 0;
        AuthService.Reject(AuthService.Current); vm.Activate(); await WaitForIdle(vm);
        Assert(!vm.CanCompose && vm.Emails.Count == 0, "Rejected account retained mailbox"); vm.Deactivate();
    }
    private static async Task AccountHeaderCases()
    {
        await SignIn();
        Reply(Open(0));
        var vm = new MainPageViewModel(); vm.Activate();
        await WaitForIdle(vm);
        Equal(Account.Address, vm.AccountSubtitle, "Header must show signed-in address");
        var row = new Email { Id = "INBOX:7:9" }; vm.Emails.Add(row);
        int connections = StreamSocket.Connections.Count;
        Windows.UI.Xaml.Controls.ContentDialog.NextResult = Windows.UI.Xaml.Controls.ContentDialogResult.None;
        vm.SignInOutCommand.Execute(null); await WaitForIdle(vm);
        Assert(AuthService.IsAuthenticated && vm.Emails.Contains(row), "Cancelled sign-out changed account or mailbox");
        Assert(PasswordVault.Entries.Any(entry => entry.UserName == Account.Address), "Cancelled sign-out deleted credentials");
        var dialog = Windows.UI.Xaml.Controls.ContentDialog.LastShown;
        Assert(dialog.Content.ToString().Contains(Account.Address) &&
            dialog.DefaultButton == Windows.UI.Xaml.Controls.ContentDialogButton.Close, "Confirmation must identify account and default to cancel");
        Equal(connections, StreamSocket.Connections.Count, "Cancelled sign-out requested network data");
        Windows.UI.Xaml.Controls.ContentDialog.NextResult = Windows.UI.Xaml.Controls.ContentDialogResult.Primary;
        vm.SignInOutCommand.Execute(null); await WaitForIdle(vm);
        Assert(!AuthService.IsAuthenticated && vm.Emails.Count == 0, "Confirmed sign-out did not clear account and mailbox");
        Equal(AppStrings.Current.SignInToGmail, vm.AccountSubtitle, "Signed-out subtitle retained account address");
        vm.Deactivate();
        Windows.UI.Xaml.Controls.ContentDialog.NextResult = Windows.UI.Xaml.Controls.ContentDialogResult.None;
    }

    private static async Task MailboxPagingCases()
    {
        string body = Part(new string('p', 1000));
        Reply(Open(100) + "* SEARCH 30 50 10 40\r\nA3 OK search\r\n" +
            Fetch(body, 50) + "A4 OK fetched\r\n");
        using (var imap = new GmailImap())
        {
            var result = await imap.FetchPageAsync(Account, "INBOX", "social", null, 2);
            Assert(result.HasMore && result.NextCursor == "INBOX:7:40", "Cursor must include concurrently deleted requested UID");
            Assert(result.Emails.Length == 1 && result.Emails[0].Body.Length <= 200, "Mailbox retained full preview bodies");
        }
        Assert(StreamSocket.Connections.Last().Written.Contains("UID FETCH 40,50 "), "Page did not fetch newest bounded UIDs");
        Reply(Open(100) + "* SEARCH 5 30 20 10 99\r\nA3 OK search\r\n" +
            Fetch(body, 30) + Fetch(body, 20) + "A4 OK fetched\r\n");
        using (var imap = new GmailImap())
        {
            var result = await imap.FetchPageAsync(Account, "INBOX", "social", "INBOX:7:40", 2);
            Equal("INBOX:7:20", result.NextCursor, "Older cursor");
            Assert(result.HasMore && result.Emails.Select(row => row.Id).SequenceEqual(new[] { "INBOX:7:30", "INBOX:7:20" }), "Older page order");
        }
        Assert(StreamSocket.Connections.Last().Written.Contains("UID SEARCH UID 1:39 X-GM-RAW"), "Pagination did not constrain UID search");
        Reply(Open(100));
        using (var imap = new GmailImap())
            await Throws<IOException>(() => imap.FetchPageAsync(Account, "INBOX", null, "INBOX:8:40"));

        await SignIn();
        Reply(Open(26) + "* SEARCH " + string.Join(" ", Enumerable.Range(1, 26)) + "\r\nA3 OK search\r\n" +
            string.Concat(Enumerable.Range(2, 25).Select(uid => Fetch(body, uid))) + "A4 OK fetched\r\n");
        var vm = new MainPageViewModel(); vm.Activate();
        await WaitForIdle(vm);
        Assert(vm.LastError == null && vm.Emails.Count == 25 && vm.HasMore, "Initial paged mailbox");
        Reply(Open(1) + "* SEARCH 80\r\nA3 OK search\r\n" + Fetch(body, 80) + "A4 OK fetched\r\n");
        vm.SwitchCategory(1); await WaitForIdle(vm);
        Equal("social", vm.SelectedCategory.Id, "Swipe forward");
        Equal(1, vm.Emails.Count, "Category result");
        Assert(vm.Categories[0].Emails.Count == 25 && vm.Categories[1].Emails.Count == 1 &&
            !ReferenceEquals(vm.Categories[0].Emails, vm.Categories[1].Emails), "Pivot category lists show the same active collection");
        int connections = StreamSocket.Connections.Count;
        vm.SwitchCategory(-1); await WaitForIdle(vm);
        Assert(vm.Emails.Count == 25 && vm.HasMore && connections == StreamSocket.Connections.Count, "Cached category used network or lost cursor");
        Reply(Open(26) + "A3 NO retry\r\n");
        await vm.LoadMoreAsync();
        Assert(vm.Emails.Count == 25 && vm.HasMore && vm.LastError != null, "Failed page lost rows or retry cursor");
        Reply(Open(26) + "* SEARCH 1\r\nA3 OK search\r\n" + Fetch(body, 1) + "A4 OK fetched\r\n");
        await vm.LoadMoreAsync();
        Assert(vm.Emails.Count == 26 && !vm.HasMore && vm.LastError == null, "Load-more retry did not append beyond 25");
        Equal(26, vm.Emails.Select(row => row.Id).Distinct().Count(), "Duplicate messages across pages");
        Reply(Open(0)); vm.SwitchCategory(-1); await WaitForIdle(vm);
        Equal("forums", vm.SelectedCategory.Id, "Backward wraparound");
        connections = StreamSocket.Connections.Count;
        vm.SwitchCategory(1); await WaitForIdle(vm);
        Assert(vm.SelectedCategory.Id == "primary" && vm.Emails.Count == 26 && StreamSocket.Connections.Count == connections, "Forward wraparound or cached rows");

        // Keep the active list expandable while bounding inactive cache entries.
        for (int uid = 0; uid < 150; uid++) vm.Emails.Add(new Email { Id = "INBOX:7:" + (1000 + uid) });
        vm.SwitchCategory(1); vm.SwitchCategory(-1);
        Equal(100, vm.Emails.Count, "Inactive mailbox cache was not bounded");
        Assert(vm.HasMore, "Trimmed cache cannot reload older rows");
        StreamSocket.DelayMilliseconds = 40;
        Reply(Open(0));
        vm.SelectedCategory = vm.Categories[3];
        vm.SelectedCategory = vm.Categories[2];
        await WaitForIdle(vm);
        Assert(vm.SelectedCategory.Id == "promotions" && vm.Emails.Count == 0 && vm.LastError == null,
            "Rapid category changes applied an obsolete request or exposed cancellation");
        Equal(0, StreamSocket.Replies.Count, "Latest category was not loaded after cancellation");
        StreamSocket.DelayMilliseconds = 0;
        vm.Deactivate();
        StreamSocket.Replies.Clear();
    }

    private static async Task ReaderCases()
    {
        await SignIn();
        string body = Part(new string('x', MessageDocument.PageChars + 100));
        var email = new Email { Id = "INBOX:7:9", Body = "preview", IsRead = true };
        var vm = new EmailDetailViewModel();
        Reply(Open() + "A3 OK missing\r\n");
        await vm.OpenAsync(email);
        Assert(vm.CanRetry && !vm.IsLoading && !string.IsNullOrEmpty(vm.LastError), "Failed reader has no retry");
        Reply(Open() + Fetch(body) + "A3 OK fetched\r\n");
        vm.RetryCommand.Execute(null);
        await Until(() => !vm.IsLoading);
        Assert(!vm.CanRetry && vm.SaveOriginalCommand.CanExecute(null), "Successful retry did not enable files");
        Assert(vm.NextPageCommand.CanExecute(null), "Next page not enabled");
        int changes = 0;
        vm.PageChanged += () => changes++;
        vm.NextPageCommand.Execute(null);
        await Until(() => changes == 1);
        // The second page carries the remainder of the single long line.
        string second = SpanText(vm.BodyLines);
        Assert(second == new string('x', MessageDocument.PageChars + 100 - 8192),
            "Reader second page (" + second.Length + " chars)");
        vm.PreviousPageCommand.Execute(null);
        await Until(() => changes == 2);
        Equal(MessageDocument.PageChars, vm.PageBody.Length, "Reader first page");
        // Revisiting re-primes the holdback from the previous page, so the
        // record that started before the boundary is not truncated.
        vm.NextPageCommand.Execute(null);
        await Until(() => changes == 3);
        Assert(SpanText(vm.BodyLines) == new string('x', MessageDocument.PageChars + 100 - 8192), "Reader revisit second page");
        await vm.CloseAsync();
        Assert(!vm.SaveOriginalCommand.CanExecute(null) && !vm.RetryCommand.CanExecute(null), "Closed reader commands enabled");

        vm = new EmailDetailViewModel();
        StreamSocket.DelayMilliseconds = 100; Reply(Open() + Fetch(body) + "A3 OK fetched\r\n");
        Task loading = vm.OpenAsync(email); vm.CancelLoadCommand.Execute(null); await loading;
        Assert(vm.CanRetry && !vm.IsLoading, "Reader cancellation not retryable");
        await vm.CloseAsync();
        await Task.Delay(120); StreamSocket.DelayMilliseconds = 0; StreamSocket.Replies.Clear();
        Assert(!Directory.GetDirectories(ApplicationData.Current.TemporaryFolder.Path, "reader-*").Any(), "Reader close leaked files");
    }
    private static string Joined(IEnumerable<BodyLine> lines) =>
        string.Concat(lines.SelectMany(l => l.Spans).Select(s => s.Text));

    private static string Escape(string text)
    {
        var result = new StringBuilder();
        foreach (char c in text)
        {
            if (c >= '\uE000' && c <= '\uE006') result.Append("<").Append((char)('0' + (c - '\uE000'))).Append(">");
            else if (c == '\r') result.Append("\\r");
            else if (c == '\n') result.Append("\\n");
            else result.Append(c);
        }
        return result.ToString();
    }

    // Lines may break at page boundaries; the characters themselves must
    // always reassemble in order.
    private static string SpanText(IEnumerable<BodyLine> lines) => Joined(lines);

    private static async Task BodyCases()
    {
        string html = Part("<p>Hello <b>bold</b> &amp; <i>italic</i></p>" +
            "<p>Visit <a href=\"https://example.com/x?a=1&amp;b=2\">our site</a>," +
            " mail <a href=\"mailto:a@example.com\">a@example.com</a>," +
            " or <a href=\"javascript:alert(1)\">click</a>.</p>" +
            "<script>alert(1)</script><img src=\"http://evil.example/x.png\" alt=\"logo\" onerror=\"evil()\">" +
            "<ul><li>one</li><li>two</li></ul><ol><li>first</li></ol>" +
            "<blockquote><p>quoted text</p></blockquote><hr><pre>x  y</pre>", "text/html");
        string expected = null;
        foreach (int chunk in Chunks)
        {
            string text = Text(Paged(Parse(html, chunk), 128));
            if (expected == null) expected = text;
            Equal(expected, text, "HTML chunk invariance " + chunk);
        }
        Assert(expected.Contains("Hello bold & italic"), "HTML text lost");
        Assert(!expected.Contains("alert") && !expected.Contains("evil"), "HTML scripts or handlers leaked");
        Assert(!expected.Contains("<"), "HTML markup leaked");
        Assert(expected.Contains("[image: logo]"), "Image placeholder missing");
        Assert(expected.Contains("x  y"), "Preformatted spacing lost");
        var lines = Paged(Parse(html, 64), 200);
        var all = lines.SelectMany(l => l.Spans).ToList();
        Assert(all.Any(s => s.Link == "https://example.com/x?a=1&b=2" && s.Text == "our site"), "Anchor link missing");
        Assert(all.Any(s => s.Link == "mailto:a@example.com" && s.Text == "a@example.com"), "Mailto anchor missing");
        Assert(all.Any(s => s.IsImage && s.ImageAlt == "logo"), "Image alt text not recorded");
        Assert(!all.Any(s => s.Link != null && s.Link.IndexOf("javascript", StringComparison.OrdinalIgnoreCase) >= 0), "Script link survived");
        Assert(!all.Any(s => s.Link != null && s.Link.Contains("evil.example")), "Remote image link survived");
        // A page boundary may separate a marker from its item text, so check
        // the marker span itself rather than its physical line.
        Assert(all.Any(s => s.Text == "\u2022" && s.MarkerLevel == 0), "List bullet missing");
        Assert(all.Any(s => s.Text == "1." && s.MarkerLevel == 0), "Ordered list numbering missing");
        Assert(lines.Any(l => l.QuoteDepth > 0 && l.Spans.Any(s => s.Text.Contains("quoted"))), "Quote depth missing");
        Assert(lines.Any(l => l.Rule), "Rule missing");

        // Plain-text linkification: bracketed URLs, addresses and legitimate text.
        var mixed = TextLinkifier.Build("See <https://example.com/a>. Mail Bob <bob@example.com> or https://x.io/p1, done.");
        Assert(mixed.Any(s => s.Link == "https://example.com/a" && s.Text == "https://example.com/a"), "Bracketed URL missing");
        Assert(mixed.Any(s => s.Link == "mailto:bob@example.com" && s.Text == "bob@example.com"), "Bracketed address missing");
        Assert(mixed.Any(s => s.Link == "https://x.io/p1" && s.Text == "https://x.io/p1"), "Bare URL missing");
        var preserved = TextLinkifier.Build("1 < 2 and 3 > 2 <unknown> <a b>");
        Assert(preserved.All(s => s.Link == null) && JoinedToText(preserved) == "1 < 2 and 3 > 2 <unknown> <a b>", "Brackets not preserved");
        var punctuation = TextLinkifier.Build("Visit https://x.io/p1.");
        Assert(punctuation.Any(s => s.Link == "https://x.io/p1") && JoinedToText(punctuation) == "Visit https://x.io/p1.", "Trailing punctuation mis-split");
        var wrapped = TextLinkifier.Build("Mail a@example.com directly");
        Assert(wrapped.Any(s => s.Link == "mailto:a@example.com" && s.Text == "a@example.com"), "Bare address missing");

        // Records reassemble exactly when a page boundary cuts them anywhere.
        string stream = Parse(Part("<p>" + new string('w', 5000) + "&amp; tail</p>", "text/html"), 65536);
        string reference = Text(Paged(stream, 100000));
        Assert(reference.Contains("w& tail"), "Long HTML record lost");
        foreach (int size in new[] { 1, 7, 64, 1000, 4096, 9000, 16000 })
            Equal(reference, Text(Paged(stream, size)), "Page split at " + size);

        // Email content containing framing characters cannot forge records.
        string framing = Parse(Part(Octets("\uE001fake record\uE003 tail")), 64);
        string framed = Joined(Paged(framing, 97));
        Assert(framed.Contains("\uE001fake record\uE003 tail"), "Framing characters not preserved: " + Escape(framed));

        // A literal '<' that does not begin a tag is text, not markup.
        foreach (string chunked in new[] { "1 < 2 and 3 > 2", "I <3 you", "a < b > c" })
            Equal(chunked + "\n", Text(Paged(Parse(Part("<p>" + chunked + "</p>", "text/html"), 1), 128)),
                "Literal less-than lost: " + chunked);

        // Script/style skipping cannot be bypassed with a slash.
        string skipped = Text(Paged(Parse(Part(
            "<script/>evil()</script><script/src=x>bad()</script><style/>css{}</style><p>ok</p>", "text/html"), 1), 128));
        Assert(!skipped.Contains("evil") && !skipped.Contains("bad") && !skipped.Contains("css{"),
            "Script or style content leaked: " + Escape(skipped));
        Assert(skipped.Contains("ok"), "Text after skipped elements lost");

        // "--!>" is a valid comment terminator; it must not hide the message.
        string afterComment = Text(Paged(Parse(Part("<!-- hidden --!><p>visible</p>", "text/html"), 1), 128));
        Assert(!afterComment.Contains("hidden") && afterComment.Contains("visible"), "Comment terminator mishandled");

        // A surrogate pair at the 8192-code-unit record boundary must survive.
        string emojiLine = new string('a', BodyStream.MaxRecordChars - 1) + "😀" + "b";
        Equal(emojiLine + "\n", Text(Paged(Parse(Part(Octets(emojiLine)), 7), 1000)), "Plain emoji at record boundary");
        Equal(emojiLine + "\n", Text(Paged(Parse(Part(Octets("<p>" + emojiLine + "</p>"), "text/html"), 7), 1000)),
            "HTML emoji at record boundary");

        // Over-long URLs stay plain instead of becoming a truncated link.
        string longUrl = "https://" + new string('a', 3000);
        Assert(TextLinkifier.Build(longUrl).All(s => s.Link == null), "Over-long URL was linked to a prefix");
        string normalUrl = "https://example.com/" + new string('b', 1000);
        Assert(TextLinkifier.Build(normalUrl).Any(s => s.Link == normalUrl), "Long but valid URL was not linked");
        Assert(Paged(Parse(Part(longUrl), 64), 4096).SelectMany(l => l.Spans).All(s => s.Link == null),
            "Over-long URL survived the converter as a link");
        string enormousUrl = "https://" + new string('d', 9000);
        var enormousLines = Paged(Parse(Part(enormousUrl), 7), 999);
        Assert(enormousLines.SelectMany(l => l.Spans).All(s => s.Link == null),
            "URL longer than a record was linked to a truncated prefix");
        Equal(enormousUrl, Joined(enormousLines), "Enormous URL text lost");

        // A URL that crosses the forced record boundary is kept whole.
        string crossing = new string('x', BodyStream.MaxRecordChars - 12) + " " + normalUrl;
        var crossingLines = Paged(Parse(Part(crossing), 1), 777);
        Assert(crossingLines.SelectMany(l => l.Spans).Any(s => s.Link == normalUrl && s.Text == normalUrl),
            "URL crossing a forced boundary was split");
        Equal(crossing, Joined(crossingLines), "Forced boundary lost text");

        // Consecutive <br> elements must leave a blank line.
        var brLines = Paged(Parse(Part("<p>a<br><br>b</p>", "text/html"), 64), 128);
        int first = brLines.FindIndex(l => l.Spans.Any(s => s.Text == "a"));
        Assert(first >= 0 && first + 2 < brLines.Count && brLines[first + 1].IsBlank &&
            brLines[first + 2].Spans.Any(s => s.Text == "b"), "Consecutive <br> lost the blank line");

        // Nested identical tags keep the outer style after the inner closes.
        var nested = Paged(Parse(Part("<p><b><b>x</b>y</b></p>", "text/html"), 7), 256);
        Assert(nested.SelectMany(l => l.Spans).Any(s => s.Text == "x" && s.Bold), "Nested bold inner text");
        Assert(nested.SelectMany(l => l.Spans).Any(s => s.Text == "y" && s.Bold), "Nested bold outer text lost");

        // Flags are parsed in order: list markers and image payloads must not
        // be confused with letters inside a link target or base64 alt text.
        var markerLink = Paged(Parse(Part("<ul><li><a href=\"https://example.com/l\">item</a></li></ul>",
            "text/html"), 7), 512).SelectMany(l => l.Spans).ToList();
        Assert(markerLink.Any(s => s.Text == "item" && s.Link == "https://example.com/l"), "Marker plus link lost the link");
        Assert(markerLink.Any(s => s.Text == "\u2022" && s.MarkerLevel == 0), "Marker plus link lost the marker");
        var linkedImage = Paged(Parse(Part("<a href=\"https://example.com/i\"><img alt=\"pic\"></a>",
            "text/html"), 7), 512).SelectMany(l => l.Spans).ToList();
        Assert(linkedImage.Any(s => s.IsImage && s.ImageAlt == "pic" && s.Link == "https://example.com/i"),
            "Image inside a link lost its alt text or target");

        // The presenter localizes image placeholders when it renders, so a
        // language switch never needs to re-parse or rewrite the message.
        AppStrings.Current.SetLanguage("ru");
        var imageLine = new BodyLine();
        imageLine.Spans.Add(new BodySpan { Text = "stale label", IsImage = true, ImageAlt = "pic" });
        var imageBlock = RenderedText(EmailBodyPresenter.Build(new[] { imageLine }));
        string expectedImage = string.Format(AppStrings.Current.Culture, AppStrings.Current.ReaderInlineImage, "pic");
        Assert(imageBlock.Inlines.Count == 1 && imageBlock.Inlines[0] is Windows.UI.Xaml.Documents.Run imageRun &&
            imageRun.Text == expectedImage, "Image placeholder was not localized at render time");
        AppStrings.Current.SetLanguage("en");
        var imageOnlyLine = new BodyLine();
        imageOnlyLine.Spans.Add(new BodySpan { Text = "", IsImage = true, ImageAlt = "" });
        var imageOnlyBlock = RenderedText(EmailBodyPresenter.Build(new[] { imageOnlyLine }));
        Assert(((Windows.UI.Xaml.Documents.Run)imageOnlyBlock.Inlines[0]).Text == AppStrings.Current.ReaderInlineImageOnly,
            "Image without alt text lost its localized fallback");

        // Adjacent same-format fragments become one Run, and link fragments
        // share one Hyperlink without losing their individual styles.
        var plainLine = new BodyLine();
        plainLine.Spans.Add(new BodySpan { Text = "one" });
        plainLine.Spans.Add(new BodySpan { Text = "two" });
        var plainBlock = RenderedText(EmailBodyPresenter.Build(new[] { plainLine }));
        Assert(plainBlock.Inlines.Count == 1 && ((Windows.UI.Xaml.Documents.Run)plainBlock.Inlines[0]).Text == "onetwo",
            "Identical fragments were not coalesced");
        var styledLine = new BodyLine();
        styledLine.Spans.Add(new BodySpan { Text = "bo", Bold = true, Link = "https://example.com/s" });
        styledLine.Spans.Add(new BodySpan { Text = "ld", Italic = true, Link = "https://example.com/s" });
        var styledBlock = RenderedText(EmailBodyPresenter.Build(new[] { styledLine }));
        var hyperlink = styledBlock.Inlines.Count == 1 ? styledBlock.Inlines[0] as Windows.UI.Xaml.Documents.Hyperlink : null;
        Assert(hyperlink != null && hyperlink.Inlines.Count == 2, "Link fragments were not grouped into one Hyperlink");
        Assert(((Windows.UI.Xaml.Documents.Run)hyperlink.Inlines[1]).FontStyle == Windows.UI.Text.FontStyle.Italic,
            "Link fragment style was lost");

        // A pathological page falls back to one selectable text block instead
        // of allocating thousands of XAML elements on a 1 GB phone.
        var huge = new List<BodyLine>();
        for (int i = 0; i < 4000; i++)
        {
            var item = new BodyLine();
            item.Spans.Add(new BodySpan { Text = "x" });
            huge.Add(item);
        }
        Assert(EmailBodyPresenter.Build(huge) is Windows.UI.Xaml.Controls.TextBlock, "Pathological page did not fall back to plain text");

        // End-to-end: an HTML message renders styled lines in the reader.
        await SignIn();
        string htmlBody = Part("<html><body><p>Rendered <b>bold</b> body</p>" +
            "<a href=\"https://example.com/link\">link</a></body></html>", "text/html");
        Reply(Open() + Fetch(htmlBody) + "A3 OK fetched\r\n");
        var email = new Email { Id = "INBOX:7:9", Body = "preview", IsRead = true };
        var vm = new EmailDetailViewModel();
        await vm.OpenAsync(email);
        await Until(() => !vm.IsLoading);
        Assert(vm.BodyLines.SelectMany(l => l.Spans).Any(s => s.Text == "bold" && s.Bold), "Reader HTML bold missing");
        Assert(vm.BodyLines.SelectMany(l => l.Spans).Any(s => s.Link == "https://example.com/link"), "Reader HTML link missing");
        Assert(vm.BodyLines.SelectMany(l => l.Spans).All(s => !s.Text.Contains("<html")), "Reader HTML markup leaked");
        Assert(vm.HasHtmlSource && !vm.UseHtml && vm.ShowTextPager, "Native body must remain visible until HTML DOM is ready");
        vm.MarkHtmlReady();
        Assert(vm.UseHtml && !vm.ShowTextPager, "Reader did not select full HTML layout");
        vm.UseTextFallback();
        Assert(!vm.UseHtml && vm.ShowTextPager && vm.BodyLines.Count > 0, "Failed WebView lost readable fallback");
        await vm.CloseAsync();
        StreamSocket.Replies.Clear();
    }

    private static async Task HtmlLayoutCases()
    {
        string authored = "<html><head><style>@media(max-width:400px){.column{width:100%}} .logo{float:right}</style></head>" +
            "<body bgcolor='#ffffff'><table width='600' cellpadding='0'><tr><td style='padding:4px'>" +
            "<a href='https://example.com/open'><img class='logo' src='cid:logo%40mail' width='32' height='16' style='display:inline-block' alt='Logo'></a>" +
            "<img src='https://example.com/banner.png' width='280' height='70'></td></tr></table></body></html>";
        string safe = HtmlEmailDocument.Build(authored);
        Equal(1, Regex.Matches(safe, "<html(?:>| )").Count, "Nested HTML documents");
        Equal(1, Regex.Matches(safe, "<head>").Count, "Nested heads");
        Equal(1, Regex.Matches(safe, "<body(?:>| )").Count, "Nested bodies");
        Assert(safe.IndexOf("@media", StringComparison.Ordinal) < safe.IndexOf("</head>", StringComparison.Ordinal), "Sender CSS escaped head");
        Assert(safe.Contains("<table width=\"600\" cellpadding=\"0\">") && safe.Contains("width=\"32\" height=\"16\"") &&
            safe.Contains("display:inline-block") && safe.Contains("@media(max-width:400px)") && safe.Contains("float:right"), "Sender layout or image dimensions lost");
        Assert(safe.Contains("/cid/logo%40mail") && safe.Contains("https://example.com/banner.png"), "Image sources changed");
        Assert(!safe.Contains("max-width:100%") && !safe.Contains("display:block") && !safe.Contains("width:720"), "Reader forced all images to one size or position");
        var fallbackLines = Paged(Parse(Part("<img src='https://example.com/logo.png' width='32' height='16'>", "text/html"), 7), 7);
        var imageSpan = fallbackLines.SelectMany(line => line.Spans).Single(span => span.IsImage);
        Assert(imageSpan.ImageWidth == 32 && imageSpan.ImageHeight == 16, "Fallback image dimensions lost");
        var fallbackRoot = (Windows.UI.Xaml.Controls.StackPanel)EmailBodyPresenter.Build(fallbackLines,
            (source, token) => Task.FromResult(new Uri(source)));
        var imageHost = (Windows.UI.Xaml.Controls.StackPanel)fallbackRoot.Children[0];
        var picture = (Windows.UI.Xaml.Controls.Image)imageHost.Children[1];
        Assert(picture.Source != null && picture.Width == 32 && picture.Height == 16, "Readable fallback only displayed an image label or enlarged its logo");
        string hostile = HtmlEmailDocument.Build("<base href='https://attacker.test/'><meta http-equiv=refresh content='0;url=https://attacker.test'>" +
            "<script>alert(1)</script><iframe src='https://attacker.test'></iframe><object data='https://attacker.test'></object>" +
            "<a href='jav&#x61;script:alert(1)' onclick='alert(2)'>safe</a><img src='file:///secret' onerror='alert(3)'>" +
            "<form action='https://attacker.test'><input name='password'><b>text</b></form>");
        Assert(!hostile.Contains("attacker.test") && !hostile.Contains("alert(") && !hostile.Contains("<form") &&
            !hostile.Contains("<iframe") && !hostile.Contains("file:///"), "Active email markup escaped the filter");
        Assert(hostile.Contains("script-src 'none'") && hostile.Contains("object-src 'none'"), "Missing content policy");
        string print = HtmlEmailDocument.Build("<link rel='stylesheet' href='https://example.com/print.css' media='print'><template><style>body{display:none}</style></template><noscript><img src='https://example.com/photo.png'></noscript>");
        Assert(print.Contains("media=\"print\"") && !print.Contains("body{display:none}") && print.Contains("photo.png"), "Print/template/noscript handling hides email content");
        string responsive = HtmlEmailDocument.Build("<picture><source media='(max-width:400px)' srcset='https://example.com/small.png 1x, https://example.com/large.png 2x'><img src='cid:logo'></picture><style media='print'>img{display:none}</style>");
        Assert(responsive.Contains("srcset=\"https://example.com/small.png 1x, https://example.com/large.png 2x\"") && responsive.Contains("<style media=\"print\">"), "Responsive image or print stylesheet lost");
        string cssCid = HtmlEmailDocument.Build("<td background='cid:bg'><div style=\"background-image:url('cid:bg')\">body</div></td>");
        Assert(cssCid.Contains("/cid/bg") && !cssCid.Contains("cid:bg"), "CID background not rewritten");

        string htmlPart = Part(authored, "text/html; charset=utf-8");
        string imagePart = "Content-Type: image/png\r\nContent-ID: <logo@mail>\r\nContent-Transfer-Encoding: base64\r\n\r\nAQIDBA==";
        string mime = Multi(htmlPart, imagePart).Replace("multipart/alternative", "multipart/related");
        int split = mime.IndexOf("AQIDBA==", StringComparison.Ordinal);
        var document = await MessageDocument.CreateAsync(CancellationToken.None, null);
        try
        {
            await document.AppendAsync(Encoding.ASCII.GetBytes(mime.Substring(0, split)), mime.Length);
            Assert(!document.Complete && document.HtmlSourcePath != null, "HTML was not available before remaining images downloaded");
            Equal(safe, HtmlEmailDocument.Read(document.HtmlSourcePath), "Decoded HTML source changed");
            using (var presenter = new EmailHtmlPresenter(document.HtmlSourcePath, document.FindImageAsync))
            {
                Assert(!presenter.View.Settings.IsJavaScriptEnabled, "Email scripts were enabled");
                int ready = 0;
                presenter.Ready += () => ready++;
                presenter.Load();
                Assert(presenter.View.DocumentUri == null, "Navigation started before the WebView entered the visual tree");
                presenter.View.RaiseLoaded();
                Uri uri = presenter.View.DocumentUri;
                presenter.View.RaiseDomLoaded(new Uri("about:blank"));
                Equal(0, ready, "The WebView's initial blank document replaced the readable body");
                presenter.View.RaiseDomLoaded(); presenter.View.RaiseDomLoaded();
                Equal(1, ready, "DOM readiness should switch representation once");
                using (var stream = (await presenter.UriToStreamAsync(uri).Task).Stream)
                using (var reader = new StreamReader(stream)) Equal(safe, reader.ReadToEnd(), "HTML stream resolver document");
                await Throws<UnauthorizedAccessException>(() => presenter.UriToStreamAsync(new Uri("https://other.test/index.html")).Task);
                Assert(!presenter.View.AllowsNavigation(new Uri("file:///secret")), "Local file navigation allowed");
                Assert(presenter.View.AllowsNavigation(new Uri(uri.AbsoluteUri + "#section")), "In-document anchor was blocked");
                Assert(!presenter.View.AllowsNavigation(new Uri(uri.GetLeftPart(UriPartial.Authority) + "/cid/secret")), "Resource navigation escaped image context");
            }
            using (var presenter = new EmailHtmlPresenter(document.HtmlSourcePath, document.FindImageAsync))
            {
                presenter.View.RaiseLoaded();
                Assert(presenter.View.DocumentUri == null, "Loaded event navigated before Load was requested");
                presenter.Load();
                Assert(presenter.View.DocumentUri != null, "Load request after Loaded did not navigate");
            }
            Task<string> pending = document.FindImageAsync("logo@mail", true, CancellationToken.None);
            Assert(!pending.IsCompleted, "CID did not wait for its own MIME part");
            await document.AppendAsync(Encoding.ASCII.GetBytes(mime.Substring(split)), mime.Length);
            string image = await pending;
            Assert(image != null && File.ReadAllBytes(image).SequenceEqual(new byte[] { 1, 2, 3, 4 }), "Progressive CID image bytes");
            document.Finish();
            Assert(await document.FindImageAsync("../message.eml", false, CancellationToken.None) == null, "Resource lookup escaped this message");
            using (var cancel = new CancellationTokenSource())
            {
                cancel.Cancel();
                await Throws<OperationCanceledException>(() => document.FindImageAsync("missing", true, cancel.Token));
            }
        }
        finally { await document.DeleteAsync(); }
        foreach (int chunk in new[] { 1, 7, 64, 8192 })
        {
            document = await MessageDocument.CreateAsync(CancellationToken.None, null);
            try
            {
                byte[] bytes = Encoding.ASCII.GetBytes(Multi(Part("plain fallback"), htmlPart));
                for (int i = 0; i < bytes.Length; i += chunk)
                    await document.AppendAsync(bytes.Skip(i).Take(chunk).ToArray(), bytes.Length);
                document.Finish();
                Assert(document.HtmlSourcePath != null && HtmlEmailDocument.Read(document.HtmlSourcePath) == safe, "HTML source depends on MIME chunk size");
            }
            finally { await document.DeleteAsync(); }
        }
        // Exact Base64 bytes, padding and chunk-boundary state must survive
        // decoding without per-quartet allocations.
        var binary = Enumerable.Range(0, 100003).Select(i => (byte)(i * 37)).ToArray();
        string encoded = Convert.ToBase64String(binary);
        foreach (int chunk in new[] { 1, 3, 7, 64, 8192 })
        {
            var decoded = new List<byte>();
            var transfer = new MimeTransferDecoder("base64", (bytes, count) => decoded.AddRange(bytes.Take(count)));
            for (int i = 0; i < encoded.Length; i += chunk) transfer.Write(encoded.Substring(i, Math.Min(chunk, encoded.Length - i)));
            transfer.Finish();
            Assert(decoded.SequenceEqual(binary), "Buffered Base64 decode changed image bytes");
        }
        foreach (string invalid in new[] { "A", "A===", "AA=A", "AA==AA==", "@@@@" })
        {
            bool rejected = false;
            try
            {
                var transfer = new MimeTransferDecoder("base64", (bytes, count) => { });
                transfer.Write(invalid); transfer.Finish();
            }
            catch (FormatException) { rejected = true; }
            Assert(rejected, "Malformed Base64 accepted: " + invalid);
        }
        // The first 64 KiB stays progressive; subsequent requests reduce latency
        // with 256 KiB batches while keeping the 64 MiB message cap unchanged.
        string largeBody = Part(new string('r', 90000));
        Reply(Open() + Fetch(largeBody.Substring(0, 65536), size: largeBody.Length) + "A3 OK fetched\r\n" +
            Fetch(largeBody.Substring(65536), size: largeBody.Length, origin: 65536) + "A4 OK fetched\r\n");
        using (var imap = new GmailImap())
            await imap.DownloadAsync(Account, "INBOX:7:9", CancellationToken.None, (bytes, total) => Task.CompletedTask);
        Assert(StreamSocket.Connections.Last().Written.Contains("BODY.PEEK[]<65536.262144>"), "Download still uses small serial requests for all image bytes");
    }

    private static Task AssetAndPivotCases()
    {
        string app = Path.Combine(Root(), "src/UwpApp");
        var manifest = XDocument.Load(Path.Combine(app, "Package.appxmanifest"));
        var families = new Dictionary<string, int[]>
        {
            ["Square44x44Logo"] = new[] { 44, 44 }, ["Square150x150Logo"] = new[] { 150, 150 },
            ["SmallTile"] = new[] { 71, 71 }, ["LargeTile"] = new[] { 310, 310 },
            ["WideLogo"] = new[] { 310, 150 }, ["SplashScreen"] = new[] { 620, 300 }, ["StoreLogo"] = new[] { 50, 50 }
        };
        var images = Directory.GetFiles(Path.Combine(app, "Assets"), "*.png", SearchOption.AllDirectories);
        foreach (string reference in manifest.Descendants().Attributes().Select(a => a.Value)
            .Concat(manifest.Descendants().Where(e => e.Name.LocalName == "Logo").Select(e => e.Value))
            .Where(value => value.StartsWith("Assets\\", StringComparison.Ordinal)))
        {
            string family = Path.GetFileNameWithoutExtension(reference.Replace('\\', '/'));
            Assert(images.Any(path => Path.GetFileName(path).StartsWith(family + ".", StringComparison.Ordinal)), "Missing asset family: " + reference);
        }
        Assert(manifest.Descendants().Attributes().Any(a => a.Name.LocalName == "Square71x71Logo") &&
            manifest.Descendants().Attributes().Any(a => a.Name.LocalName == "Square310x310Logo"), "New tile families are unused");
        foreach (string image in images)
        {
            string name = Path.GetFileName(image);
            int[] size = families[name.Split('.')[0]];
            Match scale = Regex.Match(name, @"\.scale-(\d+)\.png\z");
            Match target = Regex.Match(name, @"[._]targetsize-(\d+)\.png\z");
            int width, height;
            if (scale.Success)
            {
                double factor = int.Parse(scale.Groups[1].Value) / 100.0;
                width = (int)Math.Round(size[0] * factor, MidpointRounding.AwayFromZero);
                height = (int)Math.Round(size[1] * factor, MidpointRounding.AwayFromZero);
            }
            else { Assert(target.Success, "Unknown asset qualifier: " + name); width = height = int.Parse(target.Groups[1].Value); }
            byte[] bytes = File.ReadAllBytes(image);
            int actualWidth = (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
            int actualHeight = (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];
            Assert(width == actualWidth && height == actualHeight, "Asset qualifier dimensions: " + name);
        }
        XNamespace ns = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var xaml = XDocument.Load(Path.Combine(app, "Views/MainPage.xaml"));
        var pivot = xaml.Descendants(ns + "Pivot").Single();
        Assert((string)pivot.Attribute("ItemsSource") == "{Binding Categories}" &&
            ((string)pivot.Attribute("SelectedItem")).Contains("TwoWay"), "Native Pivot selection is disconnected");
        Assert(!xaml.Descendants().Attributes().Any(a => a.Name.LocalName.StartsWith("Manipulation", StringComparison.Ordinal)), "Custom swipe gestures still intercept Pivot");
        return Task.CompletedTask;
    }

    private static string JoinedToText(List<BodySpan> spans) => string.Concat(spans.Select(s => s.Text));

    private static async Task Until(Func<bool> condition)
    {
        for (int i = 0; i < 200 && !condition(); i++) await Task.Delay(10);
        Assert(condition(), "Asynchronous command did not complete");
    }
    private static async Task WaitForIdle(MainPageViewModel vm)
    {
        for (int i = 0; i < 100 && vm.IsLoading; i++) await Task.Delay(10);
        Assert(!vm.IsLoading, "Mailbox did not become idle");
    }
}
