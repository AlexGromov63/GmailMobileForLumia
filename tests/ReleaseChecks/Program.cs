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
        await Check("Reader retry, paging commands, cancel and close", ReaderCases);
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
            var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(file), new CSharpParseOptions(LanguageVersion.CSharp7_3));
            Assert(!tree.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error), "Syntax: " + file);
        }
        XNamespace ms = "http://schemas.microsoft.com/developer/msbuild/2003";
        var project = XDocument.Load(Path.Combine(root, "GmailMobile.csproj"));
        Assert(project.Descendants(ms + "Content").Any(e => (string)e.Attribute("Include") == @"Properties\Default.rd.xml"),
            ".NET Native directives must be Content so they enter the package payload");
        foreach (var item in project.Descendants().Where(e => new[] { "Compile", "Page", "ApplicationDefinition", "AppxManifest", "None" }.Contains(e.Name.LocalName)))
            Assert(File.Exists(Path.Combine(root, item.Attribute("Include").Value.Replace('\\', '/'))), "Missing project file: " + item);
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
        foreach (var language in new[] { "en", "ru" })
        {
            AppStrings.Current.SetLanguage(language);
            foreach (var property in typeof(AppStrings).GetProperties().Where(p => p.PropertyType == typeof(string) && p.Name != "LanguageCode"))
                Assert(!string.IsNullOrEmpty((string)property.GetValue(AppStrings.Current)), "Empty localized property: " + property.Name);
        }
        AppStrings.Current.SetLanguage("en");
        return Task.CompletedTask;
    }
    private static string Parse(string message, int chunk, Action<List<MessageAttachment>, List<string>> inspect = null)
    {
        string dir = Path.Combine(ApplicationData.Current.TemporaryFolder.Path, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var output = new StringBuilder(); var attachments = new List<MessageAttachment>(); var warnings = new List<string>();
        try
        {
            using (var reader = new MimeStreamReader(dir, s => output.Append(s), warnings.Add, attachments, CancellationToken.None))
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
    private static string Octets(string text) => Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(text));
    private static string Part(string content, string type = "text/plain; charset=utf-8", string transfer = "8bit") =>
        "Content-Type: " + type + "\r\nContent-Transfer-Encoding: " + transfer + "\r\n\r\n" + content;
    private static string Multi(params string[] parts) => "Content-Type: multipart/alternative; boundary=B\r\n\r\n--B\r\n" + string.Join("\r\n--B\r\n", parts) + "\r\n--B--\r\n";
    private static Task MimeCases()
    {
        foreach (int chunk in Chunks)
        {
            Equal("Привет 😀\r\n\r\n", Parse(Part(Octets("Привет 😀")), chunk), "UTF8 chunk " + chunk);
            string legacy = Encoding.Latin1.GetString(Encoding.GetEncoding("windows-1251").GetBytes("Привет"));
            Equal("Привет\r\n\r\n", Parse(Part(legacy, "text/plain; charset=windows-1251"), chunk), "Legacy charset");
            Equal("Привет\r\n\r\n", Parse(Part("=D0=9F=D1=80=D0=B8=\r\n=D0=B2=D0=B5=D1=82", transfer: "quoted-printable"), chunk), "Quoted printable");
            Equal("Привет 😀\r\n\r\n", Parse(Part(Convert.ToBase64String(Encoding.UTF8.GetBytes("Привет 😀")), transfer: "base64"), chunk), "Base64");
            string html = Parse(Part("<head>hidden</head><p>A &amp; B</p><!--comment--><script>evil()</script><div>C</div>", "text/html"), chunk);
            Equal("A & B\nC\n\r\n\r\n", html, "HTML conversion");
            Equal("plain\r\n\r\n", Parse(Multi(Part("plain"), Part("<b>html</b>", "text/html")), chunk), "Alternative duplication");
            string longLine = new string('x', 8192) + "--B\r\ncontinued";
            Assert(Parse(Multi(Part(longLine)), chunk).Contains(longLine), "Mid-line boundary must not truncate");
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
        var reconstructed = new StringBuilder();
        for (long page = 0; page < doc.Pages; page++) reconstructed.Append(await doc.ReadPageAsync(page));
        Equal(body + "\r\n\r\n", reconstructed.ToString(), "Exact page reconstruction");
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
        vm.NextPageCommand.Execute(null);
        await Until(() => vm.PageInfo.StartsWith("2 /", StringComparison.Ordinal));
        Equal(new string('x', 100) + "\r\n\r\n", vm.PageBody, "Reader second page");
        vm.PreviousPageCommand.Execute(null);
        await Until(() => vm.PageInfo.StartsWith("1 /", StringComparison.Ordinal));
        Equal(MessageDocument.PageChars, vm.PageBody.Length, "Reader first page");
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
