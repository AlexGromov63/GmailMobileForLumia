using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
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
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Windows.ApplicationModel.Background;
using Windows.Foundation;
using Windows.Networking.Sockets;
using Windows.UI.Notifications;
using Windows.ApplicationModel.Activation;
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
        await Check("UWP API compatibility regression guards", UwpCompatibilityChecks);
        await Check("Offline mailbox search, display names and unread filter", MailboxSearchCases);
        await Check("Long-header reader recovers missing previews across refresh", PreviewRecoveryCases);
        await Check("Mobile search, reader, draft and settings UI wiring", MobileWorkflowCases);
        await Check("Stable unread gutter and theme-preserving editor focus", EditorThemeCases);
        await Check("HTML deadline, missing Loaded and late navigation callbacks", HtmlDeadlineCases);
        await Check("Local first layout and large newsletter original", FastLayoutCases);
        await Check("Paging takes priority over category prefetch", PagingPriorityCases);
        await Check("Read and Trash from search reconcile hidden categories", ReaderSearchChangeCases);
        await Check("MIME plain UTF-8 and legacy charsets", () => MimeCases());
        await Check("HTML-free previews preserve intentional plain text", PreviewTextCases);
        await Check("Mislabeled and escaped markup across MIME transfer boundaries", MalformedMarkupCases);
        await Check("Multipart preview selection and offline preview repair", PreviewSelectionCases);
        await Check("MIME attachments preserve exact bytes", () => AttachmentCases());
        await Check("Empty and unsupported MIME alternatives", () => AlternativeCases());
        await Check("Truncated and malformed Base64 previews decode without throwing", Base64PreviewCases);
        await Check("Reader paging, progress, original preservation and cleanup", DocumentCases);
        await Check("Reader cancellation and stale-file cleanup", CancellationCases);
        await Check("IMAP category search and UID-based preview", ImapPreview);
        await Check("IMAP download, mark-read, move and UIDVALIDITY protection", ImapMutations);
        await Check("IMAP literal folder names", ImapLiteralFolders);
        await Check("Spam move, fallback, UID guard and folder discovery", SpamCases);
        await Check("Reply recipient, subject, draft and account isolation", ReplyCases);
        await Check("SMTP UTF-8 headers, body wrapping and recipient validation", SmtpCases);
        await Check("Credential restoration, rejection and empty-vault sign-out", AuthCases);
        await Check("Vault removal failures, fallback safety and draft naming", MultiAccountVaultCases);
        await Check("Exact-credential tombstones block removal-failure resurrection", CredentialTombstoneCases);
        await Check("Durable sign-out markers and verified same-secret sign-in", SignOutDurabilityCases);
        await Check("SMTP account binding survives an in-flight account switch", SendAccountBindingCases);
        await Check("Cold vault failure surfaces retryable UI and background status", ColdVaultFailureCases);
        await Check("Minimized Inbox refreshes on background arrivals before cache expiry", MinimizedInboxCases);
        await Check("Reopening without a queued event refreshes recent mail and follows the newest row only at the top", ReopenInboxCases);
        await Check("Hidden cached inbox applies live changes on activation", HiddenPageInboxCases);
        await Check("Vault read failure keeps picker, switch refusal and later retry", VaultReadFailureCases);
        await Check("Unreadable secret keeps the account name until retrieval succeeds", VaultSecretReadFailureCases);
        await Check("Successful empty vault read clears snapshots and cleanup stays correct", VaultEmptyReadCases);
        await Check("Composer readiness, failure, retry and success", ComposeCases);
        await Check("Draft decoding is all-or-nothing and never trims legacy text", ComposeDraftStoreCases);
        await Check("Mailbox selection and navigation cancellation", MailboxCases);
        await Check("Account subtitle and sign-out confirmation", AccountHeaderCases);
        await Check("Account picker, switch, add-account and fallback sign-out", AccountPickerCases);
        await Check("Account dialog one-shot pending action and single-dialog rule", AccountDialogPendingCases);
        await Check("Add cancel/failure keeps the in-flight mailbox load running", AddAccountInFlightLoadCases);
        await Check("Durable sign-out failure does not cancel the in-flight load", SignOutFailureInFlightCases);
        await Check("Queued live refresh resumes while an account error remains", AccountErrorQueuedRefreshCases);
        await Check("Mailbox UID pagination, cyclic categories and bounded cache", MailboxPagingCases);
        await Check("Category collection identity and sequential bounded prefetch", CategoryPrefetchCases);
        await Check("Category prefetch selection priority and navigation cancellation", CategoryPrefetchCancellationCases);
        await Check("Category scroll-anchor lifecycle source checks", CategoryScrollSourceCases);
        await Check("Category scroll visual-tree startup lifecycle", CategoryScrollVisualTreeCases);
        await Check("Mailbox scroll session reset and message return", ScrollSessionCases);
        await Check("Cross-category temporary new-mail status", NewMailNoticeCases);
        await Check("Settings notification status uses declarative theme resources", NotificationStatusResourceCases);
        await Check("Persistent preview order, bounds, atomic recovery and account isolation", PersistentPreviewStorageCases);
        await Check("Refused IMAP connection preserves cached mail and retries once", RefusedMailboxCases);
        await Check("Persistent first-page cursor and stale/offline restart", PersistentPreviewPagingCases);
        await Check("First-page merge, collection identity and UIDVALIDITY replacement", PersistentPreviewMergeCases);
        await Check("Refresh UID windows, deletions and selected-list bound", MailboxRefreshWindowCases);
        await Check("Inbox dirty coalescing, selection priority and obsolete loads", InboxReconciliationCases);
        await Check("Account fallback activation and stale mutation isolation", AccountFallbackCases);
        await Check("Scoped read persistence and deletion first-page backfill", ScopedMutationCases);
        await Check("Folder-wide UIDVALIDITY reset including empty and speculative pages", FolderValidityResetCases);
        await Check("Preview save/delete invocation ordering and account re-add", PreviewGenerationOrderingCases);
        await Check("Nonblocking sequential restore, deactivation bound and outgoing scroll", RestoreAndDeactivationCases);
        await Check("Non-INBOX deactivation bound and continuation", FolderDeactivationBoundCases);
        await Check("Append UIDVALIDITY recovery with empty server pages", AppendUidValidityRecoveryCases);
        await Check("Dirty deletion markers survive restart and clear after backfill", DirtyDeletionRestartCases);
        await Check("Account removal purges only its preview cache", AccountPurgeIntegrationCases);
        await Check("Global preview clear removes orphans, reports failures and orders saves", PreviewGlobalClearCases);
        await Check("Clean preview miss keeps the restore marker", PreviewCacheMissingCases);
        await Check("Transient preview read failure stays retryable for the session", PreviewCacheRetryCases);
        await Check("Vault and cache diagnostic stage source checks", VaultCacheDiagnosticsSourceCases);
        await Check("Sync and live diagnostic stages contain no account identity", DiagnosticStagePrivacyCases);
        await Check("Message cache offline hit, raw/attachment bytes and progressive replay", MessageCacheHitCases);
        await Check("Message cache corrupt entry auto network fallback", MessageCacheCorruptCases);
        await Check("Message cache partial/cancelled download not stored", MessageCachePartialCases);
        await Check("Message cache 25MiB per-message limit and 100MiB global LRU", MessageCacheSizeCases);
        await Check("Message cache account isolation, Trash/UIDVALIDITY/account purge", MessageCachePurgeCases);
        await Check("Message cache store/load ordering and index corruption recovery", MessageCacheOrderingCases);
        await Check("Reader retry, paging commands, cancel and close", ReaderCases);
        await Check("Body records, links and inert HTML", BodyCases);
        await Check("Gmail composer fonts, size, nesting and native rendering", ComposerFontCases);
        await Check("HTML layout markup, progressive CID resources and download batches", HtmlLayoutCases);
        await Check("Native Pivot markup and qualified package asset families", AssetAndPivotCases);
        await Check("Category selection, carousel wraparound and compact Lumia list", CategoryHeaderCases);
        await Check("Pivot header spacing and alternate template fallback", CompactPivotCases);
        await Check("Settings diagnostics follow the UWP build configuration", SettingsDiagnosticCases);
        await Check("IMAP STATUS parsing, baseline and bounded new-UID previews", ImapSyncCases);
        await Check("Sync state persistence, restart high-water and UIDVALIDITY reset", SyncStateCases);
        await Check("Sequential account sync after rejection and offline", SyncSequentialAccountCases);
        await Check("Overlapping sync trigger coalescing", SyncCoalescingCases);
        await Check("Active-only sync scope and account-switch discard", SyncAccountScopeCases);
        await Check("Removed accounts cannot commit or notify after captured sync", SyncRemovalLifecycleCases);
        await Check("Cancelled sync wait preserves merged broker follow-up", SyncIndependentCoalescingCases);
        await Check("Background TimeTrigger registration, interval changes and denied access", BackgroundRegistrationCases);
        await Check("Background activation deferral, cancellation and signed-out no-op", BackgroundActivationCases);
        await Check("Toast single, multiple, baseline suppression and dedupe", GoalDToastCases);
        await Check("Cursor outage, retry preservation and explicit repair", CursorRecoveryCases);
        await Check("Large sparse arrival summaries survive failed submissions and restart", SummaryRecoveryCases);
        await Check("Scheduled accounts rotate and partial runs retain prior success", DeliveryScheduleCases);
        await Check("Read confirmation removes only the matching account toast", DismissalCases);
        await Check("Background delivery survives interruption after saving new mail", InterruptedNotificationCases);
        await Check("Toast foreground, private, notifications-off and system-disabled", GoalDToastPreferenceCases);
        await Check("Live tile aggregate, private mode, zero clear and XML escaping", GoalDLiveTileCases);
        await Check("Account purge clears only its tile, toasts, launch and sync state", GoalDAccountPurgeCases);
        await Check("Toast activation cold, warm and summary routing", GoalDActivationCases);
        await Check("Toast activation malformed, stale, wrong-account and missing fallback", GoalDActivationFallbackCases);
        await Check("Goal D localization, manifest and wiring source checks", GoalDSourceCases);
        await Check("Goal E CAPABILITY, IDLE events and no-IDLE fallback", GoalEIdleProtocolCases);
        await Check("Goal E DONE/re-IDLE cadence and cancellation", GoalEIdleReIdleCases);
        await Check("Foreground startup establishes baseline before IDLE", ForegroundBaselineCases);
        await Check("Reconnect catch-up and silent IDLE update inbox and notify", LiveCatchupCases);
        await Check("Failed foreground sync retries without another arrival", ForegroundRecoveryCases);
        await Check("Goal E live activity coalesces into one foreground sync", GoalELiveCoalescingCases);
        await Check("Goal E live activity uses the shared notification path once", GoalENotificationCases);
        await Check("Goal E app-open status fallback without IDLE capability", GoalENoIdleFallbackCases);
        await Check("Inbox refresh wakes a refused live connection without waiting for backoff", MailboxRecoveryWakeCases);
        await Check("Goal E reconnect backoff resets after a stable session", GoalEReconnectBackoffCases);
        await Check("Goal E account switch invalidates the old live session", GoalEAccountSwitchCases);
        await Check("Live session cleanup waits for cancellation with a bounded fallback", LiveCleanupCases);
        await Check("On-demand GitHub updates select only stable Lumia bundles", GitHubReleaseCases);
        await Check("Package update refreshes background access and both registrations once", BackgroundUpdateCases);
        await Check("Goal E socket broker registration and Wake/DoNotWake fallback", GoalEBrokerRegistrationCases);
        await Check("Goal E broker reclaim keeps one socket and discards stale accounts", GoalEBrokerReclaimCases);
        await Check("Minimize replaces a stuck Windows read before suspension", StalledHandoffCases);
        await Check("Closed WinRT sockets recover on suspend and between consecutive mail wakes", ClosedBrokerCases);
        await Check("Suspension during reconnect restores socket and delivers new mail", SuspensionReconnectCases);
        await Check("Goal E suspension transfer and resume adoption", GoalEBrokerSuspendResumeCases);
        await Check("Suspension during a split EXISTS or loss of network preserves delivery", InterruptedHandoffCases);
        await Check("Periodic activation repairs timed-out handoff without duplicating a listener", TimerRepairCases);
        await Check("Consecutive socket wakes during a slow mail fetch", OverlappingMailWakeCases);
        await Check("Network restoration syncs and repairs IDLE after offline startup", InternetRecoveryCases);
        await Check("Each account submits its toast before the next login", EarlyAccountDeliveryCases);
        await Check("Temporary IMAP refusal keeps the saved account and its baseline", TemporaryLoginCases);
        await Check("Foreground termination leaves a replayable toast and safe XML", ForegroundInterruptionCases);
        await Check("Early EXISTS and a buffered arrival during re-IDLE", EarlyWakeCases);
        await Check("Silent or stalled IDLE renewal catches up and replaces the listener", BrokerDeadlineCases);
        await Check("One transient failure retries inside the same socket activation", FastWakeRetryCases);
        await Check("Socket renewal retries failed mail check and retains the IDLE deadline", WakeRetryCases);
        await Check("Goal E socket activation, keepalive, close and cancellation", GoalEBrokerActivationCases);
        await Check("Goal E foreground wake handback keeps one live session", GoalEBrokerHandbackCases);
        await Check("Goal E disable, sign-out and suspended account switch", GoalEDisableSignOutBrokerCases);
        await Check("Broker standby support and registration across battery and network changes", BrokerEnvironmentDowngradeCases);
        await Check("Cold broker ownership and exact protocol validation", BrokerColdOwnershipCases);
        await Check("Concurrent resume and wake retain one owner", BrokerConcurrentOwnerCases);
        await Check("Last-account timer unregister and handoff disposal", LastAccountAndHandoffResourceCases);
        await Check("Goal E wiring and socket-broker source checks", GoalESourceCases);
        await Check("Live inbox dispatcher marshals, coalesces and rejects stale account events", InboxDispatchCases);
        await Check("App startup containment and DesktopDiagnostic diagnostics source checks", StartupContainmentSourceCases);
        await ApplicationData.Current.TemporaryFolder.DeleteAsync();
        Console.WriteLine("Checks: " + passed + " groups passed; " + failed + " failed.");
        if (failed > 0) Environment.ExitCode = 1;
    }
    private static async Task ClearPreviewCaches()
    {
        StorageFile.FailCopyAndReplace = false;
        ApplicationDataContainer.FailWrites = false;
        ApplicationDataContainer.FailReads = false;
        ApplicationDataContainer.FailCursorReads = false;
        ToastNotifier.ThrowOnShow = false;
        StreamSocket.ConnectedAsync = null;
        StorageFile.BeforeOpenReadAsync = null;
        StorageFile.BeforeCopyAndReplaceAsync = null;
        StorageFile.BeforeDeleteAsync = null;
        StorageFile.SizeOverride = null;
        StorageFolder.BeforeDeleteAsync = null;
        StorageFolder.BeforeGetFilesAsync = null;
        StorageFolder.BeforePathAccess = null;
        PasswordVault.RetrieveAllFailure = null;
        PasswordVault.RetrievePasswordFailure = null;
        // A held/armed dialog from an account-flow group must never leave a
        // later ShowAsync hanging or spuriously overlapping.
        Windows.UI.Xaml.Controls.ContentDialog.ResetShow();
        foreach (string account in new[] { Account.Key, "first@example.com", "second@example.com",
            "cache-a@example.com", "cache-b@example.com" })
            await PreviewCacheService.DeleteAccountAsync(account);
        // Clear full messages before the final file sweep so its valid empty
        // index does not become an unexpected file in preview-only fixtures.
        await MessageCacheService.ClearAllAsync();
        var files = await ApplicationData.Current.LocalCacheFolder.GetFilesAsync();
        foreach (var file in files) await file.DeleteAsync();

        // Reader folders and test-only limits are reset between every group so a
        // failed cache group cannot contaminate Reader/Body or later cache loads.
        MessageCacheService.ResetTestLimits();
        await MessageDocument.CleanupTemporaryFilesAsync();
    }
    private static async Task Check(string name, Func<Task> run)
    {
        await ClearPreviewCaches();
        try { await run(); passed++; Console.WriteLine("PASS " + name); }
        catch (Exception ex) { failed++; Console.WriteLine("FAIL " + name + ": " + ex); }
        finally
        {
            StreamSocket.Replies.Clear();
            StreamSocket.DelayMilliseconds = 0;
            await ClearPreviewCaches();
        }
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
    // Extracts one method body by brace matching, so a wiring assertion covers
    // that method instead of any occurrence anywhere in the file.
    private static string MethodBody(string source, string signature)
    {
        int start = source.IndexOf(signature, StringComparison.Ordinal);
        if (start < 0) throw new Exception("Method not found: " + signature);
        int open = source.IndexOf('{', start + signature.Length);
        if (open < 0) throw new Exception("Method body not found: " + signature);
        int depth = 0;
        for (int i = open; i < source.Length; i++)
        {
            if (source[i] == '{') depth++;
            else if (source[i] == '}')
            {
                depth--;
                if (depth == 0) return source.Substring(open, i - open + 1);
            }
        }
        throw new Exception("Unbalanced braces in " + signature);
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
            // System.Diagnostics.Trace lives outside the UWP API surface
            // (CS0103 in the UWP build even though a .NET SDK compile passes);
            // use Debug.WriteLine (DEBUG) or the StartupTrace log instead.
            // Debugger.Log is also absent from the VS 2017/16299 UWP surface.
            // Comments may name the APIs, so match code only.
            string code = Regex.Replace(source, @"//[^\r\n]*", "");
            Assert(!Regex.IsMatch(code, @"\bTrace\.(WriteLine|Write|WriteIf|Indent)\b"),
                "System.Diagnostics.Trace is unavailable on UWP: " + file);
            Assert(!code.Contains("Debugger.Log"),
                "Debugger.Log is unavailable on UWP: " + file);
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
        // In-process background activation: App handles OnBackgroundActivated
        // and delegates to the service without a TaskEntryPoint.
        string appSource = File.ReadAllText(Path.Combine(root, "App.xaml.cs"));
        Assert(appSource.Contains("OnBackgroundActivated") && appSource.Contains("RunActivationAsync"),
            "App must route background activation to BackgroundSyncService");
        string backgroundSource = File.ReadAllText(Path.Combine(root, "Services/BackgroundSyncService.cs"));
        Assert(!backgroundSource.Contains("TaskEntryPoint ="),
            "In-process background task must not set TaskEntryPoint");
        Assert(backgroundSource.Contains("IsNetworkRequested = true") &&
            backgroundSource.Contains("InternetAvailable"),
            "Background task must declare a network request and a connectivity condition");
        Assert(appSource.Contains("SettingsChanged") && appSource.Contains("EnsureRegisteredAsync"),
            "App must re-register when the background interval/enabled preference changes");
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

    private static string ReceiverCallName(InvocationExpressionSyntax invocation)
    {
        var access = invocation.Expression as MemberAccessExpressionSyntax;
        var receiver = access?.Expression as InvocationExpressionSyntax;
        var receiverAccess = receiver?.Expression as MemberAccessExpressionSyntax;
        return receiverAccess?.Name.Identifier.ValueText;
    }

    private static Task UwpCompatibilityChecks()
    {
        string root = Path.Combine(Root(), "src/UwpApp");
        // Audited Windows.UI.Xaml.Controls.Symbol names used by this app,
        // available at minimum OS 15063. Icon strings are converted only when
        // Windows instantiates XAML; C# compilation cannot reject Icon="Reply".
        // https://learn.microsoft.com/en-us/uwp/api/windows.ui.xaml.controls.symbol
        var supportedIcons = new HashSet<string>(StringComparer.Ordinal)
        {
            "MailReply", "Attach", "Delete", "Send", "AlignLeft", "Back", "Download",
            "ReportHacked", "ViewAll", "Contact", "Mail", "Refresh", "Setting", "Up"
        };
        foreach (string markup in Directory.GetFiles(Path.Combine(root, "Views"), "*.xaml"))
            foreach (var attribute in XDocument.Load(markup).Descendants().Attributes()
                .Where(a => (a.Name.LocalName == "Icon" || a.Name.LocalName == "Symbol") &&
                    !a.Value.StartsWith("{Binding ", StringComparison.Ordinal)))
                Assert(supportedIcons.Contains(attribute.Value),
                    "Unaudited or invalid UWP symbol '" + attribute.Value + "' in " + Path.GetFileName(markup));

        var winrtConfigureAwaitOperations = new HashSet<string>(StringComparer.Ordinal)
        {
            "GetFileAsync", "TryGetItemAsync", "CreateFileAsync", "DeleteAsync", "CopyAndReplaceAsync",
            "GetFilesAsync", "GetFoldersAsync", "GetBasicPropertiesAsync", "RequestAccessAsync",
            "CreateFolderAsync", "CopyAsync", "GetFileFromPathAsync", "PickSaveFileAsync",
            "LaunchFileAsync", "LaunchUriAsync", "CancelIOAsync"
        };
        foreach (var file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains("/obj/") && !p.Contains("/bin/")))
        {
            string source = File.ReadAllText(file);
            string filename = Path.GetFileName(file);
            var syntaxRoot = CSharpSyntaxTree.ParseText(source,
                new CSharpParseOptions(LanguageVersion.CSharp7_3)).GetRoot();

            // Array.AsReadOnly is not available on UWP
            Assert(!source.Contains("Array.AsReadOnly"),
                "Array.AsReadOnly is unavailable on UWP (use ReadOnlyCollection<T>): " + filename);

            // byte[].AsMemory is not available on UWP 15063
            Assert(!source.Contains(".AsMemory("),
                "byte[].AsMemory is unavailable on UWP 15063 (use bounded byte[] copy): " + filename);

            // Storage OpenStream extensions already return Task<Stream>. WinRT
            // operations, in contrast, must be converted before ConfigureAwait.
            foreach (var invocation in syntaxRoot.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                var access = invocation.Expression as MemberAccessExpressionSyntax;
                if (access == null) continue;
                string method = access.Name.Identifier.ValueText;
                string receiverCall = ReceiverCallName(invocation);
                if (method == "AsTask")
                    Assert(receiverCall != "OpenStreamForReadAsync" && receiverCall != "OpenStreamForWriteAsync",
                        "OpenStreamForRead/WriteAsync already returns Task<Stream>; remove .AsTask(): " + filename);
                if (method == "ConfigureAwait")
                    Assert(!winrtConfigureAwaitOperations.Contains(receiverCall),
                        "WinRT operation must use .AsTask().ConfigureAwait(false): " + filename);
            }

            // With Windows.Storage.Streams imported, an unqualified Buffer is
            // ambiguous between System.Buffer and the WinRT Buffer type.
            if (source.Contains("using Windows.Storage.Streams;"))
                foreach (var access in syntaxRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                    .Where(member => member.Name.Identifier.ValueText == "BlockCopy"))
                {
                    var qualifier = access.Expression as IdentifierNameSyntax;
                    Assert(qualifier == null || qualifier.Identifier.ValueText != "Buffer",
                        "Buffer.BlockCopy must be qualified as System.Buffer.BlockCopy: " + filename);
                }

            // AllowedWithAlwaysOn is not available on UWP 15063 (use AlwaysAllowed)
            Assert(!source.Contains("BackgroundAccessStatus.AllowedWithAlwaysOn"),
                "BackgroundAccessStatus.AllowedWithAlwaysOn unavailable on UWP 15063 (use AlwaysAllowed): " + filename);

            // BackgroundTaskCanceledEventArgs does not exist on UWP (use BackgroundTaskCancellationReason)
            Assert(!source.Contains("BackgroundTaskCanceledEventArgs") &&
                   !source.Contains("TypedEventHandler<IBackgroundTaskInstance"),
                "Use BackgroundTaskCanceledEventHandler with BackgroundTaskCancellationReason: " + filename);

            // Unsupported SHA256 APIs on UWP 15063 - only check UWP code paths
            if (source.Contains("#if WINDOWS_UWP"))
            {
                // Extract only the UWP code path (between #if WINDOWS_UWP and #else/#endif)
                var lines = source.Split('\n');
                var uwpLines = new List<string>();
                bool inUwpBlock = false;
                foreach (var line in lines)
                {
                    if (line.Contains("#if WINDOWS_UWP")) inUwpBlock = true;
                    else if (line.Contains("#else") || line.Contains("#endif")) inUwpBlock = false;
                    if (inUwpBlock) uwpLines.Add(line);
                }
                var uwpCode = string.Join("\n", uwpLines);

                Assert(!uwpCode.Contains("new CryptoStream"),
                    "CryptoStream with SHA256 unavailable on UWP (use HashAlgorithmProvider): " + filename);
                Assert(!uwpCode.Contains(".TransformBlock(") && !uwpCode.Contains(".TransformFinalBlock("),
                    "TransformBlock/TransformFinalBlock unavailable on UWP (use CryptographicHash.Append): " + filename);
                Assert(!uwpCode.Contains("SHA256.Hash"),
                    "SHA256.Hash property unavailable on UWP: " + filename);
            }

            // Action to DispatchedHandler must use lambda
            Assert(!Regex.IsMatch(source, @"RunAsync\([^,]+,\s*action\s*\)"),
                "DispatchedHandler requires lambda, not Action: " + filename);
        }

        // A Task.AsTask substitute hides invalid OpenStream calls in the portable
        // build. Only the fake WinRT operation interfaces may have AsTask methods.
        string substitutesPath = Path.Combine(Root(), "tests/ReleaseChecks/PlatformSubstitutes.cs");
        var substitutesRoot = CSharpSyntaxTree.ParseText(File.ReadAllText(substitutesPath),
            new CSharpParseOptions(LanguageVersion.CSharp7_3)).GetRoot();
        foreach (var method in substitutesRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(candidate => candidate.Identifier.ValueText == "AsTask"))
        {
            var parameter = method.ParameterList.Parameters.FirstOrDefault();
            string receiverType = parameter?.Type?.ToString().Replace("global::", "").Replace(" ", "") ?? "";
            bool fakeWinRt = receiverType == "IAsyncAction" ||
                receiverType.EndsWith("Windows.Foundation.IAsyncAction", StringComparison.Ordinal) ||
                receiverType.StartsWith("IAsyncOperation<", StringComparison.Ordinal) ||
                receiverType.Contains("Windows.Foundation.IAsyncOperation<");
            Assert(fakeWinRt,
                "AsTask substitutes are allowed only for fake WinRT IAsyncAction/IAsyncOperation: " + method);
        }
        return Task.CompletedTask;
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
            foreach (var message in new[] {
                Multi(Part("first section"), Part("<b>second section</b>", "text/html")),
                Multi(Part("<b>first section</b>", "text/html"), Part("second section")) })
            {
                string mixed = Text(Paged(Parse(message.Replace("multipart/alternative", "multipart/mixed"), chunk), 256));
                Assert(mixed.Contains("first section") && mixed.Contains("second section"),
                    "multipart/mixed text sections were treated as alternatives");
            }
            string htmlOnly = Text(Paged(Parse(Multi(Part("<p>html only</p>", "text/html")), chunk), 256));
            Equal("html only\n", htmlOnly, "Single HTML alternative");
        }
        return Task.CompletedTask;
    }
    private static string DecodedBody(string base64)
    {
        var message = MailMime.Parse(Encoding.UTF8.GetBytes(
            "Content-Type: text/plain; charset=utf-8\r\nContent-Transfer-Encoding: base64\r\n\r\n" + base64));
        return message.Body;
    }

    private static Task Base64PreviewCases()
    {
        byte[] payload = Encoding.UTF8.GetBytes("Preview payload: exact bytes 0123456789");
        string encoded = Convert.ToBase64String(payload);
        // Every truncation remainder of a preview fetch must decode only the
        // complete quartets and fail safely for the partial one.
        for (int cut = 0; cut <= encoded.Length; cut++)
        {
            string preview = encoded.Substring(0, cut);
            int usable = preview.Length - preview.Length % 4;
            string expected = usable == 0
                ? ""
                : Encoding.UTF8.GetString(Convert.FromBase64String(preview.Substring(0, usable)));
            Equal(expected.Trim(), DecodedBody(preview), "Truncated Base64 preview at " + cut + "/" + encoded.Length);
        }
        // Whitespace inside a MIME payload is not data and must not change bytes.
        string wrapped = string.Join("\r\n", Regex.Matches(encoded, ".{1,8}").Cast<Match>().Select(m => m.Value));
        Equal(Encoding.UTF8.GetString(payload), DecodedBody(wrapped), "Line-wrapped Base64 preview");
        Equal(Encoding.UTF8.GetString(payload), DecodedBody(Regex.Replace(encoded, ".{4}", "$0 ")),
            "Space-separated Base64 preview");
        Equal(Encoding.UTF8.GetString(payload), DecodedBody("\r\n" + encoded + "\r\n  "),
            "Base64 preview surrounded by whitespace");
        // Malformed padding or alphabet must fail safely, not escape parsing.
        foreach (string invalid in new[] { "@@@@", "AA=A", "A===", "====", "AA==AA==", "A@==", "AB=C" })
            Equal("", DecodedBody(invalid), "Malformed Base64 preview: " + invalid);
        // Damaged presentation records with truncated or invalid alt/source
        // Base64 decode to empty text without raising out of the decoder.
        var decoder = new EmailBodyDecoder();
        string record = new string(BodyStream.RecordStart, 1) + "P5:@@@@@V3:A@==" +
            new string(BodyStream.FlagsEnd, 1) + "x" + new string(BodyStream.RecordEnd, 1);
        var recordSpan = decoder.Decode(record, flush: true).SelectMany(line => line.Spans).Single(span => span.IsImage);
        Equal("x", recordSpan.Text, "Malformed record text");
        Equal("", recordSpan.ImageAlt, "Malformed record image alt");
        Equal("", recordSpan.ImageSource, "Malformed record image source");
        // Valid encoded-word headers keep their exact decoded text; adjacent
        // encoded words separated by folded whitespace join into one header.
        string subject = "Привет мир";
        string display = "Имя Отправитель";
        var header = MailMime.Parse(Encoding.UTF8.GetBytes(
            "Subject: =?UTF-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(subject)) + "?=\r\n" +
            "From: =?UTF-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(display)) + "?= <a@example.com>\r\n" +
            "Content-Type: text/plain; charset=utf-8\r\n\r\nbody"));
        Equal(subject, header.Subject, "Base64 encoded-word subject");
        Equal(display + " <a@example.com>", header.From, "Base64 encoded-word display name");
        string folded = "=?UTF-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes("Две")) +
            "?=\r\n =?UTF-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes("части")) + "?=";
        var joined = MailMime.Parse(Encoding.UTF8.GetBytes(
            "Subject: " + folded + "\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nbody"));
        Equal("Двечасти", joined.Subject, "Folded Base64 encoded-word subject");
        // The new path must not use FormatException as control flow: count
        // first-chance FormatExceptions on the parse thread for known
        // truncated and malformed input. At first-chance time the runtime
        // stack trace only covers the throwing frame, so the thread is the
        // reliable way to attribute the exception to these synchronous calls.
        int parseThread = Thread.CurrentThread.ManagedThreadId;
        int observed = 0;
        EventHandler<FirstChanceExceptionEventArgs> counter = (sender, args) =>
        {
            if (args.Exception is FormatException &&
                Thread.CurrentThread.ManagedThreadId == parseThread)
                Interlocked.Increment(ref observed);
        };
        AppDomain.CurrentDomain.FirstChanceException += counter;
        try
        {
            foreach (string preview in new[]
            {
                encoded.Substring(0, encoded.Length - 1), encoded.Substring(0, 3),
                encoded.Substring(0, encoded.Length % 4 + 1), "@@@@", "AA=A", "A===", "AB=C"
            })
                DecodedBody(preview);
            MailMime.Parse(Encoding.UTF8.GetBytes(
                "Subject: =?UTF-8?B?0J/RgA?=\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nbody"));
            Equal(0, observed, "Malformed Base64 raised a first-chance FormatException inside MailMime");
            // Probe that the counter is live: a direct runtime throw is seen.
            try { Convert.FromBase64String("@@@"); } catch (FormatException) { }
            Equal(1, observed, "First-chance probe did not observe a FormatException");
        }
        finally { AppDomain.CurrentDomain.FirstChanceException -= counter; }
        return Task.CompletedTask;
    }

    private sealed class ProgressLog : IProgress<ReaderProgress>
    {
        internal readonly List<ReaderProgress> Values = new List<ReaderProgress>();
        internal Action<ReaderProgress> OnReport;
        public void Report(ReaderProgress value) { Values.Add(value); OnReport?.Invoke(value); }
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

        var retry = await MessageDocument.CreateAsync(CancellationToken.None, new ProgressLog());
        string retryFolder = Path.GetDirectoryName(retry.RawPath);
        try
        {
            StorageFolder.BeforeDeleteAsync = target =>
            {
                if (target.Path == retryFolder) throw new IOException("Simulated locked reader folder");
                return Task.CompletedTask;
            };
            await Throws<IOException>(() => retry.DeleteAsync());
            Assert(Directory.Exists(retryFolder), "Failed deletion unexpectedly removed the reader folder");
            StorageFolder.BeforeDeleteAsync = null;
            await retry.DeleteAsync();
            Assert(!Directory.Exists(retryFolder), "Retryable document deletion did not remove the folder");
            await retry.DeleteAsync();
        }
        finally
        {
            StorageFolder.BeforeDeleteAsync = null;
            if (Directory.Exists(retryFolder)) await retry.DeleteAsync();
        }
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
    private static string PreviewPage(int uid) => Open(1) + "* SEARCH " + uid + "\r\nA3 OK search\r\n" +
        Fetch(Part("preview"), uid) + "A4 OK fetched\r\n";
    private static string PreviewPage(IEnumerable<int> search, IEnumerable<int> fetch, int count)
    {
        string body = Part("preview");
        return Open(count) + "* SEARCH " + string.Join(" ", search) + "\r\nA3 OK search\r\n" +
            string.Concat(fetch.Select(uid => Fetch(body, uid))) + "A4 OK fetched\r\n";
    }
    private static string SentPreviewPage(IEnumerable<int> search, IEnumerable<int> fetch, int count)
    {
        string body = Part("preview");
        return "* OK ready\r\nA1 OK login\r\n* LIST (\\Sent) \"/\" \"[Gmail]/Sent\"\r\nA2 OK list\r\n" +
            "* " + count + " EXISTS\r\n* OK [UIDVALIDITY 7]\r\nA3 OK selected\r\n" +
            "* SEARCH " + string.Join(" ", search) + "\r\nA4 OK search\r\n" +
            string.Concat(fetch.Select(uid => Fetch(body, uid))) + "A5 OK fetched\r\n";
    }
    private static string Fetch(string body, int uid = 9, int size = -1, int origin = 0) => "* 1 FETCH (UID " + uid + " FLAGS () RFC822.SIZE " + (size < 0 ? body.Length : size) + " BODY[]<" + origin + "> {" + body.Length + "}\r\n" + body + ")\r\n";
    private static string SyncHeader(string from, string subject, string date = "Wed, 16 Dec 2026 10:00:00 +0000", string messageId = "<id@example.com>") =>
        "From: " + from + "\r\nSubject: " + subject + "\r\nDate: " + date + "\r\nMessage-ID: " + messageId + "\r\n\r\n";
    private static string HeaderFetch(string headers, int uid = 9) => "* 1 FETCH (UID " + uid + " FLAGS () BODY[HEADER.FIELDS (FROM SUBJECT DATE MESSAGE-ID)] {" + headers.Length + "}\r\n" + headers + ")\r\n";
    // One bounded STATUS INBOX response. Open() already used A1/A2, so STATUS
    // is A3; a following SEARCH is A4 and its FETCH is A5.
    private static string StatusLine(int unseen, long uidNext, int validity = 7) =>
        "* STATUS \"INBOX\" (MESSAGES 10 UNSEEN " + unseen + " UIDNEXT " + uidNext + " UIDVALIDITY " + validity + ")\r\nA3 OK status\r\n";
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

        // A valid SEARCH response beyond the old 1 MiB line cap still yields
        // only the requested newest page, including UIDs split across reads.
        var largeSearch = new StringBuilder("* SEARCH");
        for (int uid = 1; uid <= 200000; uid++) largeSearch.Append(' ').Append(uid);
        Assert(largeSearch.Length > 1048576, "Large SEARCH fixture did not cross the old line limit");
        largeSearch.Append("\r\nA3 OK search\r\n");
        Reply(Open(200000) + largeSearch + Fetch(body, 199999) + Fetch(body, 200000) + "A4 OK fetch\r\n");
        using (var imap = new GmailImap())
        {
            var emails = await imap.FetchAsync(Account, "INBOX", 2, "social");
            Equal(2, emails.Length, "Large SEARCH preview count");
            Equal("INBOX:7:200000", emails[0].Id, "Large SEARCH newest UID");
            Equal("INBOX:7:199999", emails[1].Id, "Large SEARCH second UID");
        }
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
    private static async Task SpamCases()
    {
        string prefix = "* OK ready\r\nA1 OK login\r\n* CAPABILITY IMAP4rev1{0}\r\nA2 OK capability\r\n* LIST (\\Junk) \"/\" \"[Gmail]/Spam\"\r\nA3 OK list\r\n* OK [UIDVALIDITY 7]\r\nA4 OK selected\r\n";
        foreach (bool move in new[] { true, false })
        {
            Reply(string.Format(prefix, move ? " MOVE" : "") + "A5 OK moved\r\n");
            using (var imap = new GmailImap()) await imap.SpamAsync(Account, "INBOX:7:9");
            Assert(StreamSocket.Connections.Last().Written.Contains(move
                ? "UID MOVE 9 \"[Gmail]/Spam\"" : "UID STORE 9 +X-GM-LABELS (\"[Gmail]/Spam\")"), "Spam command incorrect");
        }
        Reply(string.Format(prefix, " MOVE"));
        using (var imap = new GmailImap()) await Throws<IOException>(() => imap.SpamAsync(Account, "INBOX:8:9"));
        Assert(!StreamSocket.Connections.Last().Written.Contains("UID MOVE"), "Stale UIDVALIDITY moved mail");
        Reply("* OK ready\r\nA1 OK login\r\n* LIST (\\Junk) \"/\" \"[Gmail]/Spam\"\r\nA2 OK list\r\n* 0 EXISTS\r\n* OK [UIDVALIDITY 7]\r\nA3 OK examined\r\n");
        using (var imap = new GmailImap()) Equal(0, (await imap.FetchAsync(Account, "SPAM", 25)).Length, "Spam folder lookup");
    }

    private static async Task ReplyCases()
    {
        var request = ReplyRequest.Create(new Email { Id = "INBOX:7:9", From = "Name <sender@example.com>", Subject = "Hello" }, Account.Key);
        Equal("sender@example.com", request.To, "Reply recipient");
        Equal("Re: Hello", request.Subject, "Reply subject");
        var same = ReplyRequest.Create(new Email { Id = "INBOX:7:9", From = request.To, Subject = "RE: Hello" }, Account.Key);
        Equal("RE: Hello", same.Subject, "Duplicate reply prefix");
        Equal(request.DraftFileName, same.DraftFileName, "Reply draft unstable");
        Assert(ReplyRequest.Create(new Email { From = "sender@example.com\r\nBcc: other@example.com" }, Account.Key) == null, "Unsafe reply header accepted");
        var other = ReplyRequest.Create(new Email { Id = "INBOX:7:9", From = request.To }, "other@example.com");
        Assert(request.DraftFileName != other.DraftFileName, "Reply drafts cross accounts");
        await SignIn();
        var vm = new ComposeEmailViewModel { To = request.To, Subject = request.Subject, Body = "Reply", IsReady = true };
        await AuthService.SignOutAsync();
        Assert(!await vm.SendAsync(), "Old composer sent after account changed");
        await ResetAccounts();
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

        // Cross the SMTP bounded-encoding chunk boundary as well as several
        // Base64 line boundaries; verify that the streamed payload is byte-exact.
        byte[] attachmentBytes = Enumerable.Range(0, 60000).Select(i => (byte)(i % 251)).ToArray();
        Reply("220 ready\r\n250 hello\r\n235 accepted\r\n250 from\r\n250 to\r\n354 data\r\n250 queued\r\n");
        await GmailSmtp.SendAsync(Account, "a@example.com", "with file", "body",
            new[] { new OutgoingAttachment("тест.bin", "application/octet-stream", attachmentBytes) });
        string multipart = StreamSocket.Connections.Last().Written;
        Assert(multipart.Contains("Content-Type: multipart/mixed; boundary=") &&
            multipart.Contains("Content-Disposition: attachment; filename=") &&
            multipart.Contains("filename*0*=utf-8''%D1%82%D0%B5%D1%81%D1%82.bin") &&
            multipart.Contains("name*0*=utf-8''%D1%82%D0%B5%D1%81%D1%82.bin") &&
            multipart.Contains("application/octet-stream"), "Attachment multipart or RFC 2231 filename headers missing");
        Assert(!multipart.Contains("filename=\"=?UTF-8?B?"),
            "RFC 2047 encoded-word was incorrectly used in a MIME filename parameter");
        int attachmentHeader = multipart.IndexOf("Content-Disposition: attachment;", StringComparison.Ordinal);
        int attachmentStart = multipart.IndexOf("\r\n\r\n", attachmentHeader, StringComparison.Ordinal) + 4;
        int attachmentEnd = multipart.IndexOf("\r\n--gmail-mobile-", attachmentStart, StringComparison.Ordinal);
        Assert(attachmentHeader >= 0 && attachmentStart > 3 && attachmentEnd > attachmentStart,
            "Attachment MIME part boundaries missing");
        string attachmentBase64 = multipart.Substring(attachmentStart, attachmentEnd - attachmentStart);
        Assert(attachmentBase64.Split(new[] { "\r\n" }, StringSplitOptions.None).All(line => line.Length <= 76),
            "Attachment Base64 line too long");
        Assert(Convert.FromBase64String(attachmentBase64).SequenceEqual(attachmentBytes),
            "Attachment bytes changed during MIME serialization");
        Assert(Regex.IsMatch(multipart, @"\r\n--gmail-mobile-[0-9a-f]+--\r\n\.\r\n$"),
            "Multipart closing boundary or DATA terminator missing");

        await Throws<ArgumentException>(() => GmailSmtp.SendAsync(Account, "bad\r\nRCPT TO:<x@example.com>", "subject", "body"));

        Reply("220 ready\r\n250 hello\r\n235 accepted\r\n250 from\r\n250 to\r\n354 data\r\n550 refused\r\n");
        await Throws<SmtpResponseException>(() => GmailSmtp.SendAsync(Account, "a@example.com", "subject", "body"));
        Reply("220 ready\r\n250 hello\r\n235 accepted\r\n250 from\r\n250 to\r\n354 data\r\n");
        await Throws<SmtpDeliveryUnknownException>(() => GmailSmtp.SendAsync(Account, "a@example.com", "subject", "body"));
        Assert(StreamSocket.Connections.Last().CurrentWritten.EndsWith("\r\n.\r\n", StringComparison.Ordinal),
            "Lost-ack fixture did not submit the final DATA terminator");
        Reply("220 ready\r\n250 hello\r\n235 accepted\r\n250 from\r\n250 to\r\n");
        try
        {
            await GmailSmtp.SendAsync(Account, "a@example.com", "subject", "body");
            throw new Exception("Pre-DATA EOF unexpectedly succeeded");
        }
        catch (SmtpDeliveryUnknownException)
        {
            throw new Exception("Failure before message submission was marked delivery-unknown");
        }
        catch (IOException) { }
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
    // Draft file names are per account: SHA-256 of the lower-cased address.
    private static string DraftName(string address)
    {
        using (var sha = System.Security.Cryptography.SHA256.Create())
        {
            byte[] bytes = Encoding.UTF8.GetBytes(address.ToLowerInvariant());
            return "draft-" + BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "") + ".json";
        }
    }
    private static async Task ResetAccounts()
    {
        PasswordVault.RemoveFailure = null;
        PasswordVault.RetrieveAllFailure = null;
        PasswordVault.RetrievePasswordFailure = null;
        PasswordVault.Entries.Clear();
        // Auth fixtures deliberately reuse a small set of exact secrets.
        // Tombstone behavior has dedicated tests; do not leak it between cases.
        AccountStore.ResetTombstonesForTests();
        await AuthService.SignOutAsync();
        AccountStore.ResetTombstonesForTests();
        await AuthService.InitializeAsync();
        Assert(!AuthService.IsAuthenticated && AccountStore.GetActiveAddress() == null, "Account state reset failed");
    }
    private static async Task MultiAccountVaultCases()
    {
        await ResetAccounts();
        var first = new MailAccount("first@example.com", "aaaaaaaaaaaaaaaa");
        var second = new MailAccount("second@example.com", "bbbbbbbbbbbbbbbb");
        var events = new List<AuthChangedEventArgs>();
        EventHandler<AuthChangedEventArgs> handler = (sender, args) => events.Add(args);
        AuthService.AuthChanged += handler;
        try
        {
            // A signed-out composer still needs a stable draft name.
            string signedOutDraft = AuthService.DraftFileName;
            Assert(signedOutDraft.StartsWith("draft-", StringComparison.Ordinal) &&
                signedOutDraft.EndsWith(".json", StringComparison.Ordinal), "Signed-out draft name is not a draft file: " + signedOutDraft);
            Equal(signedOutDraft, AuthService.DraftFileName, "Signed-out draft name is not stable");

            // 1) Sign-out with a refused vault removal must not restore the
            //    account that was just signed out.
            PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", first.Address, first.Password));
            AccountStore.SetActiveAddress(first.Address);
            await AuthService.InitializeAsync();
            Assert(AuthService.IsAuthenticated && AuthService.Current.Key == first.Key, "Single saved account not restored");
            Equal(DraftName(first.Address), AuthService.DraftFileName, "Authenticated draft name changed");
            Assert(AuthService.DraftFileName != signedOutDraft, "Signed-out draft name collides with an account");
            events.Clear(); // ignore the restore event above

            PasswordVault.RemoveFailure = entry => AccountStore.IsSameAccount(entry.UserName, first.Address);
            await AuthService.SignOutAsync();
            Assert(!AuthService.IsAuthenticated, "Failed removal left the signed-out account active");
            Assert(AccountStore.GetActiveAddress() == null, "Failed removal kept the active-address preference");
            Equal(1, events.Count, "Sign-out events after a failed removal");
            Assert(events[0].CurrentAddress == null, "Sign-out event reported the account that could not be removed");
            PasswordVault.RemoveFailure = null;
            Assert(PasswordVault.Entries.Any(entry => AccountStore.IsSameAccount(entry.UserName, first.Address) &&
                entry.Password == first.Password), "A failed removal still deleted the credential");

            // 2) Active rejection with a fallback account: the rejected
            //    credential survives in the vault but must not be reselected.
            await ResetAccounts();
            PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", first.Address, first.Password));
            PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", second.Address, second.Password));
            AccountStore.SetActiveAddress(first.Address);
            await AuthService.InitializeAsync();
            Assert(AuthService.Current.Key == first.Key, "Active account not restored before rejection");
            events.Clear();

            PasswordVault.RemoveFailure = entry => AccountStore.IsSameAccount(entry.UserName, first.Address);
            AuthService.Reject(AuthService.Current);
            Assert(AuthService.IsAuthenticated && AuthService.Current.Key == second.Key, "Rejection reselected the rejected account");
            Equal(second.Address, events.Single().CurrentAddress, "Rejection event reported the wrong fallback account");
            Assert(AccountStore.IsSameAccount(AccountStore.GetActiveAddress(), second.Address), "Fallback did not persist the active account");
            PasswordVault.RemoveFailure = null;
            Assert(PasswordVault.Entries.Count(entry => AccountStore.IsSameAccount(entry.UserName, first.Address)) == 1,
                "Failed rejection removal lost the credential");
            Assert(PasswordVault.Entries.Any(entry => AccountStore.IsSameAccount(entry.UserName, second.Address)),
                "Failed rejection removal touched another saved account");

            // 3) A refused removal of an inactive account reports failure and
            //    leaves Current and the active-address preference untouched.
            events.Clear();
            PasswordVault.RemoveFailure = entry => AccountStore.IsSameAccount(entry.UserName, first.Address);
            Assert(!await AuthService.RemoveSavedAccountAsync(first.Address), "Failed removal of an inactive account reported success");
            Assert(AuthService.Current.Key == second.Key, "Failed inactive removal changed the current account");
            Equal(0, events.Count, "Failed inactive removal raised AuthChanged");
            Assert(AccountStore.IsSameAccount(AccountStore.GetActiveAddress(), second.Address), "Failed inactive removal changed the active address");
            PasswordVault.RemoveFailure = null;
            Assert(PasswordVault.Entries.Any(entry => AccountStore.IsSameAccount(entry.UserName, first.Address)),
                "Failed inactive removal deleted the credential");

            // 4) A stale secret must not delete a credential refreshed by a
            //    later sign-in, for the active or an inactive account.
            events.Clear();
            AuthService.Reject(new MailAccount(second.Address, "stale-secret-value"));
            AuthService.Reject(new MailAccount(first.Address, "stale-secret-value"));
            Assert(AuthService.IsAuthenticated && AuthService.Current.Key == second.Key, "Stale rejection signed out the current account");
            Equal(0, events.Count, "Stale rejection raised AuthChanged");
            Assert(PasswordVault.Entries.Any(entry => AccountStore.IsSameAccount(entry.UserName, second.Address) &&
                entry.Password == second.Password), "Stale rejection deleted the newer active credential");
            Assert(PasswordVault.Entries.Any(entry => AccountStore.IsSameAccount(entry.UserName, first.Address) &&
                entry.Password == first.Password), "Stale rejection deleted another account credential");

            // 5) Successful removal still falls back deterministically. The
            //    rejected credential above is tombstoned, so model a later
            //    successful re-authentication by giving that address a newer
            //    secret; only this newer credential is fallback-eligible.
            for (int i = PasswordVault.Entries.Count - 1; i >= 0; i--)
                if (AccountStore.IsSameAccount(PasswordVault.Entries[i].UserName, first.Address))
                    PasswordVault.Entries.RemoveAt(i);
            PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP",
                first.Address, "dddddddddddddddd"));
            events.Clear();
            Assert(await AuthService.RemoveSavedAccountAsync(second.Address), "Removal of the active account failed");
            Assert(AuthService.IsAuthenticated && AuthService.Current.Key == first.Key, "Successful removal did not fall back");
            Equal(first.Address, events.Single().CurrentAddress, "Successful removal event reported the wrong account");
            Assert(AccountStore.IsSameAccount(AccountStore.GetActiveAddress(), first.Address), "Successful removal did not persist the fallback");
            Assert(!PasswordVault.Entries.Any(entry => AccountStore.IsSameAccount(entry.UserName, second.Address)),
                "Successful removal kept the credential");

            // 6) Removing the last saved account signs out and drops the
            //    active-address preference.
            events.Clear();
            Assert(await AuthService.RemoveSavedAccountAsync(first.Address), "Removal of the last account failed");
            Assert(!AuthService.IsAuthenticated && AccountStore.GetActiveAddress() == null, "Removing the last account did not sign out");
            Equal(1, events.Count, "Last-account removal events");
            Assert(events[0].CurrentAddress == null, "Last-account removal event reported an account");
            Equal(0, PasswordVault.Entries.Count, "Last-account removal kept credentials");
        }
        finally
        {
            AuthService.AuthChanged -= handler;
            PasswordVault.RemoveFailure = null;
            await ResetAccounts();
        }
    }
    private static async Task VaultReadFailureCases()
    {
        await ResetAccounts();
        var first = new MailAccount("first@example.com", "aaaaaaaaaaaaaaaa");
        var second = new MailAccount("second@example.com", "bbbbbbbbbbbbbbbb");
        PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", first.Address, first.Password));
        PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", second.Address, second.Password));
        AccountStore.SetActiveAddress(first.Address);
        await AuthService.InitializeAsync();
        var events = new List<AuthChangedEventArgs>();
        EventHandler<AuthChangedEventArgs> handler = (sender, args) => events.Add(args);
        AuthService.AuthChanged += handler;
        MainPageViewModel vm = null;
        try
        {
            Reply(PreviewPage(11));
            vm = new MainPageViewModel();
            vm.Activate();
            await WaitForIdle(vm);
            Equal(first.Key, vm.SelectedAccount.Key, "Fixture did not select the first account");
            var pickerCollection = vm.SavedAccounts;
            int pickerCount = vm.SavedAccounts.Count;

            // 1) An authoritative vault read failure (any HRESULT other than
            //    the empty locker) must retain the picker names, the
            //    selection, Current and the fallback snapshot.
            PasswordVault.RetrieveAllFailure = () => new IOException("simulated vault outage");
            vm.Activate(); // RefreshSavedAccounts runs against the failing vault.
            await WaitForIdle(vm);
            Equal(pickerCount, vm.SavedAccounts.Count, "A transient vault read failure erased picker names");
            Assert(ReferenceEquals(pickerCollection, vm.SavedAccounts),
                "A transient vault read failure replaced the picker collection");
            Equal(first.Key, vm.SelectedAccount.Key, "A transient vault read failure moved the picker selection");
            Equal(first.Key, AuthService.Current.Key, "A transient vault read failure changed Current");
            Equal(2, AuthService.SavedAccounts.Count, "A transient vault read failure emptied the saved snapshot");
            Equal(first.Address, vm.AccountSubtitle, "A transient vault read failure changed the subtitle");

            // 2) Switching during the outage refuses without changing Current
            //    and sets a surfaced error; the target is not reported lost.
            events.Clear();
            Assert(!await AuthService.SwitchAccountAsync(second.Address), "A vault read failure must refuse the switch");
            Assert(!string.IsNullOrEmpty(AuthService.LastError), "A vault read failure must set LastError");
            Assert(AuthService.Current.Key == first.Key, "A refused switch changed Current");
            Equal(0, events.Count, "A refused switch raised AuthChanged");
            string readFailureError = AuthService.LastError;

            // 3) The view model surfaces the refused switch instead of
            //    silently discarding the selection, then reverts it to the
            //    active account.
            vm.SelectedAccount = vm.SavedAccounts[1];
            await WaitForIdle(vm);
            Assert(!string.IsNullOrEmpty(vm.LastError), "The view model discarded a refused switch");
            Assert(AuthService.Current.Key == first.Key, "A refused picker switch changed the active account");
            Equal(first.Key, vm.SelectedAccount.Key, "A refused picker switch left the selection moved");
            Equal(pickerCount, vm.SavedAccounts.Count, "A refused picker switch changed the picker list");

            // 4) A genuinely unknown address stays distinct from a vault read
            //    failure now that the read succeeds again.
            PasswordVault.RetrieveAllFailure = null;
            Assert(!await AuthService.SwitchAccountAsync("unknown@example.com"), "An unknown address must refuse the switch");
            Assert(!string.IsNullOrEmpty(AuthService.LastError), "An unknown address must set LastError");
            Assert(AuthService.LastError != readFailureError,
                "An unknown target and a vault read failure must surface differently");
            Assert(AuthService.Current.Key == first.Key, "An unknown-address switch changed Current");

            // 5) Once the read recovers, the same switch succeeds.
            events.Clear();
            Reply(PreviewPage(22));
            Assert(await AuthService.SwitchAccountAsync(second.Address), "A later successful read did not allow the switch");
            Assert(AuthService.Current.Key == second.Key, "The retried switch did not activate the target");
            Equal(1, events.Count, "The retried switch raised the wrong number of AuthChanged events");
            await WaitForIdle(vm);
            Equal(second.Key, vm.SelectedAccount.Key, "The picker did not follow the retried switch");
            Equal("INBOX:7:22", vm.Emails.Single().Id, "The retried switch did not load the target rows");
        }
        finally
        {
            vm?.Deactivate();
            AuthService.AuthChanged -= handler;
            await ResetAccounts();
        }
    }
    private static async Task VaultSecretReadFailureCases()
    {
        await ResetAccounts();
        var first = new MailAccount("first@example.com", "aaaaaaaaaaaaaaaa");
        var second = new MailAccount("second@example.com", "bbbbbbbbbbbbbbbb");
        PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", first.Address, first.Password));
        PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", second.Address, second.Password));
        // Only the second credential's secret cannot be retrieved; its name
        // must stay readable for the picker.
        PasswordVault.RetrievePasswordFailure = entry => AccountStore.IsSameAccount(entry.UserName, second.Address);
        AccountStore.SetActiveAddress(first.Address);
        await AuthService.InitializeAsync();
        MainPageViewModel vm = null;
        try
        {
            // The unreadable secret must not erase the account name or be
            // used for sign-in; the readable account restores instead.
            Equal(2, AuthService.SavedAccounts.Count, "A secret-read failure erased the account name");
            Assert(AuthService.SavedAccounts.Any(summary => summary.Key == second.Key),
                "The secret-unreadable account is missing from the picker");
            Assert(AuthService.Current.Key == first.Key, "An unreadable secret was used for sign-in");

            Reply(PreviewPage(11));
            vm = new MainPageViewModel();
            vm.Activate();
            await WaitForIdle(vm);
            Equal(first.Key, vm.SelectedAccount.Key, "The picker selection ignored the unreadable secret");
            Equal(2, vm.SavedAccounts.Count, "The picker lost an account with an unreadable secret");

            // A healthy read reports a genuinely unknown address distinctly.
            Assert(!await AuthService.SwitchAccountAsync("unknown@example.com"), "An unknown address must refuse the switch");
            string unknownError = AuthService.LastError;
            Assert(!string.IsNullOrEmpty(unknownError), "An unknown address must set LastError");

            // The named-but-unreadable account refuses the switch with a
            // different surfaced error, leaving Current untouched.
            Assert(!await AuthService.SwitchAccountAsync(second.Address), "An unreadable secret must refuse the switch");
            Assert(!string.IsNullOrEmpty(AuthService.LastError) && AuthService.LastError != unknownError,
                "An unreadable secret must surface differently from an unknown address");
            Assert(AuthService.Current.Key == first.Key, "A refused secret switch changed Current");
            Equal(2, vm.SavedAccounts.Count, "A refused secret switch changed the picker list");
            Equal(first.Key, vm.SelectedAccount.Key, "A refused secret switch moved the selection");

            // The secret-unreadable credential stays out of IMAP enumeration.
            var accounts = AuthService.GetAllAccounts();
            Assert(accounts.Any(account => account.Key == first.Key), "Sync enumeration lost the readable account");
            Assert(accounts.All(account => account.Key != second.Key),
                "A credential with an unreadable secret was enumerated for IMAP");

            // Recovery: once the secret reads again, the same switch succeeds.
            PasswordVault.RetrievePasswordFailure = null;
            Reply(PreviewPage(22));
            Assert(await AuthService.SwitchAccountAsync(second.Address), "A later successful secret read did not allow the switch");
            Assert(AuthService.Current.Key == second.Key, "The retried switch did not activate the target");
            await WaitForIdle(vm);
            Equal(second.Key, vm.SelectedAccount.Key, "The picker did not follow the retried switch");
            Equal("INBOX:7:22", vm.Emails.Single().Id, "The retried switch did not load the target rows");
        }
        finally
        {
            vm?.Deactivate();
            PasswordVault.RetrievePasswordFailure = null;
            await ResetAccounts();
        }
    }
    private static async Task VaultEmptyReadCases()
    {
        await ResetAccounts();
        var first = new MailAccount("first@example.com", "aaaaaaaaaaaaaaaa");
        var second = new MailAccount("second@example.com", "bbbbbbbbbbbbbbbb");
        PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", first.Address, first.Password));
        PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", second.Address, second.Password));
        AccountStore.SetActiveAddress(first.Address);
        await AuthService.InitializeAsync();
        Assert(AuthService.IsAuthenticated && AuthService.Current.Key == first.Key,
            "Fixture did not restore the first account");
        try
        {
            // 1) A successful read of an emptied locker clears the retained
            //    snapshot: the picker empties and nothing keeps claiming saves.
            PasswordVault.Entries.Clear();
            Equal(0, AuthService.SavedAccounts.Count, "A successful empty read must clear the retained snapshot");

            // 2) A later successful read with credentials repopulates it.
            PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", first.Address, first.Password));
            PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", second.Address, second.Password));
            Equal(2, AuthService.SavedAccounts.Count, "A later successful read did not repopulate the saved snapshot");

            // 3) A transient read failure refuses an account removal without
            //    changing state; the retry once the read recovers succeeds.
            PasswordVault.RetrieveAllFailure = () => new IOException("simulated vault outage");
            Assert(!await AuthService.RemoveSavedAccountAsync(second.Address),
                "A vault read failure must refuse the removal");
            Assert(AuthService.Current.Key == first.Key, "A refused removal changed the active account");
            PasswordVault.RetrieveAllFailure = null;
            Assert(await AuthService.RemoveSavedAccountAsync(second.Address),
                "A removal retry after the read recovered failed");
            Assert(AuthService.IsAuthenticated && AuthService.Current.Key == first.Key,
                "Removing an inactive account changed the active account");

            // 4) Last-account cleanup stays correct: removing the last
            //    remaining account signs out, drops the active-address
            //    preference and clears the locker and snapshot.
            Assert(await AuthService.RemoveSavedAccountAsync(first.Address), "Removing the last account failed");
            Assert(!AuthService.IsAuthenticated && AccountStore.GetActiveAddress() == null,
                "Removing the last account did not sign out");
            Equal(0, AuthService.SavedAccounts.Count, "The last-account removal left a stale snapshot");
            Equal(0, PasswordVault.Entries.Count, "The last-account removal kept credentials");
            Equal(0, BackgroundTaskRegistration.AllTasks.Count, "The last-account cleanup left registrations");
        }
        finally
        {
            await ResetAccounts();
        }
    }
    private static async Task SignIn()
    {
        await AuthService.SignOutAsync();
        // Most mailbox fixtures sign back in with the same disposable secret;
        // dedicated tombstone tests cover its production rejection semantics.
        AccountStore.ResetTombstonesForTests();
        Reply(Open()); Assert(await AuthService.SignInAsync(), "Sign-in failed");
    }
    private static async Task CredentialTombstoneCases()
    {
        await ResetAccounts();
        BackgroundTaskRegistration.ResetForTests();
        BackgroundExecutionManager.ResetForTests();
        BackgroundSyncService.ResetForTests();
        var settings = MailUpdateSettings.Current;
        bool enabled = settings.BackgroundChecksEnabled;
        var first = new MailAccount("tombstone@example.com", "aaaaaaaaaaaaaaaa");
        var primary = new PasswordCredential(AccountStore.Resource, first.Address, first.Password);
        var legacy = new PasswordCredential(AccountStore.LegacyResource, first.Address, first.Password);
        try
        {
            // Substitute fidelity: same resource/user name is not sufficient
            // identity. Removing one supplied instance must preserve its twin,
            // and failure injection must apply only to the selected instance.
            var one = new PasswordCredential("fixture.resource", "duplicate@example.com", "one");
            var two = new PasswordCredential("fixture.resource", "duplicate@example.com", "two");
            var directVault = new PasswordVault();
            PasswordVault.Entries.Add(one);
            PasswordVault.Entries.Add(two);
            directVault.Remove(one);
            Assert(!PasswordVault.Entries.Contains(one) && PasswordVault.Entries.Contains(two),
                "PasswordVault.Remove deleted every same-name entry instead of one instance");
            PasswordVault.Entries.Remove(two);
            PasswordVault.Entries.Add(one);
            PasswordVault.Entries.Add(two);
            PasswordVault.RemoveFailure = entry => ReferenceEquals(entry, two);
            bool instanceFailed = false;
            try { directVault.Remove(two); }
            catch (UnauthorizedAccessException) { instanceFailed = true; }
            Assert(instanceFailed && PasswordVault.Entries.Contains(two),
                "Per-instance PasswordVault.Remove failure was not injected");
            directVault.Remove(one);
            Assert(PasswordVault.Entries.Contains(two) && !PasswordVault.Entries.Contains(one),
                "Per-instance failure changed the wrong credential instance");
            PasswordVault.RemoveFailure = null;
            PasswordVault.Entries.Remove(two);

            PasswordVault.Entries.Add(primary);
            AccountStore.SetActiveAddress(first.Address);
            await AuthService.InitializeAsync();
            Assert(AuthService.IsAuthenticated && AuthService.Current.Key == first.Key,
                "Tombstone fixture did not restore its account");
            settings.BackgroundChecksEnabled = true;
            var registered = await BackgroundSyncService.EnsureRegisteredAsync();
            Assert(registered.IsRegistered && MailTaskCount() == 1,
                "Tombstone fixture did not register background sync");

            // Keep both primary and legacy duplicates in the locker. The read's
            // legacy dedup and the authoritative removal both fail per instance,
            // so the post-deletion verification must refuse success.
            PasswordVault.Entries.Add(legacy);
            PasswordVault.RemoveFailure = entry =>
                ReferenceEquals(entry, primary) || ReferenceEquals(entry, legacy);
            Assert(!await AuthService.RemoveSavedAccountAsync(first.Address),
                "Removal reported success while duplicate credentials remained");
            Equal(2, PasswordVault.Entries.Count(entry =>
                AccountStore.IsSameAccount(entry.UserName, first.Address)),
                "Failed duplicate removal unexpectedly deleted a credential");
            Assert(AuthService.Current.Key == first.Key,
                "Failed removal changed Current before a fallback was possible");
            Assert(AccountStore.IsTombstoned(first.Address, first.Password),
                "Failed removal did not persist an exact-credential tombstone");
            Equal(0, AuthService.SavedAccounts.Count,
                "Tombstoned credential remained in the account picker");
            Equal(0, AuthService.GetAllAccounts().Count,
                "Tombstoned credential remained in background account enumeration");
            Equal(0, AuthService.EffectiveSavedAccountCount,
                "Raw vault entries were counted instead of effective accounts");

            int connections = StreamSocket.Connections.Count;
            var sync = await MailSyncService.RequestAsync(MailSyncTrigger.Background,
                MailSyncScope.AllAccounts, null, CancellationToken.None);
            Equal(0, sync.Results.Count, "All-account sync used a tombstoned credential");
            Equal(connections, StreamSocket.Connections.Count,
                "All-account sync used the network for a tombstoned credential");
            var disabled = await BackgroundSyncService.EnsureRegisteredAsync();
            Equal(BackgroundSyncRegistrationStatus.Disabled, disabled.Status,
                "Effective zero accounts did not disable background registration");
            Equal(0, BackgroundTaskRegistration.AllTasks.Count,
                "Effective zero accounts left a background registration");

            // An unreadable secret cannot prove that it is newer than the
            // tombstone, so the whole address stays hidden/disabled safely.
            PasswordVault.RetrievePasswordFailure = entry =>
                AccountStore.IsSameAccount(entry.UserName, first.Address);
            AccountStore.ReloadTombstonesForTests();
            Equal(0, AuthService.SavedAccounts.Count,
                "Unreadable tombstoned address reappeared in the picker");
            Equal(0, AuthService.GetAllAccounts().Count,
                "Unreadable tombstoned address was enumerated for sync");
            PasswordVault.RetrievePasswordFailure = null;
            Assert(AccountStore.IsTombstoned(first.Address, first.Password),
                "Persisted tombstone did not survive an in-memory reload");
            foreach (var pair in ApplicationData.Current.LocalSettings.Values)
                Assert(pair.Value == null || !pair.Value.ToString().Contains(first.Password),
                    "A raw password was persisted with tombstone state: " + pair.Key);

            // Simulate the next launch after the failed removal. Even with the
            // duplicate credentials still present, neither can be restored.
            await AuthService.SignOutAsync();
            Assert(!AuthService.IsAuthenticated && AccountStore.GetActiveAddress() == null,
                "Sign-out after failed removal did not settle last-account state");
            Equal(0, BackgroundTaskRegistration.AllTasks.Count,
                "Last-account cleanup left a registration");
            PasswordVault.RemoveFailure = null;
            AccountStore.ReloadTombstonesForTests();
            await AuthService.InitializeAsync();
            Assert(!AuthService.IsAuthenticated,
                "Failed-removal credential resurrected on the next initialization");
            Equal(0, AuthService.SavedAccounts.Count,
                "Failed-removal credential reappeared after initialization");

            // Explicit verification of the same tombstoned secret is still a
            // rejection. Only a different verified secret clears the marker.
            SignInDialog.NextAddress = first.Address;
            SignInDialog.NextSecret = first.Password;
            SignInDialog.NextResult = Windows.UI.Xaml.Controls.ContentDialogResult.Primary;
            Reply(Open());
            Assert(!await AuthService.SignInAsync(),
                "Explicit sign-in reactivated the same tombstoned secret");
            Assert(!AuthService.IsAuthenticated &&
                AccountStore.IsTombstoned(first.Address, first.Password),
                "Rejected same-secret sign-in cleared the tombstone");
            SignInDialog.NextSecret = "dddddddddddddddd";
            Reply(Open());
            Assert(await AuthService.SignInAsync(),
                "Verified new-secret re-authentication failed");
            Assert(AuthService.Current.Key == first.Key &&
                AuthService.Current.Password == "dddddddddddddddd",
                "New-secret re-authentication did not activate the new credential");
            Assert(!AccountStore.IsTombstoned(first.Address, first.Password),
                "Successful new-secret re-authentication kept the old tombstone");
            Equal(1, AuthService.SavedAccounts.Count,
                "Re-authenticated account missing from the picker");
            Assert(AuthService.GetAllAccounts().Single().Password == "dddddddddddddddd",
                "Background enumeration kept the rejected secret");
        }
        finally
        {
            PasswordVault.RemoveFailure = null;
            PasswordVault.RetrievePasswordFailure = null;
            SignInDialog.NextAddress = "me@example.com";
            SignInDialog.NextSecret = Account.Password;
            SignInDialog.NextResult = Windows.UI.Xaml.Controls.ContentDialogResult.Primary;
            settings.BackgroundChecksEnabled = enabled;
            BackgroundSyncService.ResetForTests();
            BackgroundTaskRegistration.ResetForTests();
            BackgroundExecutionManager.ResetForTests();
            await ResetAccounts();
        }
    }

    private static async Task SignOutDurabilityCases()
    {
        await ResetAccounts();
        try
        {
            PasswordVault.Entries.Add(new PasswordCredential(AccountStore.Resource,
                Account.Address, Account.Password));
            AccountStore.SetActiveAddress(Account.Address);
            await AuthService.InitializeAsync();
            Assert(AuthService.IsAuthenticated, "Sign-out durability fixture did not restore");

            PasswordVault.RemoveFailure = entry => AccountStore.IsSameAccount(entry.UserName, Account.Address);
            await AuthService.SignOutAsync();
            Assert(!AuthService.IsAuthenticated, "Durable sign-out left the account active");
            Assert(AccountStore.IsTombstoned(Account.Address, Account.Password),
                "Failed vault deletion was not blocked by a sign-out marker");
            Assert(!AccountStore.IsRejectedTombstoned(Account.Address, Account.Password),
                "Ordinary sign-out incorrectly became a sticky rejection");
            AccountStore.ReloadTombstonesForTests();
            await AuthService.InitializeAsync();
            Assert(!AuthService.IsAuthenticated,
                "Remaining credential was automatically restored after sign-out");

            PasswordVault.RemoveFailure = null;
            Reply(Open());
            Assert(await AuthService.SignInAsync(),
                "Explicitly verified same-secret sign-in failed after ordinary sign-out");
            Assert(AuthService.IsAuthenticated && !AccountStore.IsTombstoned(Account.Address, Account.Password),
                "Successful sign-in did not clear the reversible marker");

            // If neither vault deletion nor marker persistence can succeed, the
            // operation must remain visibly incomplete instead of signing out now
            // and resurrecting the credential in the next process.
            PasswordVault.RemoveFailure = entry => AccountStore.IsSameAccount(entry.UserName, Account.Address);
            ApplicationDataContainer.FailWrites = true;
            Assert(!await AuthService.SignOutAsync(), "Undurable sign-out returned success");
            Assert(AuthService.IsAuthenticated && AuthService.LastError == AppStrings.Current.CredentialStoreUnavailable,
                "Undurable sign-out was reported as complete");
            ApplicationDataContainer.FailWrites = false;
            PasswordVault.RemoveFailure = null;

            // A failed initial marker read is an unavailable credential store,
            // never an empty marker set that permits automatic restoration.
            await AuthService.SignOutAsync();
            PasswordVault.Entries.Add(new PasswordCredential(AccountStore.Resource,
                Account.Address, Account.Password));
            Assert(AccountStore.AddSignOutTombstone(Account.Address, Account.Password),
                "Could not create marker-read failure fixture");
            ApplicationDataContainer.FailReads = true;
            AccountStore.ReloadTombstonesForTests();
            await AuthService.InitializeAsync();
            Assert(!AuthService.IsAuthenticated && AuthService.CredentialStoreUnavailable,
                "Failed tombstone read was treated as an empty marker set");
        }
        finally
        {
            ApplicationDataContainer.FailReads = false;
            ApplicationDataContainer.FailWrites = false;
            PasswordVault.RemoveFailure = null;
            await ResetAccounts();
        }
    }

    private static async Task SendAccountBindingCases()
    {
        await ResetAccounts();
        var first = new MailAccount("send-a@example.com", "aaaaaaaaaaaaaaaa");
        var second = new MailAccount("send-b@example.com", "bbbbbbbbbbbbbbbb");
        StreamSocket.ConnectedAsync = null;
        try
        {
            PasswordVault.Entries.Add(new PasswordCredential(AccountStore.Resource, first.Address, first.Password));
            PasswordVault.Entries.Add(new PasswordCredential(AccountStore.Resource, second.Address, second.Password));
            AccountStore.SetActiveAddress(first.Address);
            await AuthService.InitializeAsync();
            long revision = EmailService.Revision;
            bool switched = false;
            StreamSocket.ConnectedAsync = async socket =>
            {
                if (switched) return;
                switched = true;
                Assert(await AuthService.SwitchAccountAsync(second.Address),
                    "Could not switch account during SMTP connection");
            };
            Reply("220 ready\r\n250 hello\r\n235 accepted\r\n250 from\r\n250 to\r\n354 data\r\n250 queued\r\n");
            Assert(await EmailService.SendEmailAsync("recipient@example.com", "bound", "body"),
                "Captured-account SMTP send failed");
            string written = StreamSocket.Connections.Last().Written;
            Assert(switched && written.Contains("MAIL FROM:<" + first.Address + ">") &&
                written.Contains("From: " + first.Address) && !written.Contains(second.Address),
                "In-flight account switch redirected the SMTP sender");
            string auth = Regex.Match(written, @"AUTH PLAIN ([A-Za-z0-9+/=]+)").Groups[1].Value;
            Equal("\0" + first.Address + "\0" + first.Password,
                Encoding.UTF8.GetString(Convert.FromBase64String(auth)), "SMTP AUTH account changed");
            Equal(revision, EmailService.Revision,
                "Old-account send incremented the newly active account revision");
            string source = File.ReadAllText(Path.Combine(Root(), "src/UwpApp/Services/EmailService.cs"));
            Assert(MethodBody(source, "public static async Task<bool> SendEmailAsync(")
                .Contains("RunAsync(account,"), "Send did not pass its captured account to RunAsync");
        }
        finally
        {
            StreamSocket.ConnectedAsync = null;
            await ResetAccounts();
        }
    }

    private static async Task ColdVaultFailureCases()
    {
        await ResetAccounts();
        BackgroundSyncService.ResetForTests();
        var settings = MailUpdateSettings.Current;
        bool enabled = settings.BackgroundChecksEnabled;
        string language = AppStrings.Current.LanguageCode;
        MainPageViewModel vm = null;
        try
        {
            settings.BackgroundChecksEnabled = true;
            AppStrings.Current.SetLanguage("en");
            var savedTask = new BackgroundTaskBuilder { Name = BackgroundSyncService.TaskName };
            savedTask.SetTrigger(new TimeTrigger(15, false));
            var existingTimer = savedTask.Register();
            PasswordVault.RetrieveAllFailure = () => new IOException("simulated cold vault outage");
            await AuthService.InitializeAsync();
            Assert(!AuthService.IsAuthenticated && AuthService.CredentialStoreUnavailable,
                "Cold vault outage was treated as ordinary signed-out state");
            Equal(AppStrings.Current.CredentialStoreUnavailable, AuthService.LastError,
                "Cold vault outage did not expose the localized retryable error");

            vm = new MainPageViewModel();
            Equal(AppStrings.Current.CredentialStoreUnavailable, vm.EmptyStateTitle,
                "Empty state showed sign-in instead of the credential-store error");
            Equal(AppStrings.Current.ErrorHint, vm.EmptyStateMessage,
                "Credential-store empty state did not retain its retry hint");

            var unavailable = await BackgroundSyncService.EnsureRegisteredAsync();
            Assert(unavailable.Status == BackgroundSyncRegistrationStatus.Failed && !existingTimer.IsUnregistered,
                "A temporary vault error unregistered the timer");
            existingTimer.Unregister(true);
            int connections = StreamSocket.Connections.Count;
            var run = await BackgroundSyncService.RunBackgroundAsync(CancellationToken.None);
            Equal(BackgroundSyncRunStatus.ReadFailed, run.Status,
                "Background vault outage was reported as signed out or failed sync");
            Equal(BackgroundSyncRunStatus.ReadFailed, BackgroundSyncService.LastRun.Status,
                "Background ReadFailed status was not published");
            Equal(AppStrings.Current.CredentialStoreUnavailable, run.Message,
                "Background ReadFailed message was not localized and retryable");
            Equal(connections, StreamSocket.Connections.Count,
                "Background vault outage attempted network sync");

            PasswordVault.RetrieveAllFailure = null;
            PasswordVault.Entries.Add(new PasswordCredential(AccountStore.Resource,
                Account.Address, Account.Password));
            await AuthService.InitializeAsync();
            Assert(AuthService.IsAuthenticated && !AuthService.CredentialStoreUnavailable,
                "Successful vault recovery did not restore the account");
            Assert(AuthService.LastError == null,
                "Successful vault recovery kept the cold-store error");
            Assert(vm.EmptyStateTitle != AppStrings.Current.CredentialStoreUnavailable,
                "Recovered empty state kept the credential-store error");

            string english = AppStrings.Current.CredentialStoreUnavailable;
            AppStrings.Current.SetLanguage("ru");
            string russian = AppStrings.Current.CredentialStoreUnavailable;
            Assert(!string.IsNullOrWhiteSpace(russian) && russian != english,
                "Credential-store error is not localized in Russian");
        }
        finally
        {
            vm?.Deactivate();
            PasswordVault.RetrieveAllFailure = null;
            settings.BackgroundChecksEnabled = enabled;
            AppStrings.Current.SetLanguage(language);
            BackgroundSyncService.ResetForTests();
            await ResetAccounts();
        }
    }

    private static async Task MinimizedInboxCases()
    {
        await GoalEAccountAsync(Account.Address);
        Windows.UI.Core.CoreWindow.ResetForTests();
        var vm = new MainPageViewModel();
        int refreshes = 0;
        var changes = new InboxChangeDispatcher(key =>
        {
            refreshes++;
            vm.NotifyInboxChanged();
        }, null);
        changes.CaptureDispatcher(Windows.UI.Core.CoreWindow.GetForCurrentThread().Dispatcher);
        MailSyncService.SyncCompleted += changes.OnBackgroundSyncCompleted;
        try
        {
            Reply(PreviewPage(49));
            vm.Activate();
            await WaitForIdle(vm);
            Equal("INBOX:7:49", vm.Emails.Single().Id, "Initial Inbox");
            var selected = vm.SelectedCategory;
            changes.Pause();
            changes.Pause(); // EnteredBackground then Suspending
            for (int uid = 50; uid <= 51; uid++)
            {
                Reply(Open(1) + StatusLine(1, uid + 1) + "* SEARCH " + uid + "\r\nA4 OK search\r\n" +
                    HeaderFetch(SyncHeader("Sender", "Minimized " + uid), uid) + "A5 OK fetch\r\n");
                var run = await MailSyncService.RequestAsync(MailSyncTrigger.Background,
                    MailSyncScope.ActiveOnly, Account.Key, CancellationToken.None);
                Assert(run.ResultFor(Account.Key).HasNewArrivals, "Missing background arrival");
            }
            Equal(0, refreshes, "Background sync started a hidden mailbox load");
            Equal("INBOX:7:49", vm.Emails.Single().Id, "Hidden rows changed");
            Reply(PreviewPage(51));
            for (int i = 1; i < vm.Categories.Count; i++) Reply(PreviewPage(30 + i));
            changes.Resume(receivedMail =>
            {
                Assert(receivedMail, "Recent background mail was lost on resume");
                refreshes++;
                vm.RefreshOnReturn(receivedMail);
            });
            await WaitUntil(() => !vm.IsLoading && vm.Categories.All(c => c.Emails.Count > 0),
                "resume category reconciliation");
            Equal("INBOX:7:51", vm.Emails.Single().Id, "Fresh cache hid background arrivals");
            Assert(ReferenceEquals(selected, vm.SelectedCategory), "Resume switched categories");
            Equal(1, refreshes, "Multiple arrivals must coalesce into one refresh");
            changes.Pause();
            Reply(Open(1) + StatusLine(1, 52) + "* SEARCH\r\nA4 OK search\r\n");
            var unchanged = await MailSyncService.RequestAsync(MailSyncTrigger.Background,
                MailSyncScope.ActiveOnly, Account.Key, CancellationToken.None);
            Assert(unchanged.ResultFor(Account.Key).IsSuccess, "Unchanged background sync failed");
            int fallbacks = 0;
            changes.Resume(receivedMail => { if (!receivedMail) fallbacks++; });
            Equal(1, fallbacks, "An unchanged sync was treated as a new arrival");
            changes.Pause();
            changes.Notify(Account.Key);
            changes.InvalidateAccount();
            changes.Resume(receivedMail => { if (!receivedMail) fallbacks++; });
            Equal(2, fallbacks, "Account change replayed a stale refresh");
            Equal(1, refreshes, "Invalidated account event reached the Inbox");
        }
        finally
        {
            MailSyncService.SyncCompleted -= changes.OnBackgroundSyncCompleted;
            vm.Deactivate();
            Windows.UI.Core.CoreWindow.ResetForTests();
            await GoalEResetAsync();
        }
    }

    private static async Task ReopenInboxCases()
    {
        await GoalEAccountAsync(Account.Address);
        var vm = new MainPageViewModel();
        var changes = new InboxChangeDispatcher(key => vm.NotifyInboxChanged(), null);
        int followTop = 0;
        vm.NewestRowInsertedAtTop += category => followTop++;
        try
        {
            Reply(PreviewPage(49));
            vm.Activate();
            await WaitForIdle(vm);
            var category = vm.SelectedCategory;
            var rows = vm.Emails;
            category.ScrollAnchorId = rows.Single().Id;
            changes.Pause();
            // The background task saw the arrival, but this dispatcher did
            // not observe it. The next sync has no fresh UIDs to announce.
            Reply(ArrivalReply(50));
            var run = await MailSyncService.RequestAsync(MailSyncTrigger.Background,
                MailSyncScope.ActiveOnly, Account.Key, CancellationToken.None);
            Assert(run.ResultFor(Account.Key).HasNewArrivals, "Missing first arrival");
            Equal(50L, SyncStateStore.Load(Account.Key).HighWaterUid, "Background cursor did not advance");
            int before = StreamSocket.Connections.Count;
            Reply(PreviewPage(new[] { 49, 50 }, new[] { 49, 50 }, 2));
            changes.Resume(vm.RefreshOnReturn);
            changes.Resume(vm.RefreshOnReturn); // Both visibility and LeavingBackground fired.
            await WaitForIdle(vm);
            Equal(before + 1, StreamSocket.Connections.Count, "Expected one selected-category refresh");
            Equal("INBOX:7:50", rows.First().Id, "A fresh cached list hid an already-synced arrival");
            Assert(ReferenceEquals(category, vm.SelectedCategory) && ReferenceEquals(rows, vm.Emails),
                "Reopening changed category or replaced the list");
            Equal(1, followTop, "Old top row hid the new arrival");
            Assert(category.ScrollAnchorId == null, "Old first message stayed pinned");

            category.ScrollAnchorId = "INBOX:7:49";
            category.ScrollVerticalOffset = 120;
            changes.Pause();
            Reply(PreviewPage(new[] { 49, 50, 51 }, new[] { 49, 50, 51 }, 3));
            changes.Resume(vm.RefreshOnReturn);
            await WaitForIdle(vm);
            Equal("INBOX:7:51", rows.First().Id, "Scrolled mailbox missed new mail");
            Equal(1, followTop, "Refresh jumped a scrolled mailbox to the top");
            Equal("INBOX:7:49", category.ScrollAnchorId, "Scrolled mailbox lost its anchor");

            vm.Deactivate();
            changes.Pause();
            before = StreamSocket.Connections.Count;
            changes.Resume(vm.RefreshOnReturn);
            Equal(before, StreamSocket.Connections.Count, "Hidden mailbox started a network request");
            Reply(PreviewPage(52));
            vm.Activate();
            await WaitForIdle(vm);
            Equal("INBOX:7:52", rows.First().Id, "Returning from the reader skipped the pending refresh");

            // A pre-suspension connection never returns a greeting. A new
            // foreground check must not wait for the socket timeout.
            var stalled = GoalEScript("");
            var previous = vm.LoadEmailsAsync();
            await WaitUntil(() => stalled.ReadCallCount > 0, "pre-suspension request to start");
            changes.Pause();
            Reply(PreviewPage(53));
            changes.Resume(vm.RefreshOnReturn);
            await WaitUntil(() => previous.IsCompleted && !vm.IsLoading, "stalled query replacement");
            await previous;
            Equal("INBOX:7:53", rows.First().Id, "Stalled pre-suspension refresh held back new mail");
        }
        finally
        {
            vm.Deactivate();
            await GoalEResetAsync();
        }
    }

    private static async Task HiddenPageInboxCases()
    {
        string root = Path.Combine(Root(), "src/UwpApp");
        string app = File.ReadAllText(Path.Combine(root, "App.xaml.cs"));
        string notify = MethodBody(app, "private static void NotifyVisibleInbox(");
        Assert(notify.Contains("mainPage.NotifyInboxChanged()") &&
            notify.Contains("Views.MainPage.ActiveInstance") && notify.Contains("current.Key"),
            "Hidden inbox delivery must use the cached MainPage for the active account only");
        Assert(!notify.Contains("EmailDetailPage") && !notify.Contains("SettingsPage"),
            "Hidden inbox delivery touched the visible Reader/Settings page");
        Assert(MethodBody(app, "private static void ResumeInbox(").Contains("Views.MainPage.ActiveInstance"),
            "Resume must also reach the cached hidden mailbox");

        await SignIn();
        MainPageViewModel vm = null;
        try
        {
            Reply(PreviewPage(11));
            vm = new MainPageViewModel();
            vm.Activate();
            await WaitForIdle(vm);
            Equal("INBOX:7:11", vm.Emails.Single().Id, "Hidden-page fixture did not load");

            // Reader/Settings deactivates the cached mailbox. A live event at
            // this point must be recorded, not dispatched to those pages and
            // not deferred until the normal five-minute stale interval.
            vm.Deactivate();
            int before = StreamSocket.Connections.Count;
            for (int id = 12; id <= 16; id++) Reply(PreviewPage(id));
            vm.NotifyInboxChanged();
            vm.NotifyInboxChanged();
            vm.RefreshIfStale(); // inactive: deliberately a no-op
            Equal(before, StreamSocket.Connections.Count, "Hidden mailbox started network work");
            vm.Activate();
            await Until(() => vm.Categories[4].Emails.FirstOrDefault()?.Id == "INBOX:7:16");
            await WaitForIdle(vm);
            Equal(before + 5, StreamSocket.Connections.Count, "Hidden events did not coalesce into one category pass");
            Assert(StreamSocket.Connections[before].Written.Contains("category:primary") &&
                StreamSocket.Connections[before + 4].Written.Contains("category:forums"),
                "Resume lost active-first category order");
            Equal("INBOX:7:12", vm.Emails.Single().Id,
                "Hidden-page live event was not refreshed immediately on activation");
        }
        finally
        {
            vm?.Deactivate();
            await ResetAccounts();
        }
    }

    private static Task MailboxSearchCases()
    {
        var older = new Email { Id = "INBOX:7:2", From = "\"Ольга\" <olga@example.com>", To = "me@example.com",
            Subject = "Q4 budget", Snippet = "Plan revision", Timestamp = DateTime.UtcNow.AddDays(-1) };
        var newer = new Email { Id = "INBOX:7:4", From = "other@example.com", IsRead = true,
            Subject = "Q4 report", Snippet = AppStrings.Current.NoPreview, Timestamp = DateTime.UtcNow };
        var rows = new[] { older, newer, older };
        Equal("Ольга", older.ListName, "Friendly list name");
        Assert(older.DisplaySender.Contains("olga@example.com"), "Reader lost sender address");
        Equal("olga@example.com", ReplyRequest.Create(older, "me@example.com").To, "Display name changed reply routing");
        Equal("other@example.com", newer.ListName, "Bare address was hidden");
        Equal("", newer.PreviewLine, "Empty preview reserved space");
        var sent = new Email { Id = "SENT:7:3", To = "Buyer <buyer@example.com>", From = "me@example.com" };
        Assert(sent.ListName.EndsWith("Buyer") && sent.To.Contains("buyer@example.com"), "Sent row did not identify recipient");
        var all = new MailboxSearch(rows, "   ", false);
        Equal(2, all.Total, "Duplicate rows counted twice");
        Assert(all.Emails.SequenceEqual(new[] { newer, older }), "Search order or deduplication changed");
        Equal(older, new MailboxSearch(rows, "q4", true).Emails.Single(), "Unread filter ignored");
        Equal(older, new MailboxSearch(rows, "ОЛЬГА Me@ Q4 rev", false).Emails.Single(), "Cross-field search");
        Equal(0, new MailboxSearch(rows, "olga report", false).Emails.Length, "Terms leaked between messages");
        older.IsRead = true;
        Equal(0, new MailboxSearch(rows, "", true).Emails.Length, "Stale unread rows");
        return Task.CompletedTask;
    }

    private static async Task PreviewRecoveryCases()
    {
        await SignIn();
        var inbox = new MainPageViewModel();
        var reader = new EmailDetailViewModel();
        try
        {
            const string id = "INBOX:7:85";
            string mime = "Subject: Quarterly review\r\nFrom: Office <sender@example.org>\r\nX-Long: " +
                new string('a', 8192) + "\r\n" + Part("<p>Meeting agenda &amp; notes</p>", "text/html");
            string prefix = Open() + "* SEARCH 85\r\nA3 OK search\r\n" +
                Fetch(mime.Substring(0, 8192), 85, mime.Length).Replace("FLAGS ()", "FLAGS (\\Seen)") + "A4 OK fetched\r\n";
            Reply(prefix);
            inbox.Activate();
            await WaitForIdle(inbox);
            var row = inbox.Emails.Single();
            Assert(row.IsPartial && row.PreviewLine == "", "Fixture was not a header-only prefix");
            int requests = StreamSocket.Connections.Count;
            ReplyDownload(id, mime);
            await reader.OpenAsync(row);
            Assert(!reader.ShowPageControls && reader.ShowTextPager, "Single page lost text or reserved a pager");
            Equal("Meeting agenda & notes", row.PreviewLine, "Reader did not repair the missing preview");
            await reader.CloseAsync();
            Equal(requests + 1, StreamSocket.Connections.Count, "Preview repair fetched twice");
            int changes = 0;
            inbox.Emails.CollectionChanged += (sender, args) => changes++;
            Reply(prefix);
            await inbox.LoadEmailsAsync();
            Equal(0, changes, "Unchanged list rebuilt on refresh");
            Assert(ReferenceEquals(row, inbox.Emails.Single()), "Refresh discarded recovered row");
            int before = StreamSocket.Connections.Count;
            Equal(row, inbox.SearchLoaded("quarterly agenda", false).Emails.Single(), "Recovery was not searchable");
            Equal(before, StreamSocket.Connections.Count, "Local search opened a connection");
            Reply(prefix.Replace("UIDVALIDITY 7", "UIDVALIDITY 8"));
            await inbox.LoadEmailsAsync();
            Equal("", inbox.Emails.Single().PreviewLine, "Preview crossed a UID validity boundary");
            inbox.Deactivate();
            await AuthService.SignOutAsync();
            Equal(0, inbox.SearchLoaded("", false).Total, "Former account remained searchable");
        }
        finally { inbox.Deactivate(); await reader.CloseAsync(); await ResetAccounts(); }
    }

    private static Task EditorThemeCases()
    {
        string app = Path.Combine(Root(), "src/UwpApp");
        var inbox = File.ReadAllText(Path.Combine(app, "Views/MainPage.xaml"));
        var detail = File.ReadAllText(Path.Combine(app, "Views/EmailDetailPage.xaml"));
        Assert(!inbox.Contains("Binding Initial}") && !detail.Contains("AvatarInitial") &&
            inbox.Contains("ColumnDefinition Width=\"8\"") && inbox.Contains("Border Width=\"3\"") &&
            inbox.Contains("UnreadVisibilityConverter"), "Unread marker moved the text or restored letter circles");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var styles = XDocument.Load(Path.Combine(app, "Themes/AppResources.xaml"));
        var editor = styles.Descendants().Single(n => (string)n.Attribute(x + "Key") == "AppEditorStyle");
        var focus = editor.Descendants().Single(n => (string)n.Attribute(x + "Name") == "Focused");
        Assert(focus.Descendants().Attributes("Target").Any() &&
            focus.Descendants().Attributes("Target").All(a => a.Value.StartsWith("EditorRule.")) &&
            editor.Descendants().Any(n => (string)n.Attribute(x + "Name") == "ContentElement") &&
            editor.Descendants().Any(n => (string)n.Attribute("Background") == "{TemplateBinding Background}"),
            "Focus overrides the editing surface or lost the text host");
        var fields = XDocument.Load(Path.Combine(app, "Views/ComposeEmailPage.xaml")).Descendants()
            .Where(n => n.Name.LocalName == "TextBox").ToArray();
        Assert(fields.Length == 3 && fields.All(n => (string)n.Attribute("Style") == "{StaticResource AppEditorStyle}") &&
            inbox.Contains("Style=\"{StaticResource AppEditorStyle}\""), "Editor style missing");
        return Task.CompletedTask;
    }

    private static async Task HtmlDeadlineCases()
    {
        var timerField = typeof(EmailHtmlPresenter).GetField("loadTimeout",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        foreach (bool loaded in new[] { false, true })
        using (var presenter = new EmailHtmlPresenter("", (s, cid, token) => Task.FromResult<string>(null)))
        {
            int ready = 0, failed = 0;
            presenter.Failed += () => failed++;
            presenter.Ready += () => ready++;
            var timer = (Windows.UI.Xaml.DispatcherTimer)timerField.GetValue(presenter);
            presenter.Load();
            Assert(timer.Running && timer.Interval == TimeSpan.FromSeconds(5), "No bounded first layout");
            if (loaded) presenter.View.RaiseLoaded();
            timer.RaiseTick();
            presenter.View.RaiseLoaded();
            if (loaded)
            {
                presenter.View.RaiseDomLoaded();
                await Throws<OperationCanceledException>(() => presenter.UriToStreamAsync(presenter.View.DocumentUri).Task);
            }
            else Assert(presenter.View.DocumentUri == null, "Late Loaded revived failed navigation");
            timer.RaiseTick();
            Assert(!timer.Running && failed == 1 && ready == 0, "Timeout duplicated fallback or accepted stale readiness");
        }
        using (var presenter = new EmailHtmlPresenter("", null, true))
        {
            int failed = 0;
            presenter.Failed += () => failed++;
            var timer = (Windows.UI.Xaml.DispatcherTimer)timerField.GetValue(presenter);
            presenter.Load();
            presenter.View.RaiseLoaded();
            Assert(timer.Interval == TimeSpan.FromSeconds(20), "Manual layout lost its extended budget");
            presenter.View.RaiseDomLoaded();
            timer.RaiseTick();
            Assert(!timer.Running && failed == 0, "Late timer replaced a ready document");
        }
    }

    private static async Task FastLayoutCases()
    {
        const string styles = "<link rel='stylesheet' href='https://styles.example/email.css'>" +
            "<style>@import url('https://styles.example/font.css');.body{font-family:Georgia}</style>";
        const string message = "<table><tr><td class='body'>Readable</td></tr></table>";
        string fast = HtmlEmailDocument.Build(styles + message);
        Assert(!fast.Contains("styles.example") && fast.Contains("font-family:Georgia") &&
            fast.Contains("style-src 'unsafe-inline'; font-src data:") && fast.Contains("<table>") &&
            fast.Contains("Readable"), "Automatic layout waited on CSS or lost local formatting");
        string full = HtmlEmailDocument.Build(styles + message, externalStyles: true);
        Assert(full.Contains("email.css") && full.Contains("font.css") && full.Contains("script-src 'none'"),
            "Original view lost sender styling or active-content restrictions");
        foreach (int size in new[] { 500, 210000 })
        {
            var doc = await MessageDocument.CreateAsync(CancellationToken.None, null);
            try
            {
                var bytes = Encoding.ASCII.GetBytes(Part(styles + "<!--" + new string('x', size) + "-->" + message, "text/html"));
                for (int i = 0; i < bytes.Length; i += 8192)
                    await doc.AppendAsync(bytes.Skip(i).Take(8192).ToArray(), bytes.Length);
                doc.Finish();
                Assert(doc.HtmlSourcePath != null && doc.PreferNative == (size > 200000) &&
                    HtmlEmailDocument.Read(doc.HtmlSourcePath, externalStyles: true).Contains("email.css"),
                    "Wrong first layout mode or lost the original");
                string first = await doc.ReadPageAsync(0);
                Assert(first.Contains("Readable") && ReferenceEquals(first, await doc.ReadPageAsync(0)),
                    "First readable page missing or copied twice");
            }
            finally { await doc.DeleteAsync(); }
        }
    }

    private static Task MobileWorkflowCases()
    {
        string views = Path.Combine(Root(), "src/UwpApp/Views");
        var main = File.ReadAllText(Path.Combine(views, "MainPage.xaml"));
        var search = File.ReadAllText(Path.Combine(views, "MainPage.Search.cs"));
        Assert(main.Contains("Binding PreviewLine") && main.Contains("Binding ListName") &&
            main.Contains("UnreadFilter_Click") && search.Contains("ReferenceEquals(_searchAccount, AuthService.Current)") &&
            search.Contains("UnwatchSearchSources()") && search.Contains("SearchListHost.Content = null"),
            "Search missing account or subscription cleanup");
        var detail = File.ReadAllText(Path.Combine(views, "EmailDetailPage.xaml"));
        Assert(detail.Contains("Details_Click") && detail.Contains("Binding ShowPageControls") &&
            detail.Contains("Binding ShowTextPager"), "Reader navigation and text visibility must be independent");
        var compose = File.ReadAllText(Path.Combine(views, "ComposeEmailPage.xaml.cs"));
        Assert(compose.Contains("_autosave.Stop()") && compose.Contains("await SaveDraftAsync()") &&
            compose.Contains("_savedVersion == _editVersion") && compose.Contains("saving == _editVersion"),
            "Draft debounce or stale save protection missing");
        var discard = MethodBody(compose, "private async void Discard_Click(");
        var save = MethodBody(compose, "public async Task SaveDraftAsync(");
        Assert(discard.Contains("ContentDialogResult.Primary") && discard.Contains("!_vm.IsCurrentAccount") &&
            discard.Contains("await ClearDraftAsync()") && discard.Contains("_discarded = true") &&
            save.LastIndexOf("_discarded") > save.IndexOf("await DraftLock.WaitAsync()"),
            "Discard must confirm and prevent autosave resurrecting a draft");
        var settings = File.ReadAllText(Path.Combine(views, "SettingsPage.xaml"));
        Assert(settings.Contains("DeliveryTools_Click") && settings.Contains("DeliveryCheck_Click") &&
            settings.IndexOf("RepairButton") < settings.IndexOf("DeliveryToolsPanel"), "Repair is hidden in diagnostics");
        return Task.CompletedTask;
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
        string attachmentPath = Path.Combine(ApplicationData.Current.TemporaryFolder.Path, "compose-attachment.bin");
        File.WriteAllBytes(attachmentPath, new byte[] { 1, 2, 3, 4 });
        var attachmentFile = await StorageFile.GetFileFromPathAsync(attachmentPath);
        bool oversizedFileOpened = false;
        StorageFile.SizeOverride = _ => (ulong)ComposeEmailViewModel.MaxAttachmentBytes + 1;
        StorageFile.BeforeOpenReadAsync = _ => { oversizedFileOpened = true; return Task.CompletedTask; };
        try
        {
            Assert(!await vm.AddAttachmentsAsync(new[] { attachmentFile }) &&
                vm.LastError == AppStrings.Current.AttachmentTooLarge && !oversizedFileOpened,
                "Oversized attachment was opened before the limit was enforced");
        }
        finally
        {
            StorageFile.SizeOverride = null;
            StorageFile.BeforeOpenReadAsync = null;
        }
        Equal(AuthService.Current.Address, vm.FromAddress, "Composer shows a different sender");
        var allowRead = new TaskCompletionSource<bool>();
        var started = new TaskCompletionSource<bool>();
        StorageFile.BeforeOpenReadAsync = _ => { started.TrySetResult(true); return allowRead.Task; };
        try
        {
            var attaching = vm.AddAttachmentsAsync(new[] { attachmentFile });
            await Until(() => started.Task.IsCompleted);
            Assert(!vm.SendCommand.CanExecute(null) && !await vm.SendAsync(), "Send raced attachment loading");
            allowRead.TrySetResult(true);
            Assert(await attaching && vm.HasAttachments && vm.Attachments.Single().Size == 4 &&
                vm.AttachmentSummary.Contains("1") && vm.SendCommand.CanExecute(null),
                "Composer did not finish selecting an attachment");
        }
        finally { allowRead.TrySetResult(true); StorageFile.BeforeOpenReadAsync = null; }
        Assert(!await vm.AddAttachmentsAsync(Enumerable.Repeat(attachmentFile, 5)) &&
            vm.LastError == AppStrings.Current.AttachmentLimit && vm.Attachments.Count == 1,
            "Composer accepted more than five attachments or partially added a rejected batch");
        vm.RemoveAttachmentCommand.Execute(null);
        Assert(!vm.HasAttachments, "Remove attachment did not clear the selection");
        Assert(await vm.AddAttachmentsAsync(new[] { attachmentFile }), "Attachment could not be re-added");
        Reply("220 ready\r\n250 hello\r\n235 accepted\r\n250 from\r\n550 rejected\r\n");
        Assert(!await vm.SendAsync() && !vm.IsSending && !string.IsNullOrEmpty(vm.LastError), "Send failure lost error or stayed busy");
        bool success = false; vm.SendSucceeded += () => success = true;
        Reply("220 ready\r\n250 hello\r\n235 accepted\r\n250 from\r\n250 to\r\n354 data\r\n250 queued\r\n");
        Assert(await vm.SendAsync() && success && !vm.IsSending, "Send retry failed");

        success = false;
        Reply("220 ready\r\n250 hello\r\n235 accepted\r\n250 from\r\n250 to\r\n354 data\r\n");
        Assert(!await vm.SendAsync() && !success && !vm.IsSending,
            "Lost SMTP acknowledgement was reported as definite success or left the composer busy");
        Assert(EmailService.LastSendMayHaveBeenAccepted &&
            vm.LastError == AppStrings.Current.SendingOutcomeUnknown,
            "Lost SMTP acknowledgement did not advise checking Sent before retry");
        Equal("body", vm.Body, "Unknown send outcome discarded the draft");
        Reply("220 ready\r\n250 hello\r\n235 accepted\r\n250 from\r\n250 to\r\n354 data\r\n550 refused\r\n");
        Assert(!await vm.SendAsync() && !EmailService.LastSendMayHaveBeenAccepted,
            "Explicit final SMTP rejection was marked as an uncertain delivery");
    }
    private static async Task ComposeDraftStoreCases()
    {
        const string fileName = "draft-release-check.json";
        string path = Path.Combine(ApplicationData.Current.LocalFolder.Path, fileName);
        try
        {
            Assert(await ComposeDraftStore.LoadAsync(fileName, 100) == null,
                "Missing draft did not produce an empty composer");
            File.WriteAllText(path, "{ not json");
            byte[] malformed = File.ReadAllBytes(path);
            await Throws<System.Runtime.Serialization.SerializationException>(
                () => ComposeDraftStore.LoadAsync(fileName, 100));
            Assert(malformed.SequenceEqual(File.ReadAllBytes(path)),
                "Malformed draft read changed the original bytes");

            File.WriteAllText(path, "{\"draft_to\":\"a@example.com\"}");
            byte[] partial = File.ReadAllBytes(path);
            await Throws<InvalidDataException>(() => ComposeDraftStore.LoadAsync(fileName, 100));
            Assert(partial.SequenceEqual(File.ReadAllBytes(path)),
                "Partial draft was applied or rewritten");

            string legacyBody = new string('x', 101);
            await ComposeDraftStore.SaveAsync(fileName, new ComposeDraftContent
            {
                To = "a@example.com", Subject = "legacy", Body = legacyBody
            }, 1000);
            byte[] oversized = File.ReadAllBytes(path);
            await Throws<InvalidDataException>(() => ComposeDraftStore.LoadAsync(fileName, 100));
            Assert(oversized.SequenceEqual(File.ReadAllBytes(path)),
                "Oversized legacy draft was trimmed or overwritten");

            await ComposeDraftStore.SaveAsync(fileName, new ComposeDraftContent
            {
                To = "a@example.com", Subject = "subject", Body = new string('x', 100)
            }, 100);
            var restored = await ComposeDraftStore.LoadAsync(fileName, 100);
            Equal("a@example.com", restored.To, "Draft recipient round-trip");
            Equal("subject", restored.Subject, "Draft subject round-trip");
            Equal(100, restored.Body.Length, "Exact-limit draft body round-trip");
            await Throws<InvalidDataException>(() => ComposeDraftStore.SaveAsync(fileName, new ComposeDraftContent
            {
                To = "a@example.com", Subject = new string('s', 1024 * 1024), Body = "new"
            }, 100));
            Equal("subject", (await ComposeDraftStore.LoadAsync(fileName, 100)).Subject,
                "Unrestorable autosave overwrote a valid draft");
            Equal(0, Directory.GetFiles(ApplicationData.Current.LocalFolder.Path, fileName + "*.tmp").Length,
                "Successful draft save left temporary content");
            await ComposeDraftStore.ClearAsync(fileName);
            Assert(!File.Exists(path), "Draft clear left the original file");
        }
        finally
        {
            foreach (string file in Directory.GetFiles(ApplicationData.Current.LocalFolder.Path, fileName + "*"))
                File.Delete(file);
        }
        string page = File.ReadAllText(Path.Combine(Root(), "src/UwpApp/Views/ComposeEmailPage.xaml.cs"));
        string save = MethodBody(page, "public async Task SaveDraftAsync(");
        string clear = MethodBody(page, "private async Task ClearDraftAsync(");
        Assert(save.Contains("_restoreFailed") && clear.Contains("_restoreFailed"),
            "Back, suspension or send can overwrite/delete a draft after failed restore");
        Assert(!page.Contains("Substring(0, BodyEditor.MaxLength)") &&
            page.Contains("ComposeDraftStore.LoadAsync"), "Legacy drafts are still silently trimmed");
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
        await vm.SignOutWithConfirmationAsync(); await WaitForIdle(vm);
        Assert(AuthService.IsAuthenticated && vm.Emails.Contains(row), "Cancelled sign-out changed account or mailbox");
        Assert(PasswordVault.Entries.Any(entry => entry.UserName == Account.Address), "Cancelled sign-out deleted credentials");
        var dialog = Windows.UI.Xaml.Controls.ContentDialog.LastShown;
        Assert(dialog.Content.ToString().Contains(Account.Address) &&
            dialog.DefaultButton == Windows.UI.Xaml.Controls.ContentDialogButton.Close, "Confirmation must identify account and default to cancel");
        Equal(string.Format(AppStrings.Current.Culture, AppStrings.Current.SignOutConfirmMessage, Account.Address),
            dialog.Content.ToString(), "Single-account sign-out used the fallback confirmation");
        Equal(connections, StreamSocket.Connections.Count, "Cancelled sign-out requested network data");
        Windows.UI.Xaml.Controls.ContentDialog.NextResult = Windows.UI.Xaml.Controls.ContentDialogResult.Primary;
        await vm.SignOutWithConfirmationAsync(); await WaitForIdle(vm);
        Assert(!AuthService.IsAuthenticated && vm.Emails.Count == 0, "Confirmed sign-out did not clear account and mailbox");
        Equal(AppStrings.Current.SignInToGmail, vm.AccountSubtitle, "Signed-out subtitle retained account address");
        vm.Deactivate();
        Windows.UI.Xaml.Controls.ContentDialog.NextResult = Windows.UI.Xaml.Controls.ContentDialogResult.None;
    }

    private static async Task AccountPickerCases()
    {
        await ResetAccounts();
        string xaml = File.ReadAllText(Path.Combine(Root(), "src/UwpApp/Views/MainPage.xaml"));
        string accountDialog = File.ReadAllText(Path.Combine(Root(), "src/UwpApp/Views/AccountDialog.xaml"));
        Assert(xaml.Contains("Command=\"{Binding AccountCommand}\"") &&
            xaml.Contains("Label=\"{Binding AccountButtonText}\"") &&
            xaml.Contains("AutomationProperties.Name=\"{Binding HeaderSubtitle}\"") &&
            accountDialog.Contains("x:Name=\"AccountList\"") &&
            accountDialog.Contains("AddAccountButton_Click") && accountDialog.Contains("SignOutButton_Click") &&
            xaml.Contains("ItemsSource=\"{Binding Folders}\"") &&
            xaml.Contains("SelectedItem=\"{Binding SelectedFolder, Mode=TwoWay}\"") &&
            xaml.Contains("<local:CompactPivot"),
            "Account management markup is not wired to the view model");
        Assert(typeof(SavedAccountSummary).GetProperty("Password") == null,
            "Saved account summaries must not expose passwords");

        var first = new MailAccount("first@example.com", "aaaaaaaaaaaaaaaa");
        var second = new MailAccount("second@example.com", "bbbbbbbbbbbbbbbb");
        PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", first.Address, first.Password));
        PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", second.Address, second.Password));
        AccountStore.SetActiveAddress(first.Address);
        var events = new List<AuthChangedEventArgs>();
        EventHandler<AuthChangedEventArgs> handler = (sender, args) => events.Add(args);
        AuthService.AuthChanged += handler;
        MainPageViewModel vm = null;
        try
        {
            await AuthService.InitializeAsync();
            // Seed the second account's cached first page (25-row window) and
            // category scroll state before switching to it.
            await PreviewCacheService.SaveAsync(second.Key, "INBOX", "primary", new PreviewCacheSnapshot
            {
                Emails = new[] { new Email { Id = "INBOX:7:22" } },
                UidValidity = "7",
                FirstPageCursor = "INBOX:7:22",
                LastSuccessfulSyncUtc = DateTime.UtcNow,
                ScrollAnchorId = "INBOX:7:22",
                ScrollAnchorTop = 5,
                ScrollVerticalOffset = 120
            });

            Reply(PreviewPage(11));
            vm = new MainPageViewModel();
            vm.Activate();
            await WaitForIdle(vm);
            var savedAccountsCollection = vm.SavedAccounts;
            var primaryCollection = vm.Categories[0].Emails;
            Assert(vm.AccountButtonText == AppStrings.Current.Account && vm.AccountCommand.CanExecute(null),
                "Authenticated account-button state is wrong");
            Equal(2, vm.SavedAccounts.Count, "Saved account list missing an account");
            Equal(first.Key, vm.SavedAccounts[0].Key, "Saved accounts are not deterministically ordered");
            Equal(second.Key, vm.SavedAccounts[1].Key, "Saved accounts are not deterministically ordered");
            Assert(vm.SavedAccounts[0].IsCurrent && !vm.SavedAccounts[1].IsCurrent,
                "Saved account current flags are wrong");
            Equal(first.Key, vm.SelectedAccount.Key, "Picker selection is not the active account");
            Equal(first.Address, vm.AccountSubtitle, "Header subtitle changed");
            Equal("INBOX:7:11", vm.Emails.Single().Id, "Initial account rows missing");

            // Language changes refresh the picker/subtitle without a reload
            // or a recursive account switch.
            int languageConnections = StreamSocket.Connections.Count;
            events.Clear();
            AppStrings.Current.SetLanguage("ru");
            Assert(vm.SelectedAccount.Key == first.Key && vm.SavedAccounts.Count == 2 &&
                vm.AccountButtonText == AppStrings.Current.Account,
                "Language change did not refresh account presentation");
            Equal(languageConnections, StreamSocket.Connections.Count, "Language change requested network data");
            Equal(0, events.Count, "Language change raised AuthChanged");
            AppStrings.Current.SetLanguage("en");

            // Same-account (including a foreign summary instance), null, and
            // unknown selections must never switch accounts or reload.
            int selectionConnections = StreamSocket.Connections.Count;
            events.Clear();
            vm.SelectedAccount = vm.SavedAccounts[0];
            vm.SelectedAccount = new SavedAccountSummary(first.Address, false);
            vm.SelectedAccount = null;
            vm.SelectedAccount = new SavedAccountSummary("unknown@example.com", false);
            await WaitForIdle(vm);
            Equal(first.Key, AuthService.Current.Key, "No-op selection changed the active account");
            Equal(0, events.Count, "No-op selection raised AuthChanged");
            Equal(selectionConnections, StreamSocket.Connections.Count, "No-op selection requested network data");
            Equal(first.Key, vm.SelectedAccount.Key, "No-op selection did not revert to the active account");
            Assert(ReferenceEquals(vm.SelectedAccount, vm.SavedAccounts[0]),
                "No-op selection did not align to the canonical saved summary");

            // Switch to the second account through the picker selection. The
            // outgoing cache is flushed first; the incoming rows restore,
            // but scroll belongs to the new account session and starts at top.
            vm.SelectedCategory.ScrollAnchorId = "INBOX:7:11";
            vm.SelectedCategory.ScrollAnchorTop = 7;
            vm.SelectedCategory.ScrollVerticalOffset = 90;
            // Delay the network so disk row restoration deterministically
            // lands before the network commit.
            StreamSocket.DelayMilliseconds = 80;
            Reply(PreviewPage(22));
            events.Clear();
            vm.SelectedAccount = vm.SavedAccounts[1];
            await WaitForIdle(vm);
            StreamSocket.DelayMilliseconds = 0;
            await vm.FlushPreviewCacheAsync();
            Equal(second.Key, AuthService.Current.Key, "Picker selection did not switch accounts");
            Equal(1, events.Count, "Picker switch raised the wrong number of AuthChanged events");
            Equal(second.Address, events[0].CurrentAddress, "Picker switch event reported the wrong account");
            Equal(2, vm.SavedAccounts.Count, "Picker switch changed the saved account list");
            Assert(ReferenceEquals(savedAccountsCollection, vm.SavedAccounts) &&
                ReferenceEquals(primaryCollection, vm.Categories[0].Emails) &&
                ReferenceEquals(vm.Emails, primaryCollection),
                "Account switch replaced picker or mailbox collection identity");
            Equal(second.Key, vm.SelectedAccount.Key, "Picker selection did not follow the switch");
            Assert(vm.SavedAccounts[1].IsCurrent && !vm.SavedAccounts[0].IsCurrent,
                "Picker current flags did not follow the switch");
            Equal("INBOX:7:22", vm.Emails.Single().Id, "Second account rows did not load");
            Assert(vm.SelectedCategory.ScrollAnchorId == null && vm.SelectedCategory.ScrollVerticalOffset == 0,
                "Account switch restored stale disk scroll instead of starting at the top");

            // An obsolete load for the previous account, started before a
            // picker switch back, must be cancelled and rejected.
            // Bind the previous account's reply to its own socket before
            // switching. A cancelled connect otherwise leaves it for the next account.
            var obsoleteConnected = new TaskCompletionSource<bool>();
            var releaseObsolete = new TaskCompletionSource<bool>();
            StreamSocket.ConnectedAsync = socket =>
            {
                obsoleteConnected.TrySetResult(true);
                return releaseObsolete.Task;
            };
            Reply(PreviewPage(33));
            Task obsolete = vm.LoadEmailsAsync();
            Assert(vm.IsLoading, "Obsolete load fixture did not start");
            await WaitUntil(() => obsoleteConnected.Task.IsCompleted, "obsolete mailbox connection");
            StreamSocket.ConnectedAsync = null;
            Reply(PreviewPage(11));
            events.Clear();
            vm.SelectedAccount = vm.SavedAccounts[0];
            releaseObsolete.SetResult(true);
            await obsolete;
            await WaitForIdle(vm);
            StreamSocket.DelayMilliseconds = 0;
            Equal(first.Key, AuthService.Current.Key, "Switch during a load did not activate the target");
            Equal(1, events.Count, "Switch during a load raised recursive AuthChanged events");
            Equal("INBOX:7:11", vm.Emails.Single().Id, "Obsolete load replaced the new account rows");
            Assert(vm.Categories.All(category => category.Emails.All(row => row.Id != "INBOX:7:33")),
                "Obsolete account page reached a category cache");
            Assert(vm.SelectedCategory.ScrollAnchorId == null && vm.SelectedCategory.ScrollVerticalOffset == 0,
                "Switching back to an account restored an old scroll session");

            // Cancelling Add account leaves the current mailbox untouched.
            SignInDialog.NextAddress = "third@example.com";
            SignInDialog.NextSecret = "cccccccccccccccc";
            SignInDialog.NextResult = Windows.UI.Xaml.Controls.ContentDialogResult.None;
            int addCancelConnections = StreamSocket.Connections.Count;
            events.Clear();
            Assert(vm.AccountCommand.CanExecute(null) && AuthService.IsAuthenticated,
                "Account management disabled while authenticated");
            await vm.AddAccountAsync();
            await WaitForIdle(vm);
            Equal(first.Key, AuthService.Current.Key, "Cancelled add-account changed the active account");
            Equal("INBOX:7:11", vm.Emails.Single().Id, "Cancelled add-account cleared the current mailbox");
            Equal(addCancelConnections, StreamSocket.Connections.Count,
                "Cancelled add-account requested network data");
            Equal(0, events.Count, "Cancelled add-account raised AuthChanged");
            Assert(vm.LastError == null, "Cancelled add-account surfaced an error");
            Equal(2, vm.SavedAccounts.Count, "Cancelled add-account changed the saved list");

            // A general verification failure maps to the localized auth error,
            // not raw socket/parser text, and preserves the current account.
            SignInDialog.NextResult = Windows.UI.Xaml.Controls.ContentDialogResult.Primary;
            int addFailureConnections = StreamSocket.Connections.Count;
            await vm.AddAccountAsync(); // No VerifyAsync reply is queued.
            await WaitForIdle(vm);
            Equal(AppStrings.Current.SignInRejected, vm.LastError,
                "General add-account failure leaked a non-localized exception");
            Equal(first.Key, AuthService.Current.Key, "Failed add-account changed the active account");
            Equal("INBOX:7:11", vm.Emails.Single().Id, "Failed add-account cleared current rows");
            Equal(addFailureConnections, StreamSocket.Connections.Count,
                "Failed add-account without a reply created an unexpected connection");

            // A successful add activates the new account through AuthChanged
            // and reloads, without destroying the other accounts' caches.
            SignInDialog.NextResult = Windows.UI.Xaml.Controls.ContentDialogResult.Primary;
            Reply(Open());
            Reply(PreviewPage(44));
            events.Clear();
            await vm.AddAccountAsync();
            await WaitForIdle(vm);
            var third = new MailAccount("third@example.com", "cccccccccccccccc");
            Equal(third.Key, AuthService.Current.Key, "Add account did not activate the new account");
            Equal(1, events.Count, "Add account raised the wrong number of AuthChanged events");
            Equal(third.Address, events[0].CurrentAddress, "Add account event reported the wrong account");
            Equal(3, vm.SavedAccounts.Count, "Add account did not extend the picker list");
            Equal(third.Key, vm.SelectedAccount.Key, "Picker selection did not follow add-account");
            Equal("INBOX:7:44", vm.Emails.Single().Id, "Added account rows did not load");
            Assert(await PreviewCacheService.LoadAsync(first.Key, "INBOX", "primary") != null &&
                await PreviewCacheService.LoadAsync(second.Key, "INBOX", "primary") != null,
                "Add account destroyed another account cache");

            // Confirmed sign-out of the added account falls back to the
            // deterministic first remaining account and loads it.
            Windows.UI.Xaml.Controls.ContentDialog.NextResult =
                Windows.UI.Xaml.Controls.ContentDialogResult.Primary;
            // The console harness has no UI dispatcher. Sequence the cache
            // restore and server reply as they would run on the UI thread.
            StreamSocket.ConnectedAsync = socket => WaitUntil(
                () => vm.Emails.Any(row => row.Id == "INBOX:7:11"), "first account cache restore");
            Reply(PreviewPage(55));
            events.Clear();
            await vm.SignOutWithConfirmationAsync();
            StreamSocket.ConnectedAsync = null;
            await WaitForIdle(vm);
            Equal(string.Format(AppStrings.Current.Culture, AppStrings.Current.SignOutFallbackConfirmMessage, third.Address),
                Windows.UI.Xaml.Controls.ContentDialog.LastShown.Content.ToString(),
                "Fallback sign-out did not explain that another account becomes active");
            Equal(first.Key, AuthService.Current.Key, "Sign-out did not fall back to the first remaining account");
            Equal(1, events.Count, "Fallback sign-out raised the wrong number of AuthChanged events");
            Equal(first.Address, events[0].CurrentAddress, "Fallback sign-out event reported the wrong account");
            Equal(2, vm.SavedAccounts.Count, "Signed-out account remained in the picker list");
            Equal(first.Key, vm.SelectedAccount.Key, "Picker selection did not follow fallback");
            Equal("INBOX:7:55", vm.Emails.Single().Id, "Fallback account rows did not load");
            Assert(await PreviewCacheService.LoadAsync(third.Key, "INBOX", "primary") == null,
                "Signed-out account preview cache survived");
            Assert(await PreviewCacheService.LoadAsync(second.Key, "INBOX", "primary") != null,
                "Fallback sign-out destroyed another account cache");

            // Rejecting the current account updates the picker to its
            // fallback; a stale rejection changes nothing.
            StreamSocket.ConnectedAsync = socket => WaitUntil(
                () => vm.Emails.Any(row => row.Id == "INBOX:7:22"), "second account cache restore");
            Reply(PreviewPage(66));
            events.Clear();
            AuthService.Reject(AuthService.Current);
            await WaitUntil(() => !vm.IsLoading && vm.Emails.Any(email => email.Id == "INBOX:7:66"),
                "rejection fallback reconciliation");
            StreamSocket.ConnectedAsync = null;
            Equal(second.Key, AuthService.Current.Key, "Rejection did not fall back");
            Equal(1, events.Count, "Rejection raised the wrong number of AuthChanged events");
            Equal(1, vm.SavedAccounts.Count, "Rejected account remained in the picker list");
            Equal(second.Key, vm.SelectedAccount.Key, "Picker selection did not follow rejection");
            Equal("INBOX:7:66", vm.Emails.Single().Id, "Rejection fallback rows did not load");
            int staleConnections = StreamSocket.Connections.Count;
            events.Clear();
            AuthService.Reject(new MailAccount(second.Address, "stale-secret-value"));
            await WaitForIdle(vm);
            Equal(second.Key, AuthService.Current.Key, "Stale rejection changed the active account");
            Equal(0, events.Count, "Stale rejection raised AuthChanged");
            Equal(staleConnections, StreamSocket.Connections.Count, "Stale rejection requested network data");
            Equal(1, vm.SavedAccounts.Count, "Stale rejection changed the picker list");

            // Signing out of the last account shows the localized subtitle
            // and hides/disables the picker and Add account command.
            Windows.UI.Xaml.Controls.ContentDialog.NextResult =
                Windows.UI.Xaml.Controls.ContentDialogResult.Primary;
            events.Clear();
            await vm.SignOutWithConfirmationAsync();
            await WaitForIdle(vm);
            Assert(!AuthService.IsAuthenticated, "Last-account sign-out stayed authenticated");
            Equal(1, events.Count, "Last-account sign-out raised the wrong number of AuthChanged events");
            Assert(events[0].CurrentAddress == null, "Last-account sign-out event reported an account");
            Equal(0, vm.SavedAccounts.Count, "Signed-out picker list was not empty");
            Assert(vm.SelectedAccount == null && !vm.CanCompose &&
                vm.AccountButtonText == AppStrings.Current.SignIn && vm.AccountCommand.CanExecute(null),
                "Signed-out account-button state is wrong");
            Equal(AppStrings.Current.SignInToGmail, vm.AccountSubtitle, "Signed-out subtitle mismatch");
            Equal(0, vm.Emails.Count, "Signed-out mailbox was not cleared");
            int signedOutConnections = StreamSocket.Connections.Count;
            AppStrings.Current.SetLanguage("ru");
            Equal(AppStrings.Current.SignInToGmail, vm.AccountSubtitle, "Localized signed-out subtitle mismatch");
            Equal(signedOutConnections, StreamSocket.Connections.Count,
                "Signed-out language change requested network data");
            AppStrings.Current.SetLanguage("en");

            // An account restored while the page is inactive appears in the
            // picker on the next activation, without a recursive switch. Use a
            // newer secret: the exact rejected/signed-out secrets above stay
            // tombstoned and must not be resurrected by this restore.
            PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP",
                first.Address, "dddddddddddddddd"));
            AccountStore.SetActiveAddress(first.Address);
            Reply(PreviewPage(77));
            events.Clear();
            vm.Deactivate();
            await AuthService.InitializeAsync();
            Equal(1, events.Count, "Restoration did not raise AuthChanged");
            Equal(0, vm.SavedAccounts.Count, "Inactive view model refreshed its picker without activation");
            vm.Activate();
            await WaitForIdle(vm);
            Equal(1, vm.SavedAccounts.Count, "Restored account missing from the picker after activation");
            Equal(first.Key, vm.SelectedAccount.Key, "Picker selection did not follow restoration");
            Equal("INBOX:7:77", vm.Emails.Single().Id, "Restored account rows did not load");
            vm.Deactivate();
        }
        finally
        {
            StreamSocket.ConnectedAsync = null;
            vm?.Deactivate();
            AuthService.AuthChanged -= handler;
            StreamSocket.DelayMilliseconds = 0;
            SignInDialog.NextAddress = "me@example.com";
            SignInDialog.NextSecret = "abcdefghijklmnop";
            SignInDialog.NextResult = Windows.UI.Xaml.Controls.ContentDialogResult.Primary;
            Windows.UI.Xaml.Controls.ContentDialog.NextResult =
                Windows.UI.Xaml.Controls.ContentDialogResult.None;
            AppStrings.Current.SetLanguage("en");
            await ResetAccounts();
        }
    }

    // Blocker 1: AccountDialog captures at most one choice and the shell may
    // only dispatch it after ShowAsync completes — UWP allows one dialog.
    private static async Task AccountDialogPendingCases()
    {
        string mainPage = File.ReadAllText(Path.Combine(Root(), "src/UwpApp/Views/MainPage.xaml.cs"));
        string dialogSource = File.ReadAllText(Path.Combine(Root(), "src/UwpApp/Views/AccountDialog.xaml.cs"));
        Assert(!mainPage.Contains("AccountSwitchRequested") &&
            !mainPage.Contains("AddAccountRequested") && !mainPage.Contains("SignOutRequested"),
            "MainPage still dispatches account actions from dialog events");
        Assert(!dialogSource.Contains("EventHandler<"), "AccountDialog still raises immediate events");
        string showBody = MethodBody(mainPage, "private async void ShowAccountDialog(");
        int showAwait = showBody.IndexOf("await dialog.ShowAsync()", StringComparison.Ordinal);
        int dispatch = showBody.IndexOf("TryTakePendingAction", StringComparison.Ordinal);
        Assert(showAwait >= 0 && dispatch > showAwait,
            "ShowAccountDialog must dispatch the captured action after ShowAsync completes");
        Assert(showBody.Contains("AddAccountAsync") && showBody.Contains("SignOutWithConfirmationAsync") &&
            showBody.Contains("SelectedAccount"),
            "ShowAccountDialog does not dispatch every captured action");

        await SignIn();
        MainPageViewModel vm = null;
        try
        {
            Reply(PreviewPage(11));
            vm = new MainPageViewModel();
            vm.Activate();
            await WaitForIdle(vm);
            int connections = StreamSocket.Connections.Count;

            // The substitute models UWP's one-ContentDialog rule directly.
            Windows.UI.Xaml.Controls.ContentDialog.NextResult =
                Windows.UI.Xaml.Controls.ContentDialogResult.None;
            Windows.UI.Xaml.Controls.ContentDialog.HoldNextShow();
            var held = new Windows.UI.Xaml.Controls.ContentDialog().ShowAsync();
            Assert(!held.IsCompleted, "Held dialog completed synchronously");
            await Throws<InvalidOperationException>(() =>
                new Windows.UI.Xaml.Controls.ContentDialog().ShowAsync());
            Windows.UI.Xaml.Controls.ContentDialog.ReleaseShow();
            Equal(Windows.UI.Xaml.Controls.ContentDialogResult.None, await held,
                "Held dialog did not complete with the released result");
            Windows.UI.Xaml.Controls.ContentDialog.ResetShow();

            // One-shot pending capture: the first tap wins, rapid repeat taps
            // are ignored, and taking the action exactly once leaves None.
            var dialog = new AccountDialog(vm.SavedAccounts, vm);
            dialog.SimulateAccountTap(vm.SavedAccounts[0]);
            dialog.SimulateAccountTap(vm.SavedAccounts[0]);
            dialog.SimulateAddTap();
            dialog.SimulateSignOutTap();
            Assert(dialog.TryTakePendingAction(out var action, out var account) &&
                action == AccountDialog.PendingAction.Switch &&
                ReferenceEquals(account, vm.SavedAccounts[0]),
                "Rapid taps did not keep exactly the first captured switch action");
            Assert(!dialog.TryTakePendingAction(out action, out account) &&
                action == AccountDialog.PendingAction.None && account == null,
                "Pending action was not one-shot");
            // Cancel/Close records nothing: ShowAsync completes without a tap.
            var cancelled = new AccountDialog(vm.SavedAccounts, vm);
            Assert(!cancelled.TryTakePendingAction(out action, out account),
                "A closed dialog without a tap dispatched an action");

            // Rapid Add/SignOut taps while the dialog closes yield exactly one
            // subsequent dialog, dispatched only after ShowAsync completed.
            SignInDialog.NextResult = Windows.UI.Xaml.Controls.ContentDialogResult.None;
            var closing = new AccountDialog(vm.SavedAccounts, vm);
            Windows.UI.Xaml.Controls.ContentDialog.HoldNextShow();
            var showTask = closing.ShowAsync(); // the shell awaits this first
            closing.SimulateAddTap();
            closing.SimulateAddTap();
            closing.SimulateSignOutTap();
            Windows.UI.Xaml.Controls.ContentDialog.ReleaseShow();
            Equal(Windows.UI.Xaml.Controls.ContentDialogResult.None, await showTask,
                "Closing dialog did not complete after Hide");
            Assert(closing.TryTakePendingAction(out action, out account) &&
                action == AccountDialog.PendingAction.Add && account == null,
                "Rapid Add/SignOut taps did not keep the Add action");
            Assert(!closing.TryTakePendingAction(out _, out _), "Add action was taken twice");
            int signIns = SignInDialog.ShowCount;
            Windows.UI.Xaml.Controls.ContentDialog.HoldNextShow();
            Task add = vm.AddAccountAsync(); // mirrors the shell dispatching once
            Assert(SignInDialog.ShowCount == signIns + 1,
                "One captured Add action opened a different number of sign-in dialogs");
            Windows.UI.Xaml.Controls.ContentDialog.ReleaseShow();
            await add;
            Equal(0, StreamSocket.Replies.Count, "Add dispatch used unexpected network data");
            Assert(AuthService.IsAuthenticated && vm.LastError == null,
                "Cancelled add dispatch changed the account or surfaced an error");
            Assert(vm.SavedAccounts.Count == 1 && vm.Emails.Count == 1,
                "Cancelled add dispatch changed the picker or mailbox");
            // A captured SignOut dispatches the confirmation exactly once.
            var signOutDialog = new AccountDialog(vm.SavedAccounts, vm);
            signOutDialog.SimulateSignOutTap();
            signOutDialog.SimulateSignOutTap();
            Windows.UI.Xaml.Controls.ContentDialog.NextResult =
                Windows.UI.Xaml.Controls.ContentDialogResult.None;
            await vm.SignOutWithConfirmationAsync();
            await WaitForIdle(vm);
            Assert(AuthService.IsAuthenticated && vm.SavedAccounts.Count == 1,
                "Cancelled sign-out dispatch changed the account");
            Assert(connections == StreamSocket.Connections.Count,
                "Pending-action dispatches requested network data");
        }
        finally
        {
            vm?.Deactivate();
            SignInDialog.NextResult = Windows.UI.Xaml.Controls.ContentDialogResult.Primary;
            Windows.UI.Xaml.Controls.ContentDialog.NextResult =
                Windows.UI.Xaml.Controls.ContentDialogResult.None;
            Windows.UI.Xaml.Controls.ContentDialog.ResetShow();
            await ResetAccounts();
        }
    }

    // Blocker 2 (add): an in-flight current-account load is not cancelled by
    // Add Account; cancel/failure lets it finish with its rows preserved.
    private static async Task AddAccountInFlightLoadCases()
    {
        await SignIn();
        MainPageViewModel vm = null;
        try
        {
            Reply(PreviewPage(11));
            vm = new MainPageViewModel();
            vm.Activate();
            await WaitForIdle(vm);
            Assert(vm.Emails.Single().Id == "INBOX:7:11", "Add in-flight fixture did not load");

            // Cancelled add during an in-flight load: the load keeps running.
            // The hook parks the load mid-flight after it owns its reply, so
            // no wall-clock timing can reorder the fixtures.
            var release = new TaskCompletionSource<bool>();
            StreamSocket.ConnectedAsync = socket => release.Task;
            Reply(PreviewPage(12));
            Task load = vm.LoadEmailsAsync();
            Assert(vm.IsLoading, "In-flight load fixture did not start");
            await WaitUntil(() => StreamSocket.Replies.Count == 0, "mailbox load owns its scripted reply");
            SignInDialog.NextResult = Windows.UI.Xaml.Controls.ContentDialogResult.None;
            await vm.AddAccountAsync();
            Assert(vm.IsLoading, "Cancelled add-account cancelled the in-flight load");
            Assert(AuthService.IsAuthenticated && vm.LastError == null,
                "Cancelled add-account changed the account or surfaced an error");
            release.SetResult(true);
            StreamSocket.ConnectedAsync = null;
            await load;
            await WaitForIdle(vm);
            Equal("INBOX:7:12", vm.Emails.Single().Id,
                "In-flight load did not finish with its rows after a cancelled add");
            Assert(0 == StreamSocket.Replies.Count, "Cancelled add-account wasted the queued page");

            // Failed add during an in-flight load: rows land, the localized
            // account error stays visible until a later successful refresh.
            var release2 = new TaskCompletionSource<bool>();
            StreamSocket.ConnectedAsync = socket => release2.Task;
            Reply(PreviewPage(13));
            Task load2 = vm.LoadEmailsAsync();
            Assert(vm.IsLoading, "In-flight load fixture did not start");
            await WaitUntil(() => StreamSocket.Replies.Count == 0, "mailbox load owns its scripted reply");
            SignInDialog.NextResult = Windows.UI.Xaml.Controls.ContentDialogResult.Primary;
            await vm.AddAccountAsync(); // verification finds no reply: fails
            Assert(AuthService.IsAuthenticated && vm.SavedAccounts.Count == 1,
                "Failed add-account changed the account or picker");
            Assert(vm.IsLoading, "Failed add-account cancelled the in-flight load");
            release2.SetResult(true);
            StreamSocket.ConnectedAsync = null;
            await load2;
            await WaitForIdle(vm);
            Equal("INBOX:7:13", vm.Emails.Single().Id,
                "In-flight load did not finish with its rows after a failed add");
            Equal(AppStrings.Current.SignInRejected, vm.LastError,
                "Account error did not survive the in-flight load completing");
            int refreshed = StreamSocket.Connections.Count;
            Reply(PreviewPage(13));
            await vm.LoadEmailsAsync();
            await WaitForIdle(vm);
            Assert(StreamSocket.Connections.Count > refreshed,
                "The later successful refresh did not use the network");
            Assert(vm.LastError == null,
                "A later successful user refresh did not clear the account error");
        }
        finally
        {
            vm?.Deactivate();
            StreamSocket.ConnectedAsync = null;
            SignInDialog.NextResult = Windows.UI.Xaml.Controls.ContentDialogResult.Primary;
            await ResetAccounts();
        }
    }

    // Blocker 2 (sign-out): a durable-marker failure must not cancel the
    // in-flight load and its localized error survives the load completing.
    private static async Task SignOutFailureInFlightCases()
    {
        await SignIn();
        MainPageViewModel vm = null;
        try
        {
            Reply(PreviewPage(11));
            vm = new MainPageViewModel();
            vm.Activate();
            await WaitForIdle(vm);
            Assert(vm.Emails.Single().Id == "INBOX:7:11", "Sign-out fixture did not load");

            // Park the load mid-flight after it owns its reply: a durable
            // sign-out failure must leave it running to a normal completion.
            var release = new TaskCompletionSource<bool>();
            StreamSocket.ConnectedAsync = socket => release.Task;
            Reply(PreviewPage(12));
            Task load = vm.LoadEmailsAsync();
            Assert(vm.IsLoading, "In-flight load fixture did not start");
            Windows.UI.Xaml.Controls.ContentDialog.NextResult =
                Windows.UI.Xaml.Controls.ContentDialogResult.Primary;
            PasswordVault.RemoveFailure = entry =>
                AccountStore.IsSameAccount(entry.UserName, Account.Address);
            ApplicationDataContainer.FailWrites = true;
            await vm.SignOutWithConfirmationAsync();
            Assert(AuthService.IsAuthenticated && AuthService.Current.Key == Account.Key,
                "Durable sign-out failure changed the active account");
            Assert(vm.IsLoading, "Durable sign-out failure cancelled the in-flight load");
            Equal(AppStrings.Current.CredentialStoreUnavailable, vm.LastError,
                "Durable sign-out failure did not surface the localized error");
            PasswordVault.RemoveFailure = null;
            ApplicationDataContainer.FailWrites = false;
            release.SetResult(true);
            StreamSocket.ConnectedAsync = null;
            await load;
            await WaitForIdle(vm);
            Equal("INBOX:7:12", vm.Emails.Single().Id,
                "In-flight load did not finish with its rows after the sign-out failure");
            Equal(AppStrings.Current.CredentialStoreUnavailable, vm.LastError,
                "Account error did not survive the in-flight load completing");
            int refreshed = StreamSocket.Connections.Count;
            Reply(PreviewPage(12));
            await vm.LoadEmailsAsync();
            await WaitForIdle(vm);
            Assert(StreamSocket.Connections.Count > refreshed,
                "The later successful refresh did not use the network");
            Assert(vm.LastError == null,
                "A later successful user refresh did not clear the account error");
        }
        finally
        {
            vm?.Deactivate();
            StreamSocket.ConnectedAsync = null;
            PasswordVault.RemoveFailure = null;
            ApplicationDataContainer.FailWrites = false;
            Windows.UI.Xaml.Controls.ContentDialog.NextResult =
                Windows.UI.Xaml.Controls.ContentDialogResult.None;
            await ResetAccounts();
        }
    }

    // Blocker 2 (decoupling): pending live work resumes on the active page
    // while the account error remains visible until a successful refresh.
    private static async Task AccountErrorQueuedRefreshCases()
    {
        await SignIn();
        MainPageViewModel vm = null;
        try
        {
            Reply(PreviewPage(11));
            vm = new MainPageViewModel();
            vm.Activate();
            await WaitForIdle(vm);
            Assert(vm.Emails.Single().Id == "INBOX:7:11", "Queued-refresh fixture did not load");

            // The in-flight load is parked mid-flight (it owns its reply) when
            // the add flow suspends on its dialog; the live inbox event then
            // coalesces into a queued reload that must still run afterwards.
            var release = new TaskCompletionSource<bool>();
            StreamSocket.ConnectedAsync = socket => release.Task;
            Reply(PreviewPage(12));
            Task load = vm.LoadEmailsAsync();
            Assert(vm.IsLoading, "In-flight load fixture did not start");
            await WaitUntil(() => StreamSocket.Replies.Count == 0, "queued refresh owns its scripted reply");
            SignInDialog.NextResult = Windows.UI.Xaml.Controls.ContentDialogResult.Primary;
            Windows.UI.Xaml.Controls.ContentDialog.HoldNextShow();
            Task add = vm.AddAccountAsync(); // suspends on the held sign-in dialog
            vm.MarkInboxCategoriesDirty();
            Assert(vm.IsLoading && !add.IsCompleted, "Queued-refresh fixture lost its window");
            Windows.UI.Xaml.Controls.ContentDialog.ReleaseShow();
            await add; // verification finds no reply: the add fails
            Equal(AppStrings.Current.SignInRejected, vm.LastError,
                "Failed add-account did not surface the localized error");
            Assert(vm.IsLoading, "Queued refresh was cancelled with the operation");
            Reply(PreviewPage(12)); // page for the coalesced reload
            release.SetResult(true);
            StreamSocket.ConnectedAsync = null;
            await load;
            Equal("INBOX:7:12", vm.Emails.Single().Id,
                "In-flight load did not finish with its rows");
            Equal(AppStrings.Current.SignInRejected, vm.LastError,
                "Account error did not survive the in-flight load completing");
            await WaitForIdle(vm);
            Equal("INBOX:7:12", vm.Emails.Single().Id,
                "The queued live refresh did not reload the same mailbox");
            Assert(vm.LastError == null,
                "The queued live refresh did not resolve the account error after success");
            Assert(0 == StreamSocket.Replies.Count,
                "The queued live refresh did not consume its network page");
        }
        finally
        {
            vm?.Deactivate();
            StreamSocket.ConnectedAsync = null;
            SignInDialog.NextResult = Windows.UI.Xaml.Controls.ContentDialogResult.Primary;
            Windows.UI.Xaml.Controls.ContentDialog.ResetShow();
            await ResetAccounts();
        }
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

    private static async Task CategoryPrefetchCases()
    {
        await SignIn();
        var vm = new MainPageViewModel();
        var collections = vm.Categories.Select(category => category.Emails).ToArray();
        string body = Part(new string('p', 300));
        Reply(PreviewPage(10));
        Reply(Open(30) + "* SEARCH " + string.Join(" ", Enumerable.Range(1, 30)) + "\r\nA3 OK search\r\n" +
            string.Concat(Enumerable.Range(6, 25).Select(uid => Fetch(body, uid))) + "A4 OK fetched\r\n");
        Reply(PreviewPage(30));
        Reply(PreviewPage(40));
        Reply(PreviewPage(50));

        vm.Activate();
        vm.NotifyMailboxRendered(); // Loading is not yet usable/rendered content.
        await WaitForIdle(vm);
        Equal(4, StreamSocket.Replies.Count, "Prefetch started before the initial category was usable");
        Equal("INBOX:7:10", vm.Emails.Single().Id, "Initial category result");
        int initialConnections = StreamSocket.Connections.Count;

        vm.NotifyMailboxRendered();
        await WaitForIdle(vm);
        Equal(initialConnections + 4, StreamSocket.Connections.Count, "Prefetch did not request exactly four categories");
        string[] order = { "social", "promotions", "updates", "forums" };
        var requests = StreamSocket.Connections.Skip(initialConnections).ToArray();
        for (int i = 0; i < order.Length; i++)
            Assert(requests[i].Written.Contains("category:" + order[i]), "Prefetch order/selection at " + order[i]);

        Equal(25, vm.Categories[1].Emails.Count, "Prefetch exceeded its 25-row bound");
        Assert(vm.Categories[1].HasMore && vm.Categories[1].Emails.First().Id == "INBOX:7:30" &&
            vm.Categories[1].Emails.Last().Id == "INBOX:7:6", "Prefetch page/cursor rows differ");
        for (int i = 2; i < 5; i++) Equal(1, vm.Categories[i].Emails.Count, "Missing prefetched category " + i);
        Assert(vm.Emails.Single().Id == "INBOX:7:10" && ReferenceEquals(collections[0], vm.Emails),
            "Prefetch replaced the active category");
        for (int i = 0; i < collections.Length; i++)
            Assert(ReferenceEquals(collections[i], vm.Categories[i].Emails), "Prefetch replaced category collection " + i);

        int cachedConnections = StreamSocket.Connections.Count;
        vm.SelectedCategory = vm.Categories[1];
        Assert(ReferenceEquals(collections[1], vm.Emails) && vm.Emails.Count == 25 &&
            StreamSocket.Connections.Count == cachedConnections, "Prefetched category was not a stable cached revisit");
        vm.SwitchCategory(-1);
        Assert(ReferenceEquals(collections[0], vm.Emails) && vm.Emails.Single().Id == "INBOX:7:10" &&
            StreamSocket.Connections.Count == cachedConnections, "Cached wraparound replaced a collection or used network");
        vm.Deactivate();
        StreamSocket.Replies.Clear();
    }

    private static async Task ReaderSearchChangeCases()
    {
        await ResetAccounts();
        await SignIn();
        Reply(PreviewPage(1));
        var inbox = new MainPageViewModel();
        EventHandler<EmailChangeEventArgs> bridge = (sender, args) => inbox.RecordReaderChange(args);
        try
        {
            inbox.Activate();
            await WaitForIdle(inbox);
            for (int id = 2; id <= 5; id++) Reply(PreviewPage(id));
            inbox.NotifyMailboxRendered();
            await WaitForIdle(inbox);
            inbox.Deactivate();
            EmailService.EmailChanged += bridge;
            const string id2 = "INBOX:7:2";
            Equal(5, inbox.SearchLoaded("", true).Emails.Length, "Missing unread tabs");
            inbox.RecordReaderChange(new EmailChangeEventArgs(new MailAccount("other@example.org", "x"),
                id2, EmailChangeKind.Deleted));
            Equal(5, inbox.SearchLoaded("", false).Total, "Foreign move changed search results");
            inbox.RecordReaderChange(new EmailChangeEventArgs(AuthService.Current, id2, EmailChangeKind.Read));
            Equal(4, inbox.SearchLoaded("", true).Emails.Length, "Read result remained in unread search");
            const string move = "* OK ready\r\nA1 OK login\r\n* CAPABILITY IMAP4rev1 MOVE\r\nA2 OK capabilities\r\n" +
                "* LIST (\\Trash) \"/\" \"[Gmail]/Trash\"\r\nA3 OK list\r\n* OK [UIDVALIDITY 7]\r\nA4 OK selected\r\n";
            Reply(move + "A5 NO denied\r\n");
            await Throws<IOException>(() => EmailService.DeleteEmailAsync(id2));
            Equal(5, inbox.SearchLoaded("", false).Total, "Failed Trash removed a search result");
            int before = StreamSocket.Connections.Count;
            Reply(move + "A5 OK moved\r\n");
            Assert(await EmailService.DeleteEmailAsync(id2), "Server move failed");
            Equal(4, inbox.SearchLoaded("", false).Total, "Trash in another category remained in results");
            Equal(before + 1, StreamSocket.Connections.Count, "Reader move caused speculative network traffic");
            await inbox.FlushPreviewCacheAsync();
            var disk = await PreviewCacheService.LoadAsync(Account.Key, "INBOX", "social");
            Assert(disk != null && disk.PurgedIds.Contains(id2), "Hidden category lost durable deletion marker");
        }
        finally
        {
            EmailService.EmailChanged -= bridge;
            inbox.Deactivate();
            await ResetAccounts();
        }
    }

    private static async Task PagingPriorityCases()
    {
        await ResetAccounts();
        await SignIn();
        Reply(PreviewPage(Enumerable.Range(1, 50), Enumerable.Range(26, 25), 50));
        var inbox = new MainPageViewModel();
        var wait = new TaskCompletionSource<bool>();
        try
        {
            inbox.Activate();
            await WaitForIdle(inbox);
            int start = StreamSocket.Connections.Count;
            Reply(PreviewPage(59)); // interrupted Social request
            Reply(PreviewPage(Enumerable.Range(1, 25), Enumerable.Range(1, 25), 50));
            for (int id = 60; id <= 63; id++) Reply(PreviewPage(id));
            StreamSocket.ConnectedAsync = socket => wait.Task;
            inbox.NotifyMailboxRendered();
            await Until(() => StreamSocket.Connections.Count == start + 1);
            Assert(inbox.IsLoading && inbox.LoadMoreCommand.CanExecute(null),
                "Speculative work blocked the visible page command");
            StreamSocket.ConnectedAsync = null;
            Task append = inbox.LoadMoreAsync();
            wait.TrySetResult(true);
            await append;
            Equal(50, inbox.Emails.Count, "Paging did not finish before background categories");
            Equal("INBOX:7:1", inbox.Emails.Last().Id, "Paging lost the active cursor");
            await Until(() => inbox.Categories[4].Emails.FirstOrDefault()?.Id == "INBOX:7:63");
            await WaitForIdle(inbox);
            Equal(start + 6, StreamSocket.Connections.Count, "Interrupted category work did not resume once");
            Assert(StreamSocket.Connections[start + 1].Written.Contains("UID 1:25") &&
                StreamSocket.Connections[start + 1].Written.Contains("category:primary"),
                "Another category ran before the user's page request");
        }
        finally
        {
            StreamSocket.ConnectedAsync = null;
            wait.TrySetResult(true);
            inbox.Deactivate();
            await ResetAccounts();
        }
    }

    private static async Task CategoryPrefetchCancellationCases()
    {
        await SignIn();
        Reply(Open(0));
        var vm = new MainPageViewModel();
        vm.Activate();
        await WaitForIdle(vm);
        Reply(PreviewPage(60)); Reply(PreviewPage(70)); Reply(PreviewPage(80)); Reply(PreviewPage(90));
        StreamSocket.DelayMilliseconds = 50;
        int connections = StreamSocket.Connections.Count;
        vm.NotifyMailboxRendered();
        Assert(!vm.IsMailboxLoading && vm.RefreshCommand.CanExecute(null),
            "Speculative prefetch blocked the selected mailbox");
        await Until(() => StreamSocket.Connections.Count == connections + 1);
        vm.Deactivate();
        await WaitForIdle(vm);
        int stopped = StreamSocket.Connections.Count;
        await Task.Delay(80);
        Equal(stopped, StreamSocket.Connections.Count, "Prefetch continued after Deactivate");
        Equal(3, StreamSocket.Replies.Count, "Deactivate did not stop the remaining prefetch queue");
        StreamSocket.DelayMilliseconds = 0;
        StreamSocket.Replies.Clear();

        await SignIn();
        Reply(Open(0));
        vm = new MainPageViewModel();
        vm.Activate();
        await WaitForIdle(vm);
        var updates = vm.Categories[3].Emails;
        Reply(PreviewPage(100)); // Canceled speculative social request.
        Reply(PreviewPage(120)); // Prioritized updates request.
        Reply(PreviewPage(101)); // Resumed social request.
        Reply(PreviewPage(110)); // Resumed promotions request.
        Reply(PreviewPage(140)); // Resumed forums request.
        StreamSocket.DelayMilliseconds = 50;
        var firstPrefetch = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releasePrefetch = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int prefetchConnections = 0;
        StreamSocket.ConnectedAsync = socket =>
        {
            if (Interlocked.Increment(ref prefetchConnections) == 1)
            {
                firstPrefetch.TrySetResult(true);
                return releasePrefetch.Task;
            }
            return Task.CompletedTask;
        };
        connections = StreamSocket.Connections.Count;
        vm.NotifyMailboxRendered();
        await firstPrefetch.Task;
        vm.SelectedCategory = vm.Categories[3];
        releasePrefetch.SetResult(true);
        StreamSocket.ConnectedAsync = null;
        await WaitForIdle(vm);
        Assert(vm.SelectedCategory.Id == "updates" && ReferenceEquals(updates, vm.Emails) &&
            vm.Emails.Single().Id == "INBOX:7:120" && vm.LastError == null,
            "Selected category did not supersede speculative prefetch");
        Equal("INBOX:7:101", vm.Categories[1].Emails.Single().Id, "Social prefetch did not resume");
        Equal("INBOX:7:110", vm.Categories[2].Emails.Single().Id, "Promotions prefetch did not resume");
        Equal("INBOX:7:140", vm.Categories[4].Emails.Single().Id, "Forums prefetch did not resume");
        Equal(0, StreamSocket.Replies.Count, "Resumed prefetch did not consume the remaining queue");
        var selectionRequests = StreamSocket.Connections.Skip(connections).ToArray();
        Equal(5, selectionRequests.Length, "Prefetch resume duplicated or dropped loads");
        Assert(selectionRequests[1].Written.Contains("category:updates") &&
            selectionRequests[2].Written.Contains("category:social") &&
            selectionRequests[3].Written.Contains("category:promotions") &&
            selectionRequests[4].Written.Contains("category:forums"),
            "Selected category was not usable before the resumed queue");
        connections = StreamSocket.Connections.Count;
        await Task.Delay(80);
        Equal(connections, StreamSocket.Connections.Count, "Prefetch resume caused duplicate background loads");
        vm.Deactivate();
        StreamSocket.DelayMilliseconds = 0;
        StreamSocket.Replies.Clear();
    }

    private static async Task PersistentPreviewStorageCases()
    {
        const string accountA = " Cache-A@Example.com ";
        const string accountB = "cache-b@example.com";
        int[] gmailOrder = new[] { 9, 30, 2 }.Concat(Enumerable.Range(100, 27)).ToArray();
        var rows = gmailOrder.Select((uid, index) => new Email
        {
            Id = "INBOX:7:" + uid,
            Subject = "first-" + uid,
            Body = "preview-" + index,
            Snippet = "snippet-" + index,
            From = "sender@example.com",
            Timestamp = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc).AddMinutes(index),
            IsRead = index % 2 == 0
        }).ToArray();
        var snapshot = new PreviewCacheSnapshot
        {
            Emails = rows,
            UidValidity = "7",
            FirstPageCursor = "INBOX:7:25",
            HasMore = true,
            LastSuccessfulSyncUtc = DateTime.UtcNow.AddMinutes(-2),
            ScrollAnchorId = rows[24].Id,
            ScrollAnchorTop = -12.5,
            ScrollVerticalOffset = 480
        };
        await PreviewCacheService.SaveAsync(accountA, "inbox", "PRIMARY", snapshot);
        var loaded = await PreviewCacheService.LoadAsync("cache-a@example.com", "INBOX", "primary");
        Assert(loaded != null, "Missing roundtrip snapshot");
        Equal(25, loaded.Emails.Length, "Persistent preview limit");
        Assert(loaded.Emails.Select(row => row.Id).SequenceEqual(rows.Take(25).Select(row => row.Id)),
            "JSON reordered Gmail UIDs or used a local date sort");
        Equal("INBOX:7:25", loaded.FirstPageCursor, "First-page cursor changed during persistence");
        Assert(loaded.HasMore && loaded.UidValidity == "7", "First-page metadata was not retained");
        Equal(rows[24].Id, loaded.ScrollAnchorId, "Stable scroll anchor missing");
        Equal(-12.5, loaded.ScrollAnchorTop, "Anchor pixel delta changed");
        Equal(480d, loaded.ScrollVerticalOffset, "Scroll offset changed");
        Equal(rows[3].Body, loaded.Emails[3].Body, "Preview body changed");

        var other = new PreviewCacheSnapshot
        {
            Emails = new[] { new Email { Id = "INBOX:7:900", Subject = "other-account" } },
            UidValidity = "7",
            FirstPageCursor = "INBOX:7:900",
            LastSuccessfulSyncUtc = DateTime.UtcNow
        };
        await PreviewCacheService.SaveAsync(accountB, "INBOX", "primary", other);
        var loadedA = await PreviewCacheService.LoadAsync(accountA, "INBOX", "primary");
        var loadedB = await PreviewCacheService.LoadAsync(accountB, "INBOX", "primary");
        Assert(loadedA != null, "Account A cache disappeared after account B save; files: " +
            string.Join(", ", (await ApplicationData.Current.LocalCacheFolder.GetFilesAsync()).Select(file => file.Name)));
        Assert(loadedB != null, "Account B cache did not roundtrip");
        Assert(loadedA.Emails[0].Id == "INBOX:7:9" && loadedB.Emails.Single().Id == "INBOX:7:900",
            "Accounts shared a mailbox cache");

        var files = await ApplicationData.Current.LocalCacheFolder.GetFilesAsync();
        Equal(2, files.Count, "Unexpected preview file count");
        string accountFile = files.Single(file => File.ReadAllText(file.Path).Contains("first-9")).Path;
        string json = File.ReadAllText(accountFile);
        Assert(!json.Contains("cache-a@example.com") && !json.Contains("abcdefghijklmnop") &&
            !Path.GetFileName(accountFile).Contains("cache-a"), "Cache leaked an account key or password");

        // A failed atomic replacement leaves the previous valid document intact
        // and never escapes as a mailbox/network failure.
        var replacement = new PreviewCacheSnapshot
        {
            Emails = new[] { new Email { Id = "INBOX:7:999", Subject = "replacement" } },
            UidValidity = "7",
            FirstPageCursor = "INBOX:7:999",
            LastSuccessfulSyncUtc = DateTime.UtcNow
        };
        StorageFile.FailCopyAndReplace = true;
        try { await PreviewCacheService.SaveAsync(accountA, "INBOX", "primary", replacement); }
        finally { StorageFile.FailCopyAndReplace = false; }
        loaded = await PreviewCacheService.LoadAsync(accountA, "INBOX", "primary");
        Equal("INBOX:7:9", loaded.Emails[0].Id, "Failed atomic replace damaged the old cache");
        Assert(!(await ApplicationData.Current.LocalCacheFolder.GetFilesAsync()).Any(file => file.Name.Contains(".tmp")),
            "Temporary cache files leaked");

        File.WriteAllText(accountFile, "{\"Version\":1,", new UTF8Encoding(false));
        Assert(await PreviewCacheService.LoadAsync(accountA, "INBOX", "primary") == null && !File.Exists(accountFile),
            "Partial JSON was not ignored and removed");

        await PreviewCacheService.SaveAsync(accountA, "INBOX", "primary", snapshot);
        json = File.ReadAllText(accountFile).Replace("\"Version\":2", "\"Version\":999");
        File.WriteAllText(accountFile, json, new UTF8Encoding(false));
        Assert(await PreviewCacheService.LoadAsync(accountA, "INBOX", "primary") == null && !File.Exists(accountFile),
            "Incompatible cache version was accepted");

        await PreviewCacheService.SaveAsync(accountA, "INBOX", "primary", snapshot);
        Assert(await PreviewCacheService.LoadAsync(accountA, "INBOX", "primary", "8") == null && !File.Exists(accountFile),
            "UIDVALIDITY mismatch retained the old mailbox generation");
        await PreviewCacheService.SaveAsync(accountA, "INBOX", "primary", snapshot);
        await PreviewCacheService.DeleteAccountAsync("CACHE-A@example.com");
        Assert(await PreviewCacheService.LoadAsync(accountA, "INBOX", "primary") == null &&
            await PreviewCacheService.LoadAsync(accountB, "INBOX", "primary") != null,
            "Account deletion removed another account or retained its own data");
    }

    private static async Task RefusedMailboxCases()
    {
        await ResetAccounts();
        PasswordVault.Entries.Add(new PasswordCredential(AccountStore.Resource, Account.Address, Account.Password));
        Reply(PreviewPage(41));
        var initial = new MainPageViewModel();
        int loads = 0;
        initial.PropertyChanged += (sender, args) =>
        {
            if (args.PropertyName == nameof(initial.IsLoading) && initial.IsLoading) loads++;
        };
        initial.Activate();
        await WaitForIdle(initial);
        Equal(1, loads, "Cold vault restore cancelled and restarted the first mailbox load");
        initial.Deactivate();
        await initial.FlushPreviewCacheAsync();
        var vm = new MainPageViewModel { MailboxRetryDelay = TimeSpan.FromMilliseconds(350) };
        int calls = 0;
        var refusal = new System.Runtime.InteropServices.COMException("refused", unchecked((int)0x800704C9));
        var disk = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        StorageFile.BeforeOpenReadAsync = file => disk.Task;
        bool overlay = false;
        vm.PropertyChanged += (sender, args) =>
        {
            if (args.PropertyName == nameof(vm.ShowEmptyState)) overlay = vm.ShowEmptyState;
        };
        try
        {
            StreamSocket.ConnectedAsync = socket =>
            {
                if (++calls == 1) throw refusal;
                return Task.CompletedTask;
            };
            Reply("");
            Reply(PreviewPage(42));
            vm.Activate();
            await WaitForIdle(vm);
            Assert(overlay && vm.MailboxBanner == AppStrings.Current.ImapUnreachable,
                "Failure without cached rows hid the connection explanation");
            disk.TrySetResult(true);
            await WaitUntil(() => vm.Emails.Count == 1 && !overlay, "Late cache restore left the error over saved mail");
            Assert(vm.Emails[0].Id == "INBOX:7:41" && vm.LastError == AppStrings.Current.ImapUnreachable &&
                vm.MailboxBanner == null && vm.HeaderSubtitle.Contains("Saved") &&
                AuthService.IsAuthenticated, "Connection refusal hid saved mail or exposed a raw exception");
            Assert(StreamSocket.Connections.Last().Written == "", "LOGIN sent on refused connection");
            await WaitUntil(() => calls == 2 && !vm.IsLoading, "No automatic mailbox recovery");
            Assert(vm.LastError == null && vm.Emails[0].Id == "INBOX:7:42" &&
                vm.HeaderSubtitle == vm.AccountSubtitle, "Successful retry retained a stale state");

            vm.MailboxRetryDelay = TimeSpan.FromMilliseconds(60);
            StreamSocket.ConnectedAsync = socket => { calls++; throw refusal; };
            Reply("");
            Reply("");
            await vm.LoadEmailsAsync();
            await WaitUntil(() => calls == 4 && !vm.IsLoading, "Permanent refusal did not retry");
            await Task.Delay(150);
            Equal(4, calls, "Permanent refusal hot-looped");
            Reply("");
            await vm.LoadEmailsAsync();
            vm.Deactivate();
            await Task.Delay(150);
            Equal(5, calls, "Hidden mailbox issued a stale retry");
            Assert(!ImapConnectionException.IsTransient(unchecked((int)0x800B0109)),
                "Certificate failure was classified as a transient refusal");
        }
        finally
        {
            disk.TrySetResult(true);
            StorageFile.BeforeOpenReadAsync = null;
            StreamSocket.ConnectedAsync = null;
            vm.Deactivate();
            await ResetAccounts();
        }
    }

    private static async Task PersistentPreviewPagingCases()
    {
        await SignIn();
        Reply(PreviewPage(Enumerable.Range(1, 55), Enumerable.Range(31, 25), 55));
        var vm = new MainPageViewModel();
        vm.Activate();
        await WaitForIdle(vm);
        Equal(25, vm.Emails.Count, "Initial persistent paging page");
        Reply(PreviewPage(Enumerable.Range(1, 30), Enumerable.Range(6, 25), 55));
        await vm.LoadMoreAsync();
        Equal(50, vm.Emails.Count, "Older session page was not appended");
        Assert(vm.HasMore, "Deeper page unexpectedly reached the end");
        vm.SelectedCategory.ScrollAnchorId = vm.Emails[30].Id;
        vm.SelectedCategory.ScrollAnchorTop = 20;
        vm.SelectedCategory.ScrollVerticalOffset = 900;
        await vm.FlushPreviewCacheAsync();

        var disk = await PreviewCacheService.LoadAsync(Account.Key, "INBOX", "primary");
        Equal(25, disk.Emails.Length, "Load more leaked older pages to disk");
        Assert(disk.Emails.Select(row => row.Id).SequenceEqual(
            Enumerable.Range(31, 25).Reverse().Select(uid => "INBOX:7:" + uid)),
            "Disk no longer contains the Gmail first-page window");
        Equal("INBOX:7:31", disk.FirstPageCursor, "Disk cursor advanced beyond the first page");
        Assert(disk.HasMore && disk.ScrollAnchorId == null && disk.ScrollVerticalOffset == 0,
            "An older-than-25 anchor was persisted instead of resetting to top");

        // Simulate a later, stale launch without any network reply. Restoration
        // must expose rows before the failed refresh and retain those rows after it.
        disk.LastSuccessfulSyncUtc = DateTime.UtcNow.AddHours(-2);
        await PreviewCacheService.SaveAsync(Account.Key, "INBOX", "primary", disk);
        vm.Deactivate();
        var restarted = new MainPageViewModel();
        var stableCollection = restarted.Categories[0].Emails;
        restarted.Activate();
        await WaitForIdle(restarted);
        Equal(25, restarted.Emails.Count, "Stale/offline startup cleared cached rows");
        Assert(restarted.LastError != null && restarted.HasMore &&
            ReferenceEquals(stableCollection, restarted.Emails) && restarted.SelectedCategory.ScrollAnchorId == null,
            "Offline restore lost collection identity, paging state, or top fallback");

        Reply(PreviewPage(Enumerable.Range(1, 30), Enumerable.Range(6, 25), 55));
        await restarted.LoadMoreAsync();
        Assert(StreamSocket.Connections.Last().Written.Contains("UID SEARCH UID 1:30"),
            "Restart paging skipped rows 26-50 by using a deeper session cursor");
        Equal(50, restarted.Emails.Count, "Restart did not append the correct older page");
        Equal("INBOX:7:6", restarted.Emails.Last().Id, "Wrong rows appended after restart");
        await restarted.FlushPreviewCacheAsync();
        disk = await PreviewCacheService.LoadAsync(Account.Key, "INBOX", "primary");
        Equal(25, disk.Emails.Length, "Suspension flush persisted session-only rows");
        Equal("INBOX:7:31", disk.FirstPageCursor, "Suspension flush advanced the first-page cursor");
        restarted.Deactivate();
    }

    private static async Task PersistentPreviewMergeCases()
    {
        await SignIn();
        Reply(PreviewPage(Enumerable.Range(1, 50), Enumerable.Range(26, 25), 50));
        var vm = new MainPageViewModel();
        vm.Activate();
        await WaitForIdle(vm);
        Reply(PreviewPage(Enumerable.Range(1, 25), Enumerable.Range(1, 25), 50));
        await vm.LoadMoreAsync();
        Equal(50, vm.Emails.Count, "Merge setup did not load two pages");
        var collection = vm.Emails;
        vm.SelectedCategory.ScrollAnchorId = "INBOX:7:10";
        vm.SelectedCategory.ScrollAnchorTop = 17;
        vm.SelectedCategory.ScrollVerticalOffset = 700;

        Reply(PreviewPage(Enumerable.Range(1, 51), Enumerable.Range(27, 25), 51));
        await vm.LoadEmailsAsync();
        Assert(ReferenceEquals(collection, vm.Emails), "Refresh replaced the stable ObservableCollection");
        Equal(51, vm.Emails.Count, "Refresh truncated older rows or duplicated the first page");
        Assert(vm.Emails.Take(25).Select(row => row.Id).SequenceEqual(
            Enumerable.Range(27, 25).Reverse().Select(uid => "INBOX:7:" + uid)),
            "Server first-page order was not authoritative");
        Equal(51, vm.Emails.Select(row => row.Id).Distinct().Count(), "Merge introduced duplicate IDs");
        Assert(vm.Emails.Any(row => row.Id == "INBOX:7:26") && vm.Emails.Any(row => row.Id == "INBOX:7:1") &&
            !vm.HasMore, "Merge lost displaced/older history or the session cursor");
        Equal("INBOX:7:10", vm.SelectedCategory.ScrollAnchorId, "Refresh reset the in-memory scroll anchor");
        await vm.FlushPreviewCacheAsync();
        var disk = await PreviewCacheService.LoadAsync(Account.Key, "INBOX", "primary");
        Equal(25, disk.Emails.Length, "Merge wrote session history to disk");
        Equal("INBOX:7:27", disk.FirstPageCursor, "Merged session cursor replaced the disk first-page cursor");
        Assert(disk.HasMore, "First-page HasMore was overwritten by deeper session state");

        string changedValidity = PreviewPage(Enumerable.Range(1, 5), Enumerable.Range(1, 5), 5)
            .Replace("[UIDVALIDITY 7]", "[UIDVALIDITY 8]");
        Reply(changedValidity);
        await vm.LoadEmailsAsync();
        Equal(5, vm.Emails.Count, "UIDVALIDITY mismatch retained obsolete session rows");
        Assert(vm.Emails.All(row => row.Id.StartsWith("INBOX:8:", StringComparison.Ordinal)) &&
            ReferenceEquals(collection, vm.Emails) && vm.SelectedCategory.ScrollAnchorId == null,
            "UIDVALIDITY replacement was unsafe or replaced collection identity");
        await vm.FlushPreviewCacheAsync();
        disk = await PreviewCacheService.LoadAsync(Account.Key, "INBOX", "primary");
        Equal("8", disk.UidValidity, "New UIDVALIDITY was not persisted");
        Assert(disk.Emails.All(row => row.Id.StartsWith("INBOX:8:", StringComparison.Ordinal)),
            "Old-generation rows reached the new cache file");
        vm.Deactivate();
    }

    private static async Task MailboxRefreshWindowCases()
    {
        await SignIn();
        MainPageViewModel vm = null;
        try
        {
            // Two loaded pages followed by a burst larger than one page. The
            // disjoint old cursor must not skip UIDs 51..80.
            Reply(PreviewPage(Enumerable.Range(1, 50), Enumerable.Range(26, 25), 50));
            vm = new MainPageViewModel(); vm.Activate(); await WaitForIdle(vm);
            Reply(PreviewPage(Enumerable.Range(1, 25), Enumerable.Range(1, 25), 50));
            await vm.LoadMoreAsync();
            Equal(50, vm.Emails.Count, "Gap fixture did not load two pages");
            Reply(PreviewPage(new[] { 80 }.Concat(Enumerable.Range(81, 25)), Enumerable.Range(81, 25), 105));
            await vm.LoadEmailsAsync();
            Equal(25, vm.Emails.Count, "Disjoint refresh retained a false continuous window");
            Equal("INBOX:7:81", vm.Emails.Last().Id, "Gap refresh kept the old continuation");
            Assert(vm.HasMore, "Gap refresh disabled Load more");
            Reply(PreviewPage(Enumerable.Range(56, 25), Enumerable.Range(56, 25), 105));
            await vm.LoadMoreAsync();
            Equal(50, vm.Emails.Count, "Gap continuation did not fetch older mail");
            Assert(vm.Emails.Any(row => row.Id == "INBOX:7:56"),
                "Intervening mail remained unreachable after the burst");
            vm.Deactivate();

            // A missing UID inside an overlapping authoritative window is a
            // deletion, not a row to preserve from older session pages.
            await ResetAccounts(); await SignIn();
            Reply(PreviewPage(Enumerable.Range(1, 50), Enumerable.Range(26, 25), 50));
            vm = new MainPageViewModel(); vm.Activate(); await WaitForIdle(vm);
            Reply(PreviewPage(Enumerable.Range(1, 25), Enumerable.Range(1, 25), 50));
            await vm.LoadMoreAsync();
            var searchWithLookahead = Enumerable.Range(1, 51).Where(uid => uid != 40);
            Reply(PreviewPage(searchWithLookahead, Enumerable.Range(26, 26).Where(uid => uid != 40), 51));
            await vm.LoadEmailsAsync();
            Equal(50, vm.Emails.Count, "Overlapping refresh duplicated or retained a server-deleted cached row");
            Assert(!vm.Emails.Any(row => row.Id == "INBOX:7:40") &&
                vm.Emails.Any(row => row.Id == "INBOX:7:50") && vm.Emails.Any(row => row.Id == "INBOX:7:1"),
                "Authoritative deletion or older-page preservation was incorrect");
            vm.Deactivate();

            // At the selected-list bound, refresh discards the older tail with a
            // safe cursor; append instead sheds visited newest rows and advances.
            await ResetAccounts(); await SignIn();
            Reply(PreviewPage(Enumerable.Range(1, 100), Enumerable.Range(76, 25), 100));
            vm = new MainPageViewModel(); vm.Activate(); await WaitForIdle(vm);
            Reply(PreviewPage(Enumerable.Range(1, 75), Enumerable.Range(51, 25), 100));
            await vm.LoadMoreAsync();
            Reply(PreviewPage(Enumerable.Range(1, 50), Enumerable.Range(26, 25), 100));
            await vm.LoadMoreAsync();
            Reply(PreviewPage(Enumerable.Range(1, 25), Enumerable.Range(1, 25), 100));
            await vm.LoadMoreAsync();
            Equal(100, vm.Emails.Count, "Bound fixture did not load four pages");
            Reply(PreviewPage(Enumerable.Range(1, 125), Enumerable.Range(101, 25), 125));
            await vm.LoadEmailsAsync();
            Equal(100, vm.Emails.Count, "Refresh exceeded the selected-list bound");
            Equal("INBOX:7:26", vm.Emails.Last().Id, "Refresh retained an unsafe deep cursor");
            Assert(vm.HasMore, "Trimmed refresh did not leave older mail reachable");
            Reply(PreviewPage(Enumerable.Range(1, 25), Enumerable.Range(1, 25), 125));
            await vm.LoadMoreAsync();
            Equal(100, vm.Emails.Count, "Append exceeded the selected-list bound");
            Equal("INBOX:7:100", vm.Emails.First().Id, "Append discarded the wrong window");
            Equal("INBOX:7:1", vm.Emails.Last().Id, "Append repeated instead of advancing to older mail");
            Assert(!vm.HasMore, "Fully paged bound list still offers Load more");
            vm.Deactivate();
        }
        finally
        {
            vm?.Deactivate();
            await ResetAccounts();
        }
    }

    private static async Task InboxReconciliationCases()
    {
        await SignIn();
        Reply(PreviewPage(1));
        var vm = new MainPageViewModel();
        vm.Activate();
        await WaitForIdle(vm);
        int initialConnections = StreamSocket.Connections.Count;
        StreamSocket.DelayMilliseconds = 40;
        Reply(PreviewPage(100)); // Active notification refresh.
        Reply(PreviewPage(101)); // One coalesced active follow-up.
        Reply(PreviewPage(110));
        Reply(PreviewPage(120));
        Reply(PreviewPage(130));
        Reply(PreviewPage(140));
        vm.MarkInboxCategoriesDirty();
        for (int i = 0; i < 6; i++) vm.NotifyInboxChanged();
        // IsLoading briefly clears between the active fetch and queued prefetch.
        // Wait for the final category to commit before counting connections.
        await Until(() => vm.Categories[4].Emails.FirstOrDefault()?.Id == "INBOX:7:140");
        await WaitForIdle(vm);
        Equal(initialConnections + 6, StreamSocket.Connections.Count,
            "Dirty triggers produced parallel/duplicate follow-ups");
        var batch = StreamSocket.Connections.Skip(initialConnections).ToArray();
        Assert(batch[0].Written.Contains("category:primary") && batch[1].Written.Contains("category:primary") &&
            batch[2].Written.Contains("category:social") && batch[3].Written.Contains("category:promotions") &&
            batch[4].Written.Contains("category:updates") && batch[5].Written.Contains("category:forums"),
            "Reconciliation was not active-first and sequential");
        Equal("INBOX:7:101", vm.Emails.First().Id, "Coalesced follow-up did not reconcile active mail");
        string[] expected = { "INBOX:7:101", "INBOX:7:110", "INBOX:7:120", "INBOX:7:130", "INBOX:7:140" };
        for (int i = 0; i < expected.Length; i++)
            Equal(expected[i], vm.Categories[i].Emails.First().Id, "Dirty category was not reconciled: " + i);

        int selectionBatch = StreamSocket.Connections.Count;
        Reply(PreviewPage(200)); // primary
        Reply(PreviewPage(210)); // social completes before selection on this runtime
        Reply(PreviewPage(250)); // selected updates gets priority
        Reply(PreviewPage(220));
        Reply(PreviewPage(240));
        vm.MarkInboxCategoriesDirty();
        // The socket is recorded before its response is parsed. Wait for the
        // social result this case expects to preserve before changing selection.
        await Until(() => vm.Categories[1].Emails.FirstOrDefault()?.Id == "INBOX:7:210");
        vm.SelectedCategory = vm.Categories[3];
        await Until(() => vm.Categories[4].Emails.FirstOrDefault()?.Id == "INBOX:7:240");
        await WaitForIdle(vm);
        Equal(selectionBatch + 5, StreamSocket.Connections.Count,
            "Selection caused duplicate or unbounded reconciliation loads");
        batch = StreamSocket.Connections.Skip(selectionBatch).ToArray();
        Assert(batch[2].Written.Contains("category:updates") && batch[3].Written.Contains("category:promotions") &&
            batch[4].Written.Contains("category:forums"), "Selected category did not supersede the background queue");
        Equal("INBOX:7:250", vm.Emails.First().Id, "Speculative result replaced selected mail");
        Equal("INBOX:7:210", vm.Categories[1].Emails.First().Id,
            "Completed speculative category was lost or fetched redundantly");

        // A slow obsolete active result must not overwrite the newly selected
        // category or the last persistent generation.
        vm.SelectedCategory = vm.Categories[0];
        Reply(PreviewPage(300));
        Task obsolete = vm.LoadEmailsAsync();
        vm.SelectedCategory = vm.Categories[3];
        await obsolete;
        await WaitForIdle(vm);
        Equal("INBOX:7:250", vm.Emails.First().Id, "Obsolete active load changed the selection");
        Equal("INBOX:7:200", vm.Categories[0].Emails.First().Id, "Obsolete active load changed its old category");
        await vm.FlushPreviewCacheAsync();
        var primaryDisk = await PreviewCacheService.LoadAsync(Account.Key, "INBOX", "primary");
        Equal("INBOX:7:200", primaryDisk.Emails.First().Id, "Obsolete generation reached persistent storage");
        vm.Deactivate();
        StreamSocket.DelayMilliseconds = 0;
    }

    private static async Task AccountFallbackCases()
    {
        await ResetAccounts();
        var first = new MailAccount("first@example.com", "aaaaaaaaaaaaaaaa");
        var second = new MailAccount("second@example.com", "bbbbbbbbbbbbbbbb");
        PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", first.Address, first.Password));
        PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", second.Address, second.Password));
        AccountStore.SetActiveAddress(first.Address);
        await AuthService.InitializeAsync();
        var completions = new List<EmailChangeEventArgs>();
        EventHandler<EmailChangeEventArgs> handler = (sender, args) => completions.Add(args);
        EmailService.EmailChanged += handler;
        MainPageViewModel vm = new MainPageViewModel();
        try
        {
            // Session-based service mutations are still bound to the account used
            // by a completed load, even when invoked after an account switch.
            var boundSession = EmailService.BeginDocumentLoad("INBOX:7:70");
            var boundDocument = await MessageDocument.CreateAsync(CancellationToken.None, new ProgressLog());
            ReplyDownload("INBOX:7:70", Part("bound session"));
            await EmailService.LoadDocumentAsync(boundSession, boundDocument, CancellationToken.None);
            await boundDocument.DeleteAsync();
            await AuthService.SwitchAccountAsync(second.Address);
            int boundConnections = StreamSocket.Connections.Count;
            await Throws<MessageAccountChangedException>(() =>
                EmailService.MarkReadAsync(boundSession, CancellationToken.None));
            await Throws<MessageAccountChangedException>(() => EmailService.DeleteEmailAsync(boundSession));
            Equal(boundConnections, StreamSocket.Connections.Count,
                "Post-load account switch marked read or Trashed through the new account");
            await AuthService.SwitchAccountAsync(first.Address);

            string attachment = "Content-Disposition: attachment; filename=\"a.bin\"\r\n" +
                Part("AQID", "application/octet-stream", "base64");
            string mime = Multi(Part("bound body"), attachment).Replace("multipart/alternative", "multipart/mixed");
            var reader = new EmailDetailViewModel();
            ReplyDownload("INBOX:7:71", mime);
            await reader.OpenAsync(new Email { Id = "INBOX:7:71", Body = "preview", IsRead = true });
            await Until(() => !reader.IsLoading);
            Assert(reader.SaveOriginalCommand.CanExecute(null) && reader.DeleteEmailCommand.CanExecute(null),
                "Successful reader did not retain its document session");
            Equal(1, reader.Attachments.Count, "Session binding fixture missing attachment");
            reader.SelectedAttachment = reader.Attachments[0];
            Assert(reader.SaveAttachmentCommand.CanExecute(null) && reader.OpenAttachmentCommand.CanExecute(null),
                "Successful reader attachment commands were not enabled");
            await AuthService.SwitchAccountAsync(second.Address);
            await Until(() => !reader.SaveOriginalCommand.CanExecute(null) && !reader.DeleteEmailCommand.CanExecute(null));
            Assert(!reader.SaveAttachmentCommand.CanExecute(null) && !reader.OpenAttachmentCommand.CanExecute(null) &&
                reader.Attachments.Count == 0 && reader.PageBody.Length == 0,
                "Account switch retained document-derived commands or state");
            Assert(!await reader.DeleteSelectedEmailAsync(), "Invalidated reader allowed Trash");
            Equal(boundConnections + 1, StreamSocket.Connections.Count,
                "Invalidated reader issued an unexpected account mutation");
            await reader.CloseAsync();
            await AuthService.SwitchAccountAsync(first.Address);

            Reply(PreviewPage(11));
            vm.Activate();
            await WaitForIdle(vm);
            Equal(first.Address, vm.AccountSubtitle, "Fallback setup did not use account A");
            Equal("INBOX:7:11", vm.Emails.Single().Id, "Fallback setup missing A rows");

            // Repeated activation must not duplicate language/auth subscriptions.
            vm.Activate(); vm.Activate();
            int subjectChanges = 0;
            vm.Emails[0].PropertyChanged += (sender, args) =>
            {
                if (args.PropertyName == nameof(Email.DisplaySubject)) subjectChanges++;
            };
            AppStrings.Current.SetLanguage("ru");
            Equal(1, subjectChanges, "Repeated Activate duplicated LanguageChanged");
            AppStrings.Current.SetLanguage("en");

            long revision = EmailService.Revision;
            StreamSocket.DelayMilliseconds = 50;
            Reply("* OK ready\r\nA1 OK login\r\n* CAPABILITY IMAP4rev1 MOVE\r\nA2 OK capabilities\r\n" +
                "* LIST (\\Trash) \"/\" \"[Gmail]/Trash\"\r\nA3 OK list\r\n* OK [UIDVALIDITY 7]\r\n" +
                "A4 OK selected\r\nA5 OK moved\r\n");
            Reply(PreviewPage(22));
            var oldConnected = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseOld = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            int newConnections = 0;
            StreamSocket.ConnectedAsync = socket =>
            {
                if (Interlocked.Increment(ref newConnections) == 1)
                {
                    oldConnected.TrySetResult(true);
                    return releaseOld.Task;
                }
                return Task.CompletedTask;
            };
            Task oldDelete = EmailService.DeleteEmailAsync("INBOX:7:11");
            await oldConnected.Task; // A consumed the Trash reply but cannot finish yet.
            AuthService.Reject(AuthService.Current); // A is rejected; B falls back immediately.
            await WaitForIdle(vm);
            releaseOld.SetResult(true);
            await oldDelete;
            StreamSocket.ConnectedAsync = null;
            Equal(second.Address, vm.AccountSubtitle, "Rejected account remained in the header");
            Equal("INBOX:7:22", vm.Emails.Single().Id, "A rows survived fallback or B did not reload");
            Assert(!vm.Emails.Any(row => row.Id == "INBOX:7:11"), "A completion altered B rows");
            Equal(revision, EmailService.Revision, "A completion incremented B's revision");
            Assert(completions.All(args => args.AccountKey != first.Key),
                "A completion raised a mutation into the active account scope");

            StreamSocket.DelayMilliseconds = 0;
            Reply(Open() + "* 1 FETCH (UID 22)\r\nA3 OK fetch\r\nA4 OK stored\r\n");
            await EmailService.MarkReadAsync("INBOX:7:22", CancellationToken.None);
            await vm.FlushPreviewCacheAsync();
            var secondDisk = await PreviewCacheService.LoadAsync(second.Key, "INBOX", "primary");
            Assert(secondDisk.Emails.Single().IsRead, "Successful account-scoped read was not persisted");
            Equal(1, completions.Count(args => args.AccountKey == second.Key && args.Kind == EmailChangeKind.Read),
                "B read completion missing or duplicated");
            vm.Deactivate();
        }
        finally
        {
            vm.Deactivate();
            EmailService.EmailChanged -= handler;
            StreamSocket.DelayMilliseconds = 0;
            AppStrings.Current.SetLanguage("en");
            await ResetAccounts();
        }
    }

    private static async Task ScopedMutationCases()
    {
        await SignIn();
        Reply(PreviewPage(Enumerable.Range(1, 26), Enumerable.Range(2, 25), 26));
        var vm = new MainPageViewModel();
        vm.Activate();
        await WaitForIdle(vm);
        Equal(25, vm.Emails.Count, "Mutation setup missing first page");
        Reply(Open() + "* 1 FETCH (UID 26)\r\nA3 OK fetch\r\nA4 OK stored\r\n");
        await EmailService.MarkReadAsync("INBOX:7:26", CancellationToken.None);
        await vm.FlushPreviewCacheAsync();
        var disk = await PreviewCacheService.LoadAsync(Account.Key, "INBOX", "primary");
        Assert(disk.Emails.First(row => row.Id == "INBOX:7:26").IsRead,
            "Read flag was not written to its first-page row");

        Reply("* OK ready\r\nA1 OK login\r\n* CAPABILITY IMAP4rev1 MOVE\r\nA2 OK capabilities\r\n" +
            "* LIST (\\Trash) \"/\" \"[Gmail]/Trash\"\r\nA3 OK list\r\n* OK [UIDVALIDITY 7]\r\n" +
            "A4 OK selected\r\nA5 OK moved\r\n");
        Reply(PreviewPage(new[] { 27 }.Concat(Enumerable.Range(1, 25)),
            new[] { 27 }.Concat(Enumerable.Range(2, 24)), 26));
        await EmailService.DeleteEmailAsync("INBOX:7:26");
        await WaitForIdle(vm);
        Equal(25, vm.Emails.Count, "Deletion did not backfill the first-page window");
        Equal("INBOX:7:27", vm.Emails.First().Id, "Deletion backfill used stale rows");
        Assert(!vm.Emails.Any(row => row.Id == "INBOX:7:26"), "Deleted row survived reconciliation");
        await vm.FlushPreviewCacheAsync();
        disk = await PreviewCacheService.LoadAsync(Account.Key, "INBOX", "primary");
        Equal(25, disk.Emails.Length, "Filtered deletion page was persisted instead of backfilled");
        Assert(!disk.Emails.Any(row => row.Id == "INBOX:7:26") &&
            disk.Emails.Any(row => row.Id == "INBOX:7:27"), "Disk kept a filtered/deleted snapshot");
        vm.Deactivate();
    }

    private static async Task FolderValidityResetCases()
    {
        await SignIn();
        Reply(PreviewPage(10));
        var vm = new MainPageViewModel();
        try { await CheckFolderResetAsync(vm); }
        finally { vm.Deactivate(); }
    }

    private static async Task CheckFolderResetAsync(MainPageViewModel vm)
    {
        vm.Activate();
        await WaitForIdle(vm);
        Reply(PreviewPage(20));
        vm.SelectedCategory = vm.Categories[1];
        await WaitForIdle(vm);
        vm.SelectedCategory = vm.Categories[0];
        int start = StreamSocket.Connections.Count;
        Reply(PreviewPage(11)); // selected primary, old generation
        Reply(Open(0).Replace("[UIDVALIDITY 7]", "[UIDVALIDITY 8]")); // speculative social discovers reset
        Reply(PreviewPage(12).Replace("[UIDVALIDITY 7]", "[UIDVALIDITY 8]")); // selected must come next
        Reply(PreviewPage(21).Replace("[UIDVALIDITY 7]", "[UIDVALIDITY 8]"));
        Reply(PreviewPage(22).Replace("[UIDVALIDITY 7]", "[UIDVALIDITY 8]"));
        Reply(PreviewPage(23).Replace("[UIDVALIDITY 7]", "[UIDVALIDITY 8]"));
        Reply(PreviewPage(24).Replace("[UIDVALIDITY 7]", "[UIDVALIDITY 8]"));
        vm.MarkInboxCategoriesDirty();
        await WaitUntil(() => StreamSocket.Connections.Count >= start + 7 && !vm.IsLoading,
            "all categories reconciled after UIDVALIDITY reset");
        var requests = StreamSocket.Connections.Skip(start).ToArray();
        Equal(7, requests.Length, "Cross-category reset did not perform selected-first reconciliation");
        string[] order = { "primary", "social", "primary", "social", "promotions", "updates", "forums" };
        for (int i = 0; i < order.Length; i++)
        {
            if (i == 1)
            {
                Assert(requests[i].Written.Contains("EXAMINE") && !requests[i].Written.Contains("UID SEARCH"),
                    "Empty speculative reset did not examine the folder");
                continue;
            }
            Assert(requests[i].Written.Contains("category:" + order[i]), "UID reset request order at " + i);
        }
        Equal("INBOX:8:12", vm.Categories[0].Emails.Single().Id, "Old selected rows survived folder reset");
        Equal("INBOX:8:21", vm.Categories[1].Emails.Single().Id, "Non-selected category was not reset/reloaded");
        Assert(vm.Categories[0].Emails.Concat(vm.Categories[1].Emails).All(row => !row.Id.StartsWith("INBOX:7:")),
            "Previous UIDVALIDITY rows remain in session");
        var primaryDisk = await PreviewCacheService.LoadAsync(Account.Key, "INBOX", "primary");
        var socialDisk = await PreviewCacheService.LoadAsync(Account.Key, "INBOX", "social");
        Equal("INBOX:8:12", primaryDisk.Emails.Single().Id, "Old selected generation reached disk");
        Equal("INBOX:8:21", socialDisk.Emails.Single().Id, "Old speculative generation reached disk");

        // Empty pages carry UIDVALIDITY too: they must reset all categories rather
        // than retaining old rows because no message ID was available to parse.
        Reply(Open(0).Replace("[UIDVALIDITY 7]", "[UIDVALIDITY 9]"));
        for (int i = 0; i < 4; i++) Reply(Open(0).Replace("[UIDVALIDITY 7]", "[UIDVALIDITY 9]"));
        await vm.LoadEmailsAsync();
        await WaitForIdle(vm);
        Assert(vm.Categories.All(category => category.Emails.Count == 0),
            "Empty UIDVALIDITY reset retained a category's old rows");
        primaryDisk = await PreviewCacheService.LoadAsync(Account.Key, "INBOX", "primary");
        socialDisk = await PreviewCacheService.LoadAsync(Account.Key, "INBOX", "social");
        Assert(primaryDisk.UidValidity == "9" && socialDisk.UidValidity == "9" &&
            primaryDisk.Emails.Length == 0 && socialDisk.Emails.Length == 0,
            "Empty reset did not persist the new folder generation");
    }

    private static async Task PreviewGenerationOrderingCases()
    {
        const string account = "cache-a@example.com";
        PreviewCacheSnapshot Snapshot(int uid) => new PreviewCacheSnapshot
        {
            Emails = new[] { new Email { Id = "INBOX:7:" + uid } },
            UidValidity = "7",
            FirstPageCursor = "INBOX:7:" + uid,
            LastSuccessfulSyncUtc = DateTime.UtcNow
        };
        await PreviewCacheService.SaveAsync(account, "INBOX", "primary", Snapshot(1));
        var entered = new ManualResetEventSlim(false);
        var release = new ManualResetEventSlim(false);
        int blockedThread = 0;
        StorageFolder.BeforePathAccess = () =>
        {
            if (Interlocked.CompareExchange(ref blockedThread, Thread.CurrentThread.ManagedThreadId, 0) == 0)
            {
                entered.Set();
                release.Wait();
            }
        };
        Task staleSave = Task.Run(() => PreviewCacheService.SaveAsync(account, "INBOX", "primary", Snapshot(2)));
        Assert(entered.Wait(2000), "Save did not reach the delayed path gate");
        Task delete = Task.Run(() => PreviewCacheService.DeleteAsync(account, "INBOX", "primary"));
        await Task.Delay(80);
        Assert(!delete.IsCompleted, "Pre-delete save/delete registration was not invocation ordered");
        release.Set();
        StorageFolder.BeforePathAccess = null;
        await Task.WhenAll(staleSave, delete);
        Assert(await PreviewCacheService.LoadAsync(account, "INBOX", "primary") == null,
            "Pre-delete save recreated a deleted mailbox cache");

        // Delay account enumeration while a stale account save and a legitimate
        // post-delete/re-add save are both pending. Only the latter may survive.
        await PreviewCacheService.SaveAsync(account, "INBOX", "primary", Snapshot(3));
        var enumerationStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var enumerationRelease = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        StorageFolder.BeforeGetFilesAsync = () =>
        {
            enumerationStarted.TrySetResult(true);
            return enumerationRelease.Task;
        };
        Task oldSave = PreviewCacheService.SaveAsync(account, "INBOX", "primary", Snapshot(4));
        Task accountDelete = PreviewCacheService.DeleteAccountAsync(account);
        await enumerationStarted.Task;
        Task readdedSave = PreviewCacheService.SaveAsync(account, "INBOX", "primary", Snapshot(5));
        await Task.Delay(60);
        Assert(!readdedSave.IsCompleted, "Re-add save overtook delayed account deletion");
        enumerationRelease.SetResult(true);
        StorageFolder.BeforeGetFilesAsync = null;
        await Task.WhenAll(oldSave, accountDelete, readdedSave);
        var loaded = await PreviewCacheService.LoadAsync(account, "INBOX", "primary");
        Assert(loaded != null && loaded.Emails.Single().Id == "INBOX:7:5",
            "Pre-delete save won or legitimate account re-add was tombstoned; actual=" +
            (loaded == null ? "null" : loaded.Emails.Single().Id));

        // F1: hold an unrelated account operation, then register UID delete,
        // new-generation save, and load. The load must queue behind both rather
        // than reading the old file and invalidating/deleting the new ticket.
        await PreviewCacheService.SaveAsync(account, "INBOX", "primary", Snapshot(6));
        await PreviewCacheService.SaveAsync(account, "INBOX", "social", Snapshot(6));
        var replaceStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var replaceRelease = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int replacements = 0;
        StorageFile.BeforeCopyAndReplaceAsync = file =>
        {
            if (Interlocked.Increment(ref replacements) == 1)
            {
                replaceStarted.TrySetResult(true);
                return replaceRelease.Task;
            }
            return Task.CompletedTask;
        };
        Task blocker = PreviewCacheService.SaveAsync(account, "INBOX", "social", Snapshot(7));
        await replaceStarted.Task;
        Task uidDelete = PreviewCacheService.DeleteAsync(account, "INBOX", "primary");
        var newGeneration = Snapshot(8);
        newGeneration.UidValidity = "8";
        newGeneration.FirstPageCursor = "INBOX:8:8";
        newGeneration.Emails[0].Id = "INBOX:8:8";
        Task newSave = PreviewCacheService.SaveAsync(account, "INBOX", "primary", newGeneration);
        Task<PreviewCacheSnapshot> orderedLoad = PreviewCacheService.LoadAsync(
            account, "INBOX", "primary", "8");
        await Task.Delay(60);
        Assert(!orderedLoad.IsCompleted, "Load overtook queued UID delete/new-generation save");
        replaceRelease.SetResult(true);
        StorageFile.BeforeCopyAndReplaceAsync = null;
        await Task.WhenAll(blocker, uidDelete, newSave, orderedLoad);
        loaded = await orderedLoad;
        Assert(loaded != null && loaded.UidValidity == "8" &&
            loaded.Emails.Single().Id == "INBOX:8:8",
            "Restore invalidated or deleted the newer registered generation");
    }

    private static async Task RestoreAndDeactivationCases()
    {
        await SignIn();
        for (int i = 0; i < 5; i++)
        {
            string category = new[] { "primary", "social", "promotions", "updates", "forums" }[i];
            string cachedId = "INBOX:7:" + (i == 0 ? 99 : 101 + i);
            await PreviewCacheService.SaveAsync(Account.Key, "INBOX", category, new PreviewCacheSnapshot
            {
                Emails = new[] { new Email { Id = cachedId } },
                UidValidity = "7",
                FirstPageCursor = cachedId,
                LastSuccessfulSyncUtc = DateTime.UtcNow,
                ScrollAnchorId = i == 0 ? cachedId : null,
                ScrollAnchorTop = i == 0 ? 12 : 0,
                ScrollVerticalOffset = i == 0 ? 345 : 0
            });
        }
        int reads = 0, insideRead = 0, maxReads = 0;
        var firstRead = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRead = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        StorageFile.BeforeOpenReadAsync = async file =>
        {
            int number = Interlocked.Increment(ref reads);
            int concurrent = Interlocked.Increment(ref insideRead);
            if (concurrent > maxReads) maxReads = concurrent;
            if (number == 1)
            {
                firstRead.TrySetResult(true);
                await releaseRead.Task;
            }
            await Task.Delay(5);
            Interlocked.Decrement(ref insideRead);
        };
        Reply(PreviewPage(99));
        var vm = new MainPageViewModel();
        var stableCollection = vm.Categories[0].Emails;
        vm.Activate();
        await Task.WhenAny(firstRead.Task, Task.Delay(2000));
        Assert(firstRead.Task.IsCompleted, "Selected cache restore did not start");
        await WaitForIdle(vm); // Must not wait for the blocked disk read.
        Equal("INBOX:7:99", vm.Emails.Single().Id, "Blocked disk restore delayed active IMAP");
        Equal(1, reads, "Other category reads started before the selected restore");
        releaseRead.SetResult(true);
        await Until(() => reads == 5);
        StorageFile.BeforeOpenReadAsync = null;
        Equal(1, maxReads, "Category disk reads were not strictly sequential");
        Equal("INBOX:7:99", vm.Emails.Single().Id, "Late restore overwrote the network generation");
        Assert(vm.SelectedCategory.ScrollAnchorId == null, "Disk restore revived an old scroll session");
        Equal(0d, vm.SelectedCategory.ScrollVerticalOffset, "Disk restore changed session offset");
        Assert(ReferenceEquals(stableCollection, vm.Emails), "Late scroll restore replaced collection identity");
        vm.Deactivate();

        await PreviewCacheService.DeleteAccountAsync(Account.Key);
        Reply(PreviewPage(Enumerable.Range(1, 200), Enumerable.Range(176, 25), 200));
        vm = new MainPageViewModel();
        vm.Activate();
        await WaitForIdle(vm);
        vm.SelectedCategory.ScrollAnchorId = "INBOX:7:180";
        vm.SelectedCategory.ScrollAnchorTop = 15;
        vm.SelectedCategory.ScrollVerticalOffset = 400;
        Reply(PreviewPage(150));
        vm.SelectedCategory = vm.Categories[1];
        await WaitForIdle(vm);
        PreviewCacheSnapshot outgoing = null;
        for (int i = 0; i < 50 && outgoing?.ScrollAnchorId != "INBOX:7:180"; i++)
        {
            outgoing = await PreviewCacheService.LoadAsync(Account.Key, "INBOX", "primary");
            if (outgoing?.ScrollAnchorId != "INBOX:7:180") await Task.Delay(10);
        }
        Assert(outgoing != null && outgoing.ScrollAnchorTop == 15 && outgoing.ScrollVerticalOffset == 400,
            "Outgoing category scroll metadata was not persisted");
        vm.SelectedCategory.ScrollAnchorId = "INBOX:7:150";
        vm.SelectedCategory.ScrollAnchorTop = 8;
        vm.SelectedCategory.ScrollVerticalOffset = 200;
        vm.SelectedCategory = vm.Categories[0];
        for (int uid = 175; uid >= 76; uid--) vm.Emails.Add(new Email { Id = "INBOX:7:" + uid });
        Equal(125, vm.Emails.Count, "Deactivation setup did not exceed the inactive bound");
        vm.SelectedCategory.ScrollAnchorId = "INBOX:7:91"; // Outside retained 100.
        vm.SelectedCategory.ScrollVerticalOffset = 900;
        vm.Deactivate();
        Equal(100, vm.Categories[0].Emails.Count, "Deactivate did not enforce the inactive bound");
        Assert(vm.Categories[0].HasMore && vm.Categories[0].ScrollAnchorId == null,
            "Deactivate trimming lost continuation or retained a dangling anchor");
        await vm.FlushPreviewCacheAsync();
        outgoing = await PreviewCacheService.LoadAsync(Account.Key, "INBOX", "primary");
        Equal(25, outgoing.Emails.Length, "Deactivation wrote older session rows to disk");
        Equal("INBOX:7:176", outgoing.FirstPageCursor, "Deactivation changed the disk cursor");
        var social = await PreviewCacheService.LoadAsync(Account.Key, "INBOX", "social");
        Equal("INBOX:7:150", social.ScrollAnchorId, "Non-selected outgoing anchor was not flushed");
        Reply(PreviewPage(Enumerable.Range(1, 100), Enumerable.Range(76, 25), 200));
        vm.Activate();
        await vm.LoadMoreAsync();
        Assert(StreamSocket.Connections.Last().Written.Contains("UID SEARCH UID 1:100"),
            "Deactivate retained a cursor beyond the trimmed session rows");
        Equal(100, vm.Emails.Count, "Trimmed continuation exceeded the selected bound");
        Equal("INBOX:7:175", vm.Emails.First().Id, "Trimmed continuation discarded the wrong rows");
        Equal("INBOX:7:76", vm.Emails.Last().Id, "Trimmed continuation did not advance to older rows");
        vm.Deactivate();
    }

    private static async Task FolderDeactivationBoundCases()
    {
        await SignIn();
        Reply(SentPreviewPage(Enumerable.Range(1, 200), Enumerable.Range(176, 25), 200));
        // Select SENT before activation so no INBOX request is made.
        var vm = new MainPageViewModel();
        vm.SelectedFolder = vm.Folders[1];
        vm.Activate();
        await WaitForIdle(vm);
        Equal(25, vm.Emails.Count, "SENT setup missing first page");
        for (int uid = 175; uid >= 76; uid--) vm.Emails.Add(new Email { Id = "SENT:7:" + uid });
        Equal(125, vm.Emails.Count, "SENT setup did not exceed 100 rows");
        vm.Deactivate();
        Equal(100, vm.Emails.Count, "Non-INBOX collection was not bounded on Deactivate");
        Assert(vm.HasMore, "Non-INBOX trimming lost continuation");
        Reply(SentPreviewPage(Enumerable.Range(1, 100), Enumerable.Range(76, 25), 200));
        vm.Activate();
        await vm.LoadMoreAsync();
        Assert(StreamSocket.Connections.Last().Written.Contains("UID SEARCH UID 1:100"),
            "Non-INBOX cursor did not move to the retained 100th row");
        Equal(100, vm.Emails.Count, "Non-INBOX continuation exceeded the selected bound");
        Equal("SENT:7:175", vm.Emails.First().Id, "Non-INBOX continuation discarded the wrong rows");
        Equal("SENT:7:76", vm.Emails.Last().Id, "Non-INBOX continuation did not advance to older rows");
        vm.Deactivate();
    }

    private static async Task AppendUidValidityRecoveryCases()
    {
        await SignIn();
        Reply(PreviewPage(Enumerable.Range(1, 26), Enumerable.Range(2, 25), 26));
        var vm = new MainPageViewModel();
        vm.Activate();
        await WaitForIdle(vm);
        Assert(vm.HasMore, "Append recovery setup lacks an older page");
        int start = StreamSocket.Connections.Count;
        // The empty response still reports UIDVALIDITY 8. The old cursor is
        // rejected, then the VM must automatically fetch a first page in 8.
        Reply(Open(0).Replace("[UIDVALIDITY 7]", "[UIDVALIDITY 8]"));
        Reply(PreviewPage(80).Replace("[UIDVALIDITY 7]", "[UIDVALIDITY 8]"));
        for (int i = 0; i < 4; i++) Reply(Open(0).Replace("[UIDVALIDITY 7]", "[UIDVALIDITY 8]"));
        await vm.LoadMoreAsync();
        await WaitForIdle(vm);
        Equal("INBOX:8:80", vm.Emails.Single().Id, "Append UID reset dead-ended without first-page recovery");
        Assert(vm.LastError == null && !vm.Emails.Any(row => row.Id.StartsWith("INBOX:7:")),
            "Append UID reset retained an error or obsolete rows");
        Assert(StreamSocket.Connections.Skip(start).Any(connection => connection.Written.Contains("category:primary") &&
            connection.Written.Contains("UID SEARCH ALL")), "Recovery did not issue an automatic first-page request");
        await vm.FlushPreviewCacheAsync();
        var disk = await PreviewCacheService.LoadAsync(Account.Key, "INBOX", "primary");
        Equal("8", disk.UidValidity, "Recovered folder generation was not persisted");
        vm.Deactivate();
    }

    private static async Task DirtyDeletionRestartCases()
    {
        await SignIn();
        Reply(PreviewPage(Enumerable.Range(1, 26), Enumerable.Range(2, 25), 26));
        var vm = new MainPageViewModel();
        vm.Activate();
        await WaitForIdle(vm);
        Reply("* OK ready\r\nA1 OK login\r\n* CAPABILITY IMAP4rev1 MOVE\r\nA2 OK capabilities\r\n" +
            "* LIST (\\Trash) \"/\" \"[Gmail]/Trash\"\r\nA3 OK list\r\n* OK [UIDVALIDITY 7]\r\n" +
            "A4 OK selected\r\nA5 OK moved\r\n");
        // No backfill reply: termination follows successful local Trash with a
        // dirty original server window and a durable purge marker.
        await EmailService.DeleteEmailAsync("INBOX:7:26");
        await WaitForIdle(vm);
        Equal(24, vm.Emails.Count, "Local Trash did not remove the visible row");
        await vm.FlushPreviewCacheAsync();
        var disk = await PreviewCacheService.LoadAsync(Account.Key, "INBOX", "primary");
        Equal(25, disk.Emails.Length, "Deletion persisted a filtered page instead of the original window");
        Assert(disk.NeedsReconciliation && disk.PurgedIds.SequenceEqual(new[] { "INBOX:7:26" }) &&
            disk.Emails.Any(row => row.Id == "INBOX:7:26"), "Dirty/purge marker was not durable");
        vm.Deactivate();

        StreamSocket.DelayMilliseconds = 100;
        Reply(PreviewPage(new[] { 27 }.Concat(Enumerable.Range(1, 25)),
            new[] { 27 }.Concat(Enumerable.Range(2, 24)), 26));
        var restarted = new MainPageViewModel();
        restarted.Activate();
        await Until(() => restarted.Emails.Count == 24);
        Assert(!restarted.Emails.Any(row => row.Id == "INBOX:7:26") && restarted.IsLoading,
            "Restart resurrected a purged ID or treated the dirty snapshot as fresh");
        await WaitForIdle(restarted);
        Equal(25, restarted.Emails.Count, "Dirty restart did not backfill its first page");
        Assert(!restarted.Emails.Any(row => row.Id == "INBOX:7:26") &&
            restarted.Emails.Any(row => row.Id == "INBOX:7:27"), "Restart reconciliation kept stale rows");
        await restarted.FlushPreviewCacheAsync();
        disk = await PreviewCacheService.LoadAsync(Account.Key, "INBOX", "primary");
        Assert(!disk.NeedsReconciliation && disk.PurgedIds.Length == 0 && disk.Emails.Length == 25 &&
            !disk.Emails.Any(row => row.Id == "INBOX:7:26"), "Successful backfill did not clear purge markers");
        restarted.Deactivate();
        StreamSocket.DelayMilliseconds = 0;
    }

    private static async Task AccountPurgeIntegrationCases()
    {
        await ResetAccounts();
        var first = new MailAccount("first@example.com", "aaaaaaaaaaaaaaaa");
        var second = new MailAccount("second@example.com", "bbbbbbbbbbbbbbbb");
        PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", first.Address, first.Password));
        PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", second.Address, second.Password));
        AccountStore.SetActiveAddress(second.Address);
        await AuthService.InitializeAsync();
        PreviewCacheSnapshot Snapshot(int uid) => new PreviewCacheSnapshot
        {
            Emails = new[] { new Email { Id = "INBOX:7:" + uid } },
            UidValidity = "7",
            FirstPageCursor = "INBOX:7:" + uid,
            LastSuccessfulSyncUtc = DateTime.UtcNow
        };
        var document = await MessageDocument.CreateAsync(CancellationToken.None, new ProgressLog());
        try
        {
            // A session captured for second must not issue its old ID after the
            // active account changes, even before any cache/network bytes move.
            var load = EmailService.BeginDocumentLoad("INBOX:7:2");
            await AuthService.SwitchAccountAsync(first.Address);
            int connections = StreamSocket.Connections.Count;
            await Throws<MessageAccountChangedException>(() =>
                EmailService.LoadDocumentAsync(load, document, CancellationToken.None));
            Equal(connections, StreamSocket.Connections.Count, "Obsolete account session opened IMAP");
            await AuthService.SwitchAccountAsync(second.Address);

            byte[] bytes = Encoding.Latin1.GetBytes(Part("account purge"));
            await document.AppendAsync(bytes, bytes.Length);
            document.Finish();
            await MessageCacheService.StoreAsync(first.Key, "INBOX:7:1", document);
            await MessageCacheService.StoreAsync(second.Key, "INBOX:7:2", document);
            await PreviewCacheService.SaveAsync(first.Key, "INBOX", "primary", Snapshot(1));
            await PreviewCacheService.SaveAsync(second.Key, "INBOX", "primary", Snapshot(2));
            Assert(await AuthService.RemoveSavedAccountAsync(first.Address), "Inactive account removal failed");
            Assert(await PreviewCacheService.LoadAsync(first.Key, "INBOX", "primary") == null,
                "AuthService removal did not purge the removed account cache");
            Assert((await PreviewCacheService.LoadAsync(second.Key, "INBOX", "primary")) != null,
                "AuthService removal purged the fallback account cache");
            Assert(await MessageCacheService.TryGetCachedAsync(first.Key, "INBOX:7:1") == null,
                "AuthService removal retained the removed account's full message");
            Assert(await MessageCacheService.TryGetCachedAsync(second.Key, "INBOX:7:2") != null,
                "AuthService removal purged the fallback account's full message");
        }
        finally
        {
            await document.DeleteAsync();
            await ResetAccounts();
        }
    }

    private static async Task NewMailNoticeCases()
    {
        await SignIn();
        Reply(PreviewPage(1));
        var vm = new MainPageViewModel();
        try
        {
            vm.Activate(); await WaitForIdle(vm);
            Reply(PreviewPage(2));
            vm.SelectedCategory = vm.Categories[1]; await WaitForIdle(vm);
            GoalDSaveBaseline(Account.Key, 0, highWater: 2, notified: 2);
            Reply(Open(1) + StatusLine(1, 4) + "* SEARCH 3\r\nA4 OK search\r\n" +
                HeaderFetch(SyncHeader("Sender <sender@example.com>", "New arrival"), uid: 3) + "A5 OK fetch\r\n");
            await MailSyncService.RequestAsync(MailSyncTrigger.Foreground, MailSyncScope.ActiveOnly,
                Account.Key, CancellationToken.None);
            Assert(vm.HasNewMailNotice, "New mail in another category was invisible");
            Equal(AppStrings.Current.NewMailNotice, vm.HeaderSubtitle, "Arrival did not replace account subtitle");
            Equal(Account.Address, vm.AccountSubtitle, "Temporary status changed the account identity");
            Equal("social", vm.SelectedCategory.Id, "Arrival changed the selected category");
            await Task.Delay(6200);
            Assert(!vm.HasNewMailNotice, "Temporary status did not expire");
            Equal(vm.AccountSubtitle, vm.HeaderSubtitle, "Account email did not return after notice");
            Equal("social", vm.SelectedCategory.Id, "Status expiration changed category");
            SyncStateStore.SetNotificationRetry(Account.Key, "7", 3);
            Reply(Open(1) + StatusLine(1, 4) + "* SEARCH 3\r\nA4 OK search\r\n" +
                HeaderFetch(SyncHeader("Sender <sender@example.com>", "New arrival"), uid: 3) + "A5 OK fetch\r\n");
            var retry = await MailSyncService.RequestAsync(MailSyncTrigger.Foreground, MailSyncScope.ActiveOnly,
                Account.Key, CancellationToken.None);
            Assert(!retry.ResultFor(Account.Key).HasNewArrivals && !vm.HasNewMailNotice,
                "Blocked notification retry announced the old message as new again");
        }
        finally { vm.Deactivate(); await ResetAccounts(); }
    }

    private static async Task ScrollSessionCases()
    {
        await SignIn();
        Reply(PreviewPage(10));
        var vm = new MainPageViewModel();
        vm.Activate(); await WaitForIdle(vm);
        vm.SelectedCategory.ScrollAnchorId = "INBOX:7:10";
        vm.SelectedCategory.ScrollVerticalOffset = 100;
        int version = vm.ScrollContextVersion;
        var bookmark = new ReaderBookmark(vm.SelectedCategory, version, "INBOX:7:10", 135.5, 725);
        vm.Deactivate(); vm.Activate();
        Equal(version, vm.ScrollContextVersion, "Reader return reset scroll context");
        Equal("INBOX:7:10", vm.SelectedCategory.ScrollAnchorId, "Reader return lost anchor");
        vm.SelectedCategory.ResetScrollPosition(); // Simulate native list teardown.
        Assert(!bookmark.TryRestore(vm.Categories[1], version), "Bookmark crossed categories");
        Assert(bookmark.TryRestore(vm.SelectedCategory, version), "Reader bookmark was lost");
        Equal(135.5, vm.SelectedCategory.ScrollAnchorTop, "Tapped row lost its on-screen position");
        Equal(725.0, vm.SelectedCategory.ScrollVerticalOffset, "Reader fallback offset lost");
        Reply(PreviewPage(10));
        vm.RefreshCommand.Execute(null); await WaitForIdle(vm);
        Assert(!bookmark.TryRestore(vm.SelectedCategory, vm.ScrollContextVersion), "Stale bookmark survived refresh");
        Assert(vm.ScrollContextVersion > version && vm.SelectedCategory.ScrollAnchorId == null,
            "Explicit refresh did not reset scroll");
        vm.Deactivate();
    }

    private static Task NotificationStatusResourceCases()
    {
        string root = Path.Combine(Root(), "src/UwpApp/Views");
        string source = File.ReadAllText(Path.Combine(root, "SettingsPage.xaml.cs"));
        Assert(!source.Contains("Resources["), "Notification status still indexes page-only resources");
        var xaml = XDocument.Load(Path.Combine(root, "SettingsPage.xaml"));
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var error = xaml.Descendants().Single(e => (string)e.Attribute(x + "Name") == "TestNotificationErrorText");
        Equal("{ThemeResource AppErrorTextBrush}", (string)error.Attribute("Foreground"), "Error status lost theme resolution");
        MailNotificationService.SetAppForeground(true);
        Assert(MailNotificationService.IsAppForeground(), "Captured visible state missing");
        MailNotificationService.SetAppForeground(false);
        Assert(!MailNotificationService.IsAppForeground(), "Captured hidden state missing");
        return Task.CompletedTask;
    }

    private static Task CategoryScrollSourceCases()
    {
        string app = Path.Combine(Root(), "src/UwpApp");
        string readerMarkup = File.ReadAllText(Path.Combine(app, "Views/EmailDetailPage.xaml"));
        string listMarkup = File.ReadAllText(Path.Combine(app, "Views/MainPage.xaml"));
        Assert(!readerMarkup.Contains("ReturnToTopButton") && listMarkup.Contains("ReturnToTopButton"),
            "Floating top button must belong to the mailbox list");
        string view = File.ReadAllText(Path.Combine(app, "Views/MainPage.xaml.cs"));
        string xaml = File.ReadAllText(Path.Combine(app, "Views/MainPage.xaml"));
        Assert(view.Contains("ScrollAnchorId") && view.Contains("ScrollAnchorTop") &&
            view.Contains("ContainerFromIndex") && view.Contains("ScrollIntoView") && view.Contains("ChangeView"),
            "Stable message anchor and pixel restoration are not both implemented");
        Assert(view.Contains("MailboxPivot_SelectionChanged") && view.Contains("MailboxList_Unloaded") &&
            view.Contains("OnNavigatedFrom") && view.Contains("LayoutUpdated"),
            "Pivot recycling or Back navigation is disconnected from scroll state");
        Assert(xaml.Contains("ItemsUpdatingScrollMode=\"KeepItemsInView\"") &&
            xaml.Contains("LayoutUpdated=\"MailboxList_LayoutUpdated\""),
            "Virtualized list is not configured to retain its visible items");
        Assert(!view.Contains("DispatcherTimer"), "Scroll restoration races layout with an arbitrary timer");
        Assert(view.Contains("_vm.NewestRowInsertedAtTop += OnNewestRowInsertedAtTop") &&
            MethodBody(view, "private void OnNewestRowInsertedAtTop(").Contains("PrepareRestore(state)"),
            "A new first message must be shown after layout if the list was at the top");
        string reset = MethodBody(view, "private void ResetStaleScrollViewer(");
        Assert(reset.Contains("DetachScrollViewer(state)") && !reset.Contains("RestorePending = false") &&
            !reset.Contains("CompleteRestore") && !reset.Contains("ScrollAnchorId =") &&
            !reset.Contains("ScrollAnchorTop =") && !reset.Contains("ScrollVerticalOffset ="),
            "Stale viewer reset must detach/retry without erasing the saved category anchor");
        string tryRestore = MethodBody(view, "private void TryRestore(");
        string fallback = MethodBody(view, "private void RestoreVerticalFallback(");
        Assert(tryRestore.Contains("SafeVisualTree.TryChangeView") &&
            tryRestore.Contains("ScrollAnchorIntoView") &&
            tryRestore.Contains("if (!applied)") && tryRestore.Contains("ResetStaleScrollViewer(state)") &&
            fallback.Contains("SafeVisualTree.TryChangeView") &&
            fallback.Contains("if (!applied)") && fallback.Contains("ResetStaleScrollViewer(state)"),
            "ScrollIntoView/ChangeView failures must detach the stale viewer and retry");
        string detach = MethodBody(view, "private void DetachScrollViewer(");
        Assert(detach.Contains("catch (ArgumentException)") &&
            detach.Contains("catch (InvalidOperationException)") && detach.Contains("catch (COMException)") &&
            detach.IndexOf("state.Scroll = null", StringComparison.Ordinal) >= 0,
            "Stale native detach must be guarded and always clear the managed reference");
        string ensure = MethodBody(view, "private CategoryListState EnsureListState(");
        int unsubscribe = ensure.IndexOf("scroll.ViewChanged -= MailboxScroll_ViewChanged", StringComparison.Ordinal);
        int subscribe = ensure.IndexOf("scroll.ViewChanged += MailboxScroll_ViewChanged", StringComparison.Ordinal);
        Assert(ensure.Contains("!ReferenceEquals(state.Scroll, scroll)") &&
            unsubscribe >= 0 && subscribe > unsubscribe,
            "ScrollViewer reattachment must remain idempotent without duplicate handlers");
        return Task.CompletedTask;
    }

    private static Task CategoryScrollVisualTreeCases()
    {
        Windows.UI.Xaml.Media.VisualTreeHelper.ResetForTests();
        var root = new Windows.UI.Xaml.DependencyObject();
        var branch = new Windows.UI.Xaml.DependencyObject();
        var expected = new Windows.UI.Xaml.Controls.ScrollViewer();
        try
        {
            Assert(SafeVisualTree.FindScrollViewer(null) == null,
                "Null list/root must be a harmless startup layout pass");

            // This exact input made the former recursive path call
            // GetChildrenCount(null) and throw NullReferenceException.
            Windows.UI.Xaml.Media.VisualTreeHelper.SetChildren(root,
                new Windows.UI.Xaml.DependencyObject[] { null });
            Assert(SafeVisualTree.FindScrollViewer(root) == null,
                "A transient null Pivot child must be skipped");

            Windows.UI.Xaml.Media.VisualTreeHelper.SetChildren(root,
                new Windows.UI.Xaml.DependencyObject[] { null, branch });
            Windows.UI.Xaml.Media.VisualTreeHelper.SetChildren(branch,
                new Windows.UI.Xaml.DependencyObject[] { null, expected });
            Assert(ReferenceEquals(expected, SafeVisualTree.FindScrollViewer(root)),
                "Safe traversal must still find the nested list ScrollViewer");

            Windows.UI.Xaml.Media.VisualTreeHelper.SetChildren(root,
                new Windows.UI.Xaml.DependencyObject[] { branch, expected });
            Windows.UI.Xaml.Media.VisualTreeHelper.MarkDetached(branch);
            Assert(ReferenceEquals(expected, SafeVisualTree.FindScrollViewer(root)),
                "A detached branch must not hide a later valid ScrollViewer");

            Windows.UI.Xaml.Media.VisualTreeHelper.NextChildrenCountFailure =
                new global::System.Runtime.InteropServices.COMException("Invalid native visual");
            Assert(SafeVisualTree.FindScrollViewer(root) == null,
                "An invalidated native root must end only this layout pass");

            Windows.UI.Xaml.Media.VisualTreeHelper.NextGetChildFailure =
                new ArgumentException("Visual tree changed during layout");
            Assert(SafeVisualTree.FindScrollViewer(root) == null,
                "A child invalidated after GetChildrenCount must be harmless");

            // Scroll restoration guards go beyond traversal: native presenter
            // failure is distinct from a legitimate ChangeView(false), so the
            // caller can detach/retry instead of completing with a wrong anchor.
            var list = new Windows.UI.Xaml.Controls.ListView();
            Assert(SafeVisualTree.TryScrollIntoView(list, new object(),
                Windows.UI.Xaml.Controls.ScrollIntoViewAlignment.Leading),
                "Healthy ScrollIntoView was rejected");
            foreach (Exception failure in new Exception[]
            {
                new ArgumentException("stale presenter"),
                new InvalidOperationException("detached presenter"),
                new global::System.Runtime.InteropServices.COMException("invalid native presenter")
            })
            {
                list.ScrollIntoViewFailure = failure;
                Assert(!SafeVisualTree.TryScrollIntoView(list, new object(),
                    Windows.UI.Xaml.Controls.ScrollIntoViewAlignment.Leading),
                    "ScrollIntoView failure escaped its stale-viewer guard: " + failure.GetType().Name);
            }
            list.ScrollIntoViewFailure = null;
            Equal(4, list.ScrollIntoViewCalls, "ScrollIntoView guard skipped an operation attempt");

            var scroll = new Windows.UI.Xaml.Controls.ScrollViewer();
            scroll.ChangeViewResult = false;
            bool changed;
            Assert(SafeVisualTree.TryChangeView(scroll, null, 120, null, true, out changed) && !changed,
                "A real ChangeView(false) was mistaken for a stale native viewer");
            scroll.ChangeViewResult = true;
            Assert(SafeVisualTree.TryChangeView(scroll, null, 120, null, true, out changed) && changed,
                "Healthy ChangeView result was not preserved");
            foreach (Exception failure in new Exception[]
            {
                new ArgumentException("stale viewer"),
                new InvalidOperationException("detached viewer"),
                new global::System.Runtime.InteropServices.COMException("invalid native viewer")
            })
            {
                scroll.ChangeViewFailure = failure;
                changed = true;
                Assert(!SafeVisualTree.TryChangeView(scroll, null, 120, null, true, out changed) && !changed,
                    "ChangeView failure was not distinguished from its result: " + failure.GetType().Name);
            }
            scroll.ChangeViewFailure = null;
            Equal(5, scroll.ChangeViewCalls, "ChangeView guard skipped an operation attempt");
            return Task.CompletedTask;
        }
        finally { Windows.UI.Xaml.Media.VisualTreeHelper.ResetForTests(); }
    }

    private static async Task ReaderCases()
    {
        await SignIn();
        int accountConnections = StreamSocket.Connections.Count;
        await Throws<MessageAccountChangedException>(() =>
        {
            EmailService.BeginDocumentLoad("INBOX:7:9", "wrong-account@example.com");
            return Task.CompletedTask;
        });
        Equal(accountConnections, StreamSocket.Connections.Count,
            "Wrong-account reader reached the network before identity validation");
        string detailSource = File.ReadAllText(Path.Combine(Root(), "src/UwpApp/ViewModels/EmailDetailViewModel.cs"));
        foreach (string signature in new[] { "private async Task SaveAsync(", "private async Task OpenAttachmentAsync(" })
        {
            string operation = MethodBody(detailSource, signature);
            Assert(!operation.Contains("ConfigureAwait(false)") && operation.Contains("IsFileSessionCurrent(session)"),
                "Attachment operation lost UI affinity or session revalidation: " + signature);
        }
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
        Assert(vm.NextPageCommand.CanExecute(null) && vm.ShowPageControls, "Next page not enabled");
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
        await vm.ReturnToTopAsync();
        Equal(4, changes, "Return to top did not notify the scroll host");
        Equal(MessageDocument.PageChars, vm.PageBody.Length, "Return to top did not load the first page");
        Assert(!vm.PreviousPageCommand.CanExecute(null), "Return to top retained the old page index");
        await vm.CloseAsync();
        Assert(!vm.SaveOriginalCommand.CanExecute(null) && !vm.RetryCommand.CanExecute(null), "Closed reader commands enabled");

        vm = new EmailDetailViewModel();
        StreamSocket.DelayMilliseconds = 100; Reply(Open() + Fetch(body) + "A3 OK fetched\r\n");
        Task loading = vm.OpenAsync(email); vm.CancelLoadCommand.Execute(null); await loading;
        Assert(vm.CanRetry && !vm.IsLoading, "Reader cancellation not retryable");
        await vm.CloseAsync();
        await Task.Delay(120); StreamSocket.DelayMilliseconds = 0; StreamSocket.Replies.Clear();
        Assert(!Directory.GetDirectories(ApplicationData.Current.TemporaryFolder.Path, "reader-*").Any(), "Reader close leaked files");

        // Progressive HTML must accept an early session-bound readiness while
        // IsLoading is still true, wait for CID/relative images before Complete,
        // and keep UseHtml across the final same-path source update.
        string progressiveHtml = Part("<p>Progressive <b>HTML</b> body</p>" +
            "<img src='cid:logo%40mail' alt='Logo'><img src='photo.png' alt='Photo'>",
            "text/html; charset=utf-8");
        string filler = Convert.ToBase64String(Encoding.ASCII.GetBytes(new string('f', 56000)));
        string fillerPart = "Content-Type: application/octet-stream\r\nContent-Disposition: attachment; filename=\"filler.bin\"\r\nContent-Transfer-Encoding: base64\r\n\r\n" + filler;
        string cidPart = "Content-Type: image/png\r\nContent-ID: <logo@mail>\r\nContent-Disposition: inline; filename=\"logo.png\"\r\nContent-Transfer-Encoding: base64\r\n\r\nAQIDBA==";
        string relativePart = "Content-Type: image/png\r\nContent-Location: photo.png\r\nContent-Disposition: inline; filename=\"photo.png\"\r\nContent-Transfer-Encoding: base64\r\n\r\nBAUG";
        string progressiveMime = Multi(progressiveHtml, fillerPart, cidPart, relativePart)
            .Replace("multipart/alternative", "multipart/related");
        const int splitAt = 65536;
        Assert(progressiveMime.Length > splitAt, "Progressive fixture must span two download chunks");
        string firstChunk = progressiveMime.Substring(0, splitAt);
        string restChunk = progressiveMime.Substring(splitAt);
        var progressiveScript = new ScriptedStream(
            Open() + Fetch(firstChunk, 901, progressiveMime.Length, 0) + "A3 OK fetched\r\n");
        StreamSocket.ScriptedInputs.Enqueue(progressiveScript);
        var progressiveEmail = new Email { Id = "INBOX:7:901", Body = "preview", IsRead = true };
        var progressiveVm = new EmailDetailViewModel();
        var pathGate = new object();
        var pathChanges = new List<string>();
        progressiveVm.PropertyChanged += (sender, args) =>
        {
            if (args.PropertyName == nameof(EmailDetailViewModel.HtmlSourcePath))
                lock (pathGate) pathChanges.Add(progressiveVm.HtmlSourcePath);
        };
        try
        {
            Task progressiveLoad = progressiveVm.OpenAsync(progressiveEmail);
            await Until(() => progressiveVm.IsLoading && progressiveVm.HasHtmlSource && progressiveVm.BodyLines.Count > 0);
            Assert(progressiveVm.IsLoading, "Progressive HTML was expected while the later MIME parts were still downloading");
            object readableContent = EmailBodyPresenter.Build(progressiveVm.BodyLines, null);
            Assert(readableContent != null && progressiveVm.BodyLines.Any(line => line.Spans.Any(span => span.Text.Contains("Progressive"))),
                "Progressive readable text missing before HTML readiness");
            string progressivePath = progressiveVm.HtmlSourcePath;
            using (var presenter = new EmailHtmlPresenter(progressivePath, progressiveVm.FindHtmlImageAsync))
            {
                bool cleared = false;
                presenter.Ready += () =>
                {
                    if (progressiveVm.MarkHtmlReady())
                    {
                        readableContent = null;
                        cleared = true;
                    }
                };
                presenter.Load();
                presenter.View.RaiseLoaded();
                presenter.View.RaiseDomLoaded();
                Assert(progressiveVm.IsLoading, "HTML readiness did not fire while IsLoading was still true");
                Assert(cleared && progressiveVm.UseHtml && readableContent == null,
                    "Accepted progressive readiness did not select HTML and clear the readable fallback");
                Task<string> cidImage = progressiveVm.FindHtmlImageAsync("logo@mail", true, CancellationToken.None);
                Task<string> relativeImage = progressiveVm.FindHtmlImageAsync("photo.png", false, CancellationToken.None);
                Assert(!cidImage.IsCompleted && !relativeImage.IsCompleted,
                    "Progressive image lookup did not wait for the later MIME part");
                progressiveScript.Append(Fetch(restChunk, 901, progressiveMime.Length, splitAt) + "A4 OK fetched\r\n");
                await Until(() => cidImage.IsCompleted && relativeImage.IsCompleted);
                string cidPath = await cidImage;
                string relativePath = await relativeImage;
                Assert(cidPath != null && File.ReadAllBytes(cidPath).SequenceEqual(new byte[] { 1, 2, 3, 4 }),
                    "Progressive CID image did not resolve when its part arrived");
                Assert(relativePath != null && File.ReadAllBytes(relativePath).SequenceEqual(new byte[] { 4, 5, 6 }),
                    "Progressive relative image did not resolve when its part arrived");
                await progressiveLoad;
                Assert(!progressiveVm.IsLoading && progressiveVm.UseHtml,
                    "Final load completion reset the accepted progressive HTML representation");
                int changeCount;
                string changedPath;
                lock (pathGate)
                {
                    changeCount = pathChanges.Count;
                    changedPath = pathChanges.Count > 0 ? pathChanges[0] : null;
                }
                Equal(1, changeCount, "Progressive HtmlSourcePath notifications (duplicate navigation or session reset)");
                Equal(progressivePath, changedPath, "Final same-path source did not preserve the progressive HTML path");
                Equal(progressivePath, progressiveVm.HtmlSourcePath, "Final HTML path changed unexpectedly");
                Assert(progressiveVm.MarkHtmlReady() && progressiveVm.UseHtml,
                    "Same-path final readiness race cleared the selected HTML representation");
                progressiveVm.UseTextFallback();
                progressiveVm.UseTextFallback();
                Assert(progressiveVm.CanRestoreHtml && !progressiveVm.UseHtml, "Readable mode lost the original document");
                int beforeRestore = StreamSocket.Connections.Count;
                progressiveVm.RestoreHtmlView();
                Equal(progressivePath, progressiveVm.HtmlSourcePath, "Original view did not reuse the existing document");
                Assert(!progressiveVm.CanRestoreHtml && progressiveVm.MarkHtmlReady() && progressiveVm.UseHtml,
                    "Original view did not become available without reopening the message");
                Equal(beforeRestore, StreamSocket.Connections.Count, "Mode switch downloaded the message again");
            }
        }
        finally { await progressiveVm.CloseAsync(); }

        // Rejected readiness must leave readable fallback content intact, and a
        // pending image wait must stop on close/cancellation rather than hang.
        var pendingScript = new ScriptedStream(
            Open() + Fetch(firstChunk, 902, progressiveMime.Length, 0) + "A3 OK fetched\r\n");
        StreamSocket.ScriptedInputs.Enqueue(pendingScript);
        var pendingEmail = new Email { Id = "INBOX:7:902", Body = "preview", IsRead = true };
        var pendingVm = new EmailDetailViewModel();
        try
        {
            Task pendingLoad = pendingVm.OpenAsync(pendingEmail);
            await Until(() => pendingVm.IsLoading && pendingVm.HasHtmlSource && pendingVm.BodyLines.Count > 0);
            Task<string> neverImage = pendingVm.FindHtmlImageAsync("logo@mail", true, CancellationToken.None);
            Task<string> canceledImage;
            using (var cancel = new CancellationTokenSource())
            {
                canceledImage = pendingVm.FindHtmlImageAsync("photo.png", false, cancel.Token);
                Assert(!neverImage.IsCompleted && !canceledImage.IsCompleted,
                    "Missing progressive images resolved before their MIME parts arrived");
                cancel.Cancel();
                await Throws<OperationCanceledException>(() => canceledImage);
            }
            object readableFallback = EmailBodyPresenter.Build(pendingVm.BodyLines, null);
            Assert(readableFallback != null && pendingVm.BodyLines.Count > 0,
                "Readable fallback missing while progressive image lookup was pending");
            pendingVm.UseTextFallback();
            Assert(!pendingVm.MarkHtmlReady() && !pendingVm.UseHtml &&
                readableFallback != null && pendingVm.BodyLines.Count > 0,
                "Rejected HTML readiness cleared readable fallback content");
            await pendingVm.CloseAsync();
            await Until(() => neverImage.IsCompleted);
            Assert(await neverImage == null, "Close did not cancel the pending progressive image lookup");
            await pendingLoad;
        }
        finally { await pendingVm.CloseAsync(); }

        // Source guards for paths that cannot be compiled into the portable
        // checks: the page only clears fallback after accepted readiness, the
        // loading session is bound before progress can publish, and handled
        // failures log stage context while routine cache/cancel misses stay quiet.
        string appRoot = Path.Combine(Root(), "src/UwpApp");
        string detailVm = File.ReadAllText(Path.Combine(appRoot, "ViewModels/EmailDetailViewModel.cs"));
        string pageSource = File.ReadAllText(Path.Combine(appRoot, "Views/EmailDetailPage.xaml.cs"));
        string presenterSource = File.ReadAllText(Path.Combine(appRoot, "Views/EmailHtmlPresenter.cs"));
        int beginLoad = detailVm.IndexOf("BeginDocumentLoad(SelectedEmail.Id", StringComparison.Ordinal);
        int bindSession = detailVm.IndexOf("documentSession = load;", beginLoad, StringComparison.Ordinal);
        int createProgress = detailVm.IndexOf("new Progress<ReaderProgress>", beginLoad, StringComparison.Ordinal);
        Assert(beginLoad >= 0 && bindSession > beginLoad && createProgress > bindSession,
            "Reader session must be bound before progressive progress can publish");
        string imageLookup = MethodBody(detailVm, "internal Task<string> FindHtmlImageAsync(");
        string imageCore = MethodBody(detailVm, "private async Task<string> FindHtmlImageCoreAsync(");
        Assert(!imageLookup.Contains("Complete") && imageLookup.Contains("session.IsCurrent") &&
            imageLookup.Contains("ReferenceEquals(session, documentSession)") &&
            imageCore.Contains("current.FindImageAsync(reference, cid, token)") &&
            imageCore.Contains("ReferenceEquals(current, document)"),
            "Progressive image lookup must validate session/document identity without requiring Complete");
        string pageHandler = MethodBody(pageSource, "private void OnViewModelPropertyChanged(");
        Assert(pageHandler.Contains("if (ReferenceEquals(htmlPresenter, presenter) && _vm.MarkHtmlReady())") &&
            !pageHandler.Contains("_vm.MarkHtmlReady(); BodyHost.Content = null;") &&
            pageHandler.Contains("PlatformDiagnostics.Failure(\"EmailDetailPage HTML presenter setup\""),
            "Reader page must keep readable content unless HTML readiness is accepted");
        Assert(detailVm.Contains("ReportFailure(\"load\", ex)") &&
            detailVm.Contains("DiagnosticMessageId") &&
            detailVm.Contains("\"EmailDetail \" + stage + \" [message \" + DiagnosticMessageId + \"]\""),
            "Reader failures must log sanitized stage context");
        Assert(presenterSource.Contains("catch (FileNotFoundException) { throw; }") &&
            presenterSource.Contains("catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }") &&
            presenterSource.Contains("PlatformDiagnostics.Failure(\"EmailHtmlPresenter image lookup \"") &&
            presenterSource.Contains("PlatformDiagnostics.Failure(\"EmailHtmlPresenter document resource\""),
            "HTML presenter diagnostics must preserve stack/HRESULT without logging routine cache/cancel misses");
        Assert(!presenterSource.Contains(".AsInputStream(") &&
            !presenterSource.Contains(".AsStreamForRead(") &&
            presenterSource.Contains("new InMemoryRandomAccessStream()") &&
            presenterSource.Contains("DetachStream()") &&
            presenterSource.Contains("StorageFile.GetFileFromPathAsync(path)") &&
            presenterSource.Contains("FileAccessMode.Read") &&
            presenterSource.Contains("GetInputStreamAt(0)"),
            "HTML presenter must return native WinRT streams, not managed AsInputStream wrappers");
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
        var themeBrush = new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Colors.Gray);
        var plainBlock = RenderedText(EmailBodyPresenter.Build(new[] { plainLine }, null, themeBrush));
        Assert(ReferenceEquals(plainBlock.Foreground, themeBrush) &&
            ReferenceEquals(((Windows.UI.Xaml.Documents.Run)plainBlock.Inlines[0]).Foreground, themeBrush),
            "Native reader lost the page foreground");
        var readerPage = XDocument.Load(Path.Combine(Root(), "src/UwpApp/Views/EmailDetailPage.xaml"));
        var bodyHost = readerPage.Descendants().Single(e =>
            (string)e.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) == "BodyHost");
        Equal("Segoe UI", (string)bodyHost.Attribute("FontFamily"), "Reader system font");
        Equal("{ThemeResource AppPrimaryTextBrush}", (string)bodyHost.Attribute("Foreground"), "Reader theme");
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
            "<a href=\"https://example.com/link\">link</a><img width='1' height='1' src='https://example.com/pixel'></body></html>", "text/html");
        Reply(Open() + Fetch(htmlBody) + "A3 OK fetched\r\n");
        var email = new Email { Id = "INBOX:7:9", Body = "preview", IsRead = true };
        var vm = new EmailDetailViewModel();
        await vm.OpenAsync(email);
        await Until(() => !vm.IsLoading);
        Assert(vm.BodyLines.SelectMany(l => l.Spans).Any(s => s.Text == "bold" && s.Bold), "Reader HTML bold missing");
        Assert(vm.BodyLines.SelectMany(l => l.Spans).Any(s => s.Link == "https://example.com/link"), "Reader HTML link missing");
        Assert(vm.BodyLines.SelectMany(l => l.Spans).All(s => !s.Text.Contains("<html")), "Reader HTML markup leaked");
        Assert(!vm.BodyLines.SelectMany(l => l.Spans).Any(s => s.IsImage), "Tracking pixel in native view");
        Assert(vm.CanRestoreHtml && !vm.HasHtmlSource && !vm.IsHtmlLoading && vm.ShowTextPager,
            "Simple HTML should open in the native themed reader");
        int beforeOriginal = StreamSocket.Connections.Count;
        vm.RestoreHtmlView();
        Equal(beforeOriginal, StreamSocket.Connections.Count, "Original view downloaded simple HTML again");
        Assert(vm.OriginalRequested && vm.HasHtmlSource && !vm.UseHtml && vm.ShowTextPager, "Native body must remain visible until HTML DOM is ready");
        vm.MarkHtmlReady();
        Assert(vm.UseHtml && !vm.ShowTextPager, "Reader did not select full HTML layout");
        vm.UseTextFallback();
        Assert(!vm.UseHtml && vm.ShowTextPager && vm.BodyLines.Count > 0, "Failed WebView lost readable fallback");
        await vm.CloseAsync();
        StreamSocket.Replies.Clear();
    }

    private static async Task ComposerFontCases()
    {
        const string authored = "<div dir='ltr'><font face='georgia, serif' size='5'>A" +
            "<span style='FONT-FAMILY: &quot;Courier New&quot;, monospace; font-size:12pt'>" +
            "<a href='https://example.com'><b>B</b></a></span>C</font>D</div>";
        string mail = Multi(Part("ABCD"), Part(authored, "text/html"));
        foreach (int chunk in Chunks)
        {
            var records = Parse(mail, chunk, preferHtml: true);
            var spans = Paged(records, 7).SelectMany(l => l.Spans).ToArray();
            Equal("ABCD", string.Concat(spans.Select(s => s.Text)), "Font changes changed body text");
            Equal("Georgia", MailFonts.Name(spans[0].Face), "Gmail face");
            Equal(24, spans[0].FontPixels, "Gmail large");
            Equal("Courier New", MailFonts.Name(spans[1].Face), "Nested CSS face");
            Assert(spans[1].FontPixels == 16 && spans[1].Bold && spans[1].Link == "https://example.com",
                "CSS size, weight or link lost");
            Assert(spans[2].Face == spans[0].Face && spans[2].FontPixels == 24 &&
                spans[3].Face == 0 && spans[3].FontPixels == 0, "Font state leaked");
            var block = RenderedText(EmailBodyPresenter.Build(Paged(records, 4096)));
            var first = (Windows.UI.Xaml.Documents.Run)block.Inlines[0];
            Equal("Georgia", first.FontFamily.Source, "Native run family");
            Assert(first.FontSize == 24 && block.LineHeight > first.FontSize && block.Inlines.Count == 4,
                "Runs merged across font boundaries or large text clipped");
        }
        var doc = await MessageDocument.CreateAsync(CancellationToken.None, null);
        try
        {
            byte[] data = Encoding.ASCII.GetBytes(mail);
            await doc.AppendAsync(data, data.Length);
            doc.Finish();
            Assert(doc.PreferNative && doc.HtmlSourcePath != null, "Composer fonts forced a WebView");
            string original = HtmlEmailDocument.Read(doc.HtmlSourcePath);
            Assert(original.Contains("face=\"georgia, serif\"") && original.Contains("Courier New"), "Original fonts lost");
        }
        finally { await doc.DeleteAsync(); }
        Equal("ABCD", MailPreviewText.FromHtml(authored), "Fonts changed preview text");
        string comments = HtmlEmailDocument.Build("<!-- x > y --><p>A</p><!-- z --!><p>B</p>");
        Assert(comments.Contains("<p>A</p><p>B</p>"), "Comment scanning consumed visible text");
        Assert(MailFonts.Name(MailFonts.Find("https://example.com/a.ttf#Name")) == null,
            "Untrusted font reference passed to XAML");
    }

    private static async Task HtmlLayoutCases()
    {
        string authored = "<html><head><style>@media(max-width:400px){.column{width:100%}} .logo{float:right}</style></head>" +
            "<body bgcolor='#ffffff'><table width='600' cellpadding='0'><tr><td style='padding:4px'>" +
            "<a href='https://example.com/open'><img class='logo' src='cid:logo%40mail' width='32' height='16' style='display:inline-block' alt='Logo'></a>" +
            "<img src='https://example.com/banner.png' width='280' height='70'></td></tr></table></body></html>";
        string safe = HtmlEmailDocument.Build(authored);
        using (var canceled = new CancellationTokenSource())
        {
            canceled.Cancel();
            await Throws<OperationCanceledException>(() =>
            {
                HtmlEmailDocument.Build(new string('<', 100000) + "div>", canceled.Token);
                return Task.CompletedTask;
            });
        }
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
        string print = HtmlEmailDocument.Build("<link rel='stylesheet' href='https://example.com/print.css' media='print'><template><style>body{display:none}</style></template><noscript><img src='https://example.com/photo.png'></noscript>", externalStyles: true);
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
                var presenterType = typeof(EmailHtmlPresenter);
                Assert(presenterType.IsPublic && presenterType.IsSealed &&
                    typeof(Windows.Web.IUriToStreamResolver).IsAssignableFrom(presenterType),
                    "HTML presenter must be a public sealed WinRT-marshallable resolver class");
                var surface = presenterType.GetMethods(System.Reflection.BindingFlags.Public |
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
                    .Select(member => member.Name).OrderBy(name => name).ToArray();
                Assert(surface.SequenceEqual(new[] { "Dispose", "UriToStreamAsync" }),
                    "Resolver public surface must stay limited to the interface: " + string.Join(",", surface));
                Windows.Storage.Streams.IInputStream documentStream = await presenter.UriToStreamAsync(uri).Task;
                Assert(!(documentStream is Windows.Storage.Streams.InputStream),
                    "HTML document resource was returned as a managed AsInputStream wrapper");
                using (var reader = new StreamReader(documentStream.Stream))
                    Equal(safe, reader.ReadToEnd(), "HTML stream resolver document");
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
            // Resolved file resources must also be native WinRT streams, not
            // managed AsInputStream wrappers that fail interface marshalling.
            using (var presenter = new EmailHtmlPresenter(document.HtmlSourcePath, document.FindImageAsync))
            {
                presenter.Load();
                presenter.View.RaiseLoaded();
                Uri root = presenter.View.DocumentUri;
                Windows.Storage.Streams.IInputStream imageStream = await presenter.UriToStreamAsync(
                    new Uri(root.GetLeftPart(UriPartial.Authority) + "/cid/logo%40mail")).Task;
                Assert(!(imageStream is Windows.Storage.Streams.InputStream),
                    "CID image resource was returned as a managed AsInputStream wrapper");
                using (var bytes = new MemoryStream())
                {
                    using (var stream = imageStream.Stream) stream.CopyTo(bytes);
                    Assert(bytes.ToArray().SequenceEqual(new byte[] { 1, 2, 3, 4 }), "CID image resolver bytes");
                }
            }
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

    private static Task CategoryHeaderCases()
    {
        var vm = new MainPageViewModel();
        var primary = vm.Categories[0];
        var forums = vm.Categories.Last();
        Assert(primary.IsSelected && vm.Categories.Count(c => c.IsSelected) == 1,
            "The first header must be underlined before any selection event");
        int changes = 0;
        foreach (var category in vm.Categories)
            category.PropertyChanged += (sender, args) =>
            {
                if (args.PropertyName == nameof(MailCategory.IsSelected)) changes++;
            };
        vm.SwitchCategory(-1);
        Assert(vm.SelectedCategory == forums && forums.IsSelected && !primary.IsSelected,
            "Backward wrap failed to move the underline");
        vm.SwitchCategory(1);
        Assert(vm.SelectedCategory == primary && primary.IsSelected && !forums.IsSelected,
            "Forward wrap failed to move the underline");
        Equal(4, changes, "Each move must update both affected bindings");
        vm.SelectedCategory = null; // Transient Pivot re-templating.
        vm.SelectedCategory = primary;
        Equal(4, changes, "Reselecting a category replayed the transition");
        foreach (int i in new[] { 3, 2, 0, 4, 1, 2, 4 })
        {
            vm.SelectedCategory = vm.Categories[i];
            Assert(vm.Categories.Single(c => c.IsSelected) == vm.SelectedCategory,
                "Rapid selection left an old header selected");
        }
        foreach (double viewport in new[] { 320d, 360d, 414d, 768d, 1366d, 320d })
        {
            vm.SizeCategoryHeaders(viewport);
            Assert(vm.Categories.Sum(c => c.HeaderWidth) > viewport &&
                vm.Categories.All(c => c.HeaderWidth >= 84), "Pivot lost its carousel on resize");
        }
        vm.SelectedFolder = vm.Folders[1];
        vm.SwitchCategory(1);
        vm.SelectedFolder = vm.Folders[0];
        Assert(vm.Categories.Single(c => c.IsSelected) == forums && vm.SelectedCategory == forums,
            "Restoring the Inbox lost the selection");

        string views = Path.Combine(Root(), "src/UwpApp/Views");
        var markup = XDocument.Load(Path.Combine(views, "MainPage.xaml"));
        XNamespace ns = markup.Root.Name.Namespace;
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var pivot = markup.Descendants(XName.Get("CompactPivot", "using:GmailMobile.Views")).Single();
        Equal("True", (string)pivot.Attribute("IsHeaderItemsCarouselEnabled"), "Native carousel disabled");
        var strip = markup.Descendants(ns + "Grid").Single(t => (string)t.Attribute(x + "Name") == "CategoryStrip");
        Equal("50", (string)strip.Attribute("Height"), "Category strip height");
        var button = markup.Descendants(ns + "Style").Single(t => (string)t.Attribute(x + "Key") == "CategoryButton");
        Equal("46", (string)button.Elements(ns + "Setter").Single(t =>
            (string)t.Attribute("Property") == "Height").Attribute("Value"), "Category touch target");
        Assert(markup.Descendants(ns + "Grid").Any(t => (string)t.Attribute("Grid.Row") == "0" &&
            (string)t.Attribute("Padding") == "12,6,12,3"), "Excess space above the categories");
        var line = strip.Descendants(ns + "Border").Single(t => (string)t.Attribute(x + "Name") == "CategoryIndicator");
        Assert(!strip.Ancestors().Contains(pivot) && line.Attribute("Visibility") == null &&
            line.Attribute("CornerRadius") != null && (string)line.Attribute("IsHitTestVisible") == "False" &&
            line.Descendants(ns + "TranslateTransform").Count() == 1 &&
            (string)pivot.Attribute("HeaderTemplate") == "{StaticResource CarouselSpacer}",
            "Selection must use one persistent indicator outside the recycled Pivot");
        foreach (double width in new[] { 320d, 360d, 375.5, 480d, 720d, 1366d, 320d })
            foreach (int index in new[] { 0, 4, 0, 1, 3, 2, 0, 4 })
            {
                double left = MailCategory.IndicatorLeft(width, 30, index, 5);
                Assert(left >= 0 && left + 30 <= width &&
                    Math.Abs(left + 15 - width / 5 * (index + 0.5)) < 0.001, "Indicator drift");
            }
        var view = File.ReadAllText(Path.Combine(views, "MainPage.xaml.cs"));
        var motion = MethodBody(view, "private void PositionIndicator(");
        Assert(motion.Contains("_indicatorMotion?.Stop()") && motion.Contains("IndicatorTranslation.X = target") &&
            motion.Contains("DoubleAnimation") && motion.Contains("AnimationsEnabled") &&
            !motion.Contains("Completed +=") && !motion.Contains("VisualTreeHelper") &&
            pivot.Attribute("LayoutUpdated") == null, "Interrupted slides must preserve the newest selection");
        var list = markup.Descendants(ns + "ListView").Single();
        var row = list.Element(ns + "ListView.ItemTemplate").Element(ns + "DataTemplate").Element(ns + "Grid");
        Assert(list.Attribute("SizeChanged") == null && (string)row.Attribute("Padding") == "4,7,12,7" &&
            (string)row.Descendants(ns + "ColumnDefinition").First().Attribute("Width") == "8" &&
            !row.Descendants(ns + "Border").Any(b => (string)b.Attribute("Background") == "{ThemeResource AppDividerBrush}"),
            "Mailbox text should align with the 12-pixel header without an in-row divider");
        var resources = XDocument.Load(Path.Combine(Root(), "src/UwpApp/Themes/AppResources.xaml"));
        var item = resources.Descendants(ns + "Style").Single(t => (string)t.Attribute(x + "Key") == "AppMessageListItemStyle");
        var surface = item.Descendants(ns + "ContentPresenter").Single();
        var divider = item.Descendants(ns + "Border").Single();
        Assert((string)list.Attribute("ItemContainerStyle") == "{StaticResource AppMessageListItemStyle}" &&
            surface.Parent == divider.Parent && (string)surface.Attribute("Grid.Row") == "0" &&
            (string)divider.Attribute("Grid.Row") == "1" && (string)divider.Attribute("Height") == "1" &&
            (string)divider.Attribute("IsHitTestVisible") == "False" &&
            (string)divider.Attribute("Background") == "{ThemeResource AppDividerBrush}",
            "The mailbox divider must be separate from the interactive surface");
        foreach (var feedback in new[] { "PointerOver", "Pressed" })
        {
            var state = item.Descendants(ns + "VisualState").Single(t => (string)t.Attribute(x + "Name") == feedback);
            Equal((string)surface.Attribute(x + "Name") + ".Background",
                (string)state.Descendants(ns + "Setter").Single().Attribute("Target"),
                "Pointer feedback should affect only the message");
        }
        return Task.CompletedTask;
    }

    private static Task CompactPivotCases()
    {
        var pivot = new CompactPivot();
        pivot.ApplyTemplate(); // No named template parts.
        var layout = new Windows.UI.Xaml.Controls.Grid();
        layout.RowDefinitions.Add(new Windows.UI.Xaml.Controls.RowDefinition { MinHeight = 36 });
        layout.RowDefinitions.Add(new Windows.UI.Xaml.Controls.RowDefinition());
        var header = new Windows.UI.Xaml.FrameworkElement { Width = 480, MinHeight = 36 };
        var content = new Windows.UI.Xaml.FrameworkElement { Row = 1 };
        var prev = new Windows.UI.Xaml.FrameworkElement();
        var next = new Windows.UI.Xaml.FrameworkElement();
        pivot.Parts["PivotLayoutElement"] = layout;
        pivot.Parts["HeaderClipper"] = header;
        pivot.Parts["PivotItemPresenter"] = content;
        pivot.Parts["PreviousButton"] = prev;
        pivot.Parts["NextButton"] = next;
        pivot.ApplyTemplate();
        Assert(header.Width == 480 && header.MaxHeight == 1 && header.MinHeight == 0 &&
            !header.IsHitTestVisible && prev.Visibility == Windows.UI.Xaml.Visibility.Collapsed &&
            next.Visibility == Windows.UI.Xaml.Visibility.Collapsed, "Invisible navigation took space or input");
        Assert(layout.RowDefinitions[0].MaxHeight == 1 && layout.RowDefinitions[0].MinHeight == 0 &&
            double.IsPositiveInfinity(layout.RowDefinitions[1].MaxHeight), "Incorrect header or content constraint");
        content.Row = 0;
        layout.RowDefinitions[0].MaxHeight = 300;
        pivot.ApplyTemplate();
        Equal(300d, layout.RowDefinitions[0].MaxHeight, "Unexpected template clipped the messages");
        return Task.CompletedTask;
    }

    private static Task SettingsDiagnosticCases()
    {
        string app = Path.Combine(Root(), "src/UwpApp");
        var markup = XDocument.Load(Path.Combine(app, "Views/SettingsPage.xaml"));
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var diagnostics = markup.Descendants().Single(e => (string)e.Attribute(x + "Name") == "MailUpdatesBrokerStatusText");
        Equal("Collapsed", (string)diagnostics.Attribute("Visibility"), "Diagnostics default to visible");
        var source = File.ReadAllText(Path.Combine(app, "Views/SettingsPage.xaml.cs"));
        var project = XDocument.Load(Path.Combine(app, "GmailMobile.csproj"));
        XNamespace ms = project.Root.Name.Namespace;
        var configs = project.Descendants(ms + "DefineConstants").ToArray();
        Assert(configs.Length > 0, "Missing UWP configurations");
        foreach (var constants in configs)
        {
            string condition = (string)constants.Parent.Attribute("Condition");
            bool showDetails = condition.Contains("Debug|") || condition.Contains("DesktopDiagnostic|");
            var options = new CSharpParseOptions(LanguageVersion.CSharp7_3,
                preprocessorSymbols: constants.Value.Split(';'));
            var tree = CSharpSyntaxTree.ParseText(source, options);
            Assert(!tree.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error),
                "Settings compilation syntax for " + condition);
            // Disabled #if branches are trivia. Inspect only active C# tokens.
            string code = string.Concat(tree.GetRoot().DescendantTokens().Select(token => token.Text));
            Equal(showDetails, code.Contains("MailUpdatesBrokerStatusText.Visibility=Visibility.Visible"),
                "Diagnostic visibility for " + condition);
            Equal(showDetails, code.Contains("SocketBrokerService.StatusChanged+="),
                "Socket diagnostic subscription for " + condition);
            Equal(showDetails, code.Contains("BackgroundSyncService.StatusChanged+="),
                "Timer diagnostic subscription for " + condition);
            if (!showDetails)
                Assert(!code.Contains("RefreshBrokerStatus") && code.Contains("DeliveryCheck_Click") &&
                    !code.Contains(".StatusChanged"), "Release should take a snapshot only on demand");
            Assert(code.Contains("TestNotificationButton_Click") && code.Contains("NotificationsToggle_Toggled"),
                "Notification controls disappeared in " + condition);
        }
        return Task.CompletedTask;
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
        var pivot = xaml.Descendants(XName.Get("CompactPivot", "using:GmailMobile.Views")).Single();
        Assert((string)pivot.Attribute("ItemsSource") == "{Binding Categories}" &&
            ((string)pivot.Attribute("SelectedItem")).Contains("TwoWay"), "Native Pivot selection is disconnected");
        Assert(!xaml.Descendants().Attributes().Any(a => a.Name.LocalName.StartsWith("Manipulation", StringComparison.Ordinal)), "Custom swipe gestures still intercept Pivot");
        return Task.CompletedTask;
    }

    private static string JoinedToText(List<BodySpan> spans) => string.Concat(spans.Select(s => s.Text));

    // Queue exactly one DownloadAsync conversation. No mailbox activation or
    // speculative prefetch is involved, so each reply is consumed by the load
    // under test and its UID/folder always matches the requested document.
    private static void ReplyDownload(string id, string body)
    {
        var parts = id.Split(':');
        int uid = int.Parse(parts[2]);
        if (parts[0] == "SENT")
        {
            Reply("* OK ready\r\nA1 OK login\r\n* LIST (\\Sent) \"/\" \"[Gmail]/Sent\"\r\nA2 OK list\r\n" +
                "* 1 EXISTS\r\n* OK [UIDVALIDITY 7]\r\nA3 OK examined\r\n" +
                Fetch(body, uid) + "A4 OK fetched\r\n");
            return;
        }
        Reply(Open() + Fetch(body, uid) + "A3 OK fetched\r\n");
    }

    // Exercise the same clean-corruption fallback as EmailDetailViewModel while
    // keeping these checks independent of UI activation and background prefetch.
    private static async Task<MessageDocument> LoadMessageDocumentAsync(string id,
        CancellationToken cancellation = default(CancellationToken), ProgressLog progress = null)
    {
        var document = await MessageDocument.CreateAsync(cancellation, progress ?? new ProgressLog());
        var load = EmailService.BeginDocumentLoad(id);
        try
        {
            try { await EmailService.LoadDocumentAsync(load, document, cancellation); }
            catch (MessageCacheCorruptException)
            {
                try { await document.DeleteAsync(); }
                catch (Exception) { }
                document = await MessageDocument.CreateAsync(cancellation, progress ?? new ProgressLog());
                await EmailService.LoadDocumentNetworkOnlyAsync(load, document, cancellation);
            }
            Assert(document.Complete, "Document load did not complete: " + id);
            return document;
        }
        catch
        {
            await document.DeleteAsync();
            throw;
        }
    }

    private static async Task<MessageDocument> CreateCompleteDocumentAsync(string body)
    {
        var document = await MessageDocument.CreateAsync(CancellationToken.None, new ProgressLog());
        try
        {
            byte[] bytes = Encoding.Latin1.GetBytes(body);
            await document.AppendAsync(bytes, bytes.Length);
            document.Finish();
            return document;
        }
        catch
        {
            await document.DeleteAsync();
            throw;
        }
    }

    private static async Task PreviewGlobalClearCases()
    {
        string cachePath = ApplicationData.Current.LocalCacheFolder.Path;
        string orphan = Path.Combine(cachePath, "preview-v1-orphan.json");
        string unrelated = Path.Combine(cachePath, "unrelated-cache-data.tmp");
        File.WriteAllText(orphan, "orphaned preview data");
        File.WriteAllText(unrelated, "not a preview");
        try
        {
            Assert(await PreviewCacheService.ClearAllAsync(), "Global preview clear reported failure for an orphan");
            Assert(!File.Exists(orphan), "Global preview clear retained an orphan preview-v1 file");
            Assert(File.Exists(unrelated), "Global preview clear deleted unrelated cache data");

            string locked = Path.Combine(cachePath, "preview-v1-locked.json");
            string removable = Path.Combine(cachePath, "preview-v1-removable.json");
            File.WriteAllText(locked, "locked");
            File.WriteAllText(removable, "removable");
            StorageFile.BeforeDeleteAsync = file =>
            {
                if (file.Path == locked) throw new IOException("Simulated locked preview cache");
                return Task.CompletedTask;
            };
            bool cleared = await PreviewCacheService.ClearAllAsync();
            Assert(!cleared, "Global preview clear hid a deletion failure");
            Assert(File.Exists(locked) && !File.Exists(removable),
                "Global preview clear stopped at the locked file or deleted the wrong file");
            StorageFile.BeforeDeleteAsync = null;
            File.Delete(locked);

            PreviewCacheSnapshot Snapshot(int uid) => new PreviewCacheSnapshot
            {
                Emails = new[] { new Email { Id = "INBOX:7:" + uid } },
                UidValidity = "7",
                FirstPageCursor = "INBOX:7:" + uid,
                LastSuccessfulSyncUtc = DateTime.UtcNow
            };
            var saveEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseSave = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            int replacements = 0;
            StorageFile.BeforeCopyAndReplaceAsync = file =>
            {
                if (Interlocked.Increment(ref replacements) == 1)
                {
                    saveEntered.TrySetResult(true);
                    return releaseSave.Task;
                }
                return Task.CompletedTask;
            };
            Task preClearSave = PreviewCacheService.SaveAsync(
                "cache-a@example.com", "INBOX", "primary", Snapshot(1));
            await saveEntered.Task;
            Task<bool> clear = PreviewCacheService.ClearAllAsync();
            await Task.Delay(60);
            Assert(!clear.IsCompleted, "Global preview clear overtook an in-flight pre-clear save");
            releaseSave.SetResult(true);
            StorageFile.BeforeCopyAndReplaceAsync = null;
            await Task.WhenAll(preClearSave, clear);
            Assert(await clear, "Global preview clear failed after the ordered save");
            Assert(await PreviewCacheService.LoadAsync("cache-a@example.com", "INBOX", "primary") == null,
                "Pre-clear in-flight save recreated preview data after ClearAll");

            await PreviewCacheService.SaveAsync("cache-b@example.com", "INBOX", "primary", Snapshot(2));
            Assert(await PreviewCacheService.LoadAsync("cache-b@example.com", "INBOX", "primary") != null,
                "Legitimate post-clear preview save was blocked");

            string settings = File.ReadAllText(Path.Combine(Root(), "src/UwpApp/Views/SettingsPage.xaml.cs"));
            Assert(settings.Contains("fullMessageCacheCleared && previewCacheCleared") &&
                settings.Contains("ShowClearCacheError"),
                "Settings does not require both full-message and preview clear results");
        }
        finally
        {
            StorageFile.BeforeDeleteAsync = null;
            StorageFile.BeforeCopyAndReplaceAsync = null;
        }
    }

    private static PreviewCacheSnapshot PreviewSnapshot(int uid) => new PreviewCacheSnapshot
    {
        Emails = new[] { new Email { Id = "INBOX:7:" + uid } },
        UidValidity = "7",
        FirstPageCursor = "INBOX:7:" + uid,
        LastSuccessfulSyncUtc = DateTime.UtcNow
    };

    private static async Task PreviewCacheMissingCases()
    {
        await SignIn();
        int reads = 0;
        StorageFile.BeforeOpenReadAsync = file => { reads++; return Task.CompletedTask; };
        var vm = new MainPageViewModel();
        try
        {
            vm.Activate();
            await WaitForIdle(vm);
            Equal(0, reads, "A clean missing cache must not open the preview file");
            Equal(0, vm.Emails.Count, "Fixture mailbox was not empty");

            // A clean miss keeps the restore marker: the disk is not polled
            // again for the same mailbox, even after a cache file appears
            // later in the session (the network refresh owns recovery).
            await PreviewCacheService.SaveAsync(Account.Key, "INBOX", "primary", PreviewSnapshot(11));
            await vm.LoadEmailsAsync();
            await WaitForIdle(vm);
            Equal(0, reads, "A clean missing restore must keep its marker (no disk re-read)");
            Equal(0, vm.Emails.Count, "Rows appeared without a network response or disk read");
        }
        finally
        {
            vm.Deactivate();
        }
    }

    private static async Task PreviewCacheRetryCases()
    {
        await SignIn();

        // 1) The status-bearing API distinguishes a clean miss from a loaded
        //    snapshot while the compatibility wrapper still returns null.
        await PreviewCacheService.DeleteAsync(Account.Key, "INBOX", "primary");
        PreviewCacheRead missing = await PreviewCacheService.LoadWithStatusAsync(Account.Key, "INBOX", "primary");
        Equal(PreviewCacheLoadStatus.Missing, missing.Status, "A clean miss must report Missing");
        Assert(missing.Snapshot == null, "A clean miss must not carry a snapshot");
        Assert(await PreviewCacheService.LoadAsync(Account.Key, "INBOX", "primary") == null,
            "The compatibility wrapper must still return null for a clean miss");
        await PreviewCacheService.SaveAsync(Account.Key, "INBOX", "primary", PreviewSnapshot(11));
        PreviewCacheRead loaded = await PreviewCacheService.LoadWithStatusAsync(Account.Key, "INBOX", "primary");
        Equal(PreviewCacheLoadStatus.Loaded, loaded.Status, "A saved snapshot must report Loaded");
        Equal("INBOX:7:11", loaded.Snapshot.Emails.Single().Id, "A loaded read lost its row");

        // 2) A transient read failure is reported as Error, not Missing.
        int reads = 0;
        StorageFile.BeforeOpenReadAsync = file =>
        {
            reads++;
            return Task.FromException(new IOException("simulated preview read outage"));
        };
        PreviewCacheRead errored = await PreviewCacheService.LoadWithStatusAsync(Account.Key, "INBOX", "primary");
        Equal(PreviewCacheLoadStatus.Error, errored.Status, "A transient read failure must report Error");
        Assert(errored.Snapshot == null, "A failed read must not carry a snapshot");

        // A second refresh can join a retry while the disk read is still
        // pending. Both network requests fail, so only disk can supply rows.
        var vm = new MainPageViewModel();
        var retryStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRetry = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        reads = 0;
        StorageFile.BeforeOpenReadAsync = file =>
        {
            if (Interlocked.Increment(ref reads) == 1)
                return Task.FromException(new IOException("simulated preview read outage"));
            retryStarted.TrySetResult(true);
            return releaseRetry.Task;
        };
        try
        {
            vm.Activate();
            await WaitForIdle(vm);
            await WaitUntil(() => retryStarted.Task.IsCompleted, "retry after preview read outage");
            Equal(0, vm.Emails.Count, "A failed preview read must not show rows");
            await vm.LoadEmailsAsync();
            await WaitForIdle(vm);
            releaseRetry.TrySetResult(true);
            await WaitUntil(() => vm.Emails.Count == 1, "cached rows after overlapping refresh");
            Equal("INBOX:7:11", vm.Emails[0].Id, "Retry returned the wrong cached row");
            Equal(2, reads, "The overlapping refresh should share the pending disk retry");
        }
        finally
        {
            releaseRetry.TrySetResult(true);
            StorageFile.BeforeOpenReadAsync = null;
            vm.Deactivate();
        }
    }

    private static Task VaultCacheDiagnosticsSourceCases()
    {
        string root = Path.Combine(Root(), "src/UwpApp");
        string store = File.ReadAllText(Path.Combine(root, "Services/AccountStore.cs"));
        string cache = File.ReadAllText(Path.Combine(root, "Services/PreviewCacheService.cs"));
        string vm = File.ReadAllText(Path.Combine(root, "ViewModels/MainPageViewModel.cs"));
        string auth = File.ReadAllText(Path.Combine(root, "Services/AuthService.cs"));

        // Expected states are handled before any failure logging: the empty
        // locker and clean cache misses are never attributed as errors.
        Assert(store.Contains("EmptyVaultHResult = unchecked((int)0x80070490)"),
            "Only the real empty-locker HRESULT may be classified as an empty vault");
        string readVault = MethodBody(store, "internal static VaultSnapshot ReadVault()");
        int emptyLocker = readVault.IndexOf("EmptyVaultHResult", StringComparison.Ordinal);
        int vaultFailureLog = readVault.IndexOf("PlatformDiagnostics.Failure", StringComparison.Ordinal);
        Assert(emptyLocker >= 0 && vaultFailureLog > emptyLocker,
            "Vault enumeration must treat the empty locker as normal before any failure logging");
        Assert(readVault.Contains("\"vault read\"") && readVault.Contains("\"vault secret read\""),
            "Vault diagnostics must attribute read and secret-read stages separately");
        string removeCredential = MethodBody(store, "internal static bool RemoveCredential(");
        int removeEmpty = removeCredential.IndexOf("EmptyVaultHResult", StringComparison.Ordinal);
        int removeLog = removeCredential.IndexOf("PlatformDiagnostics.Failure", StringComparison.Ordinal);
        Assert(removeEmpty >= 0 && removeLog > removeEmpty, "Removal must not log the empty locker");

        string loadCore = MethodBody(cache, "private static async Task<PreviewCacheRead> LoadCoreAsync(");
        int missingStatus = loadCore.IndexOf("PreviewCacheLoadStatus.Missing", StringComparison.Ordinal);
        int cacheFailureLog = loadCore.IndexOf("PlatformDiagnostics.Failure", StringComparison.Ordinal);
        Assert(missingStatus >= 0 && cacheFailureLog > missingStatus,
            "A clean cache miss must never be logged as a failure");
        Assert(cache.Contains("\"preview cache read\"") && cache.Contains("\"preview cache parse\""),
            "Preview cache diagnostics must separate transient reads from parse failures");
        Assert(cache.Contains("public static async Task<PreviewCacheSnapshot> LoadAsync("),
            "The status-bearing load must retain its compatibility wrapper");

        // Cancellation is handled in its own catch before the generic failure
        // logging, and refused switches surface LastError instead of being
        // discarded, with unknown targets distinct from vault read failures.
        string loadMailbox = MethodBody(vm, "private async Task LoadMailboxAsync(");
        int cancelled = loadMailbox.IndexOf("catch (OperationCanceledException)", StringComparison.Ordinal);
        int loadLog = loadMailbox.IndexOf("PlatformDiagnostics.Failure", StringComparison.Ordinal);
        Assert(cancelled >= 0 && loadLog > cancelled,
            "Mailbox load diagnostics must not log expected cancellation");
        string switchBody = MethodBody(vm, "private async Task SwitchToAccountAsync(");
        Assert(switchBody.Contains("AuthService.LastError"),
            "A refused switch must be surfaced from the view model");
        string switchAuth = MethodBody(auth, "public static Task<bool> SwitchAccountAsync(");
        Assert(switchAuth.Contains("ToastActivationAccountUnavailable") && switchAuth.Contains("CouldNotLoad"),
            "Switch refusals must distinguish an unknown target from a vault read failure");

        // Diagnostics never receive credential values: call sites pass only
        // exception objects and fixed stage names.
        foreach (string source in new[] { store, cache, vm })
            foreach (Match m in Regex.Matches(source, @"PlatformDiagnostics\.Failure\(([^;]*)\);"))
                Assert(!m.Groups[1].Value.Contains(".Password"),
                    "Diagnostics must never receive a credential value");
        return Task.CompletedTask;
    }

    private static Task DiagnosticStagePrivacyCases()
    {
        string root = Path.Combine(Root(), "src/UwpApp/Services");
        string sync = File.ReadAllText(Path.Combine(root, "MailSyncService.cs"));
        string live = File.ReadAllText(Path.Combine(root, "InboxLiveService.cs"));
        foreach (string source in new[] { sync, live })
        {
            foreach (Match match in Regex.Matches(source, @"PlatformDiagnostics\.Failure\(([^;]*)\);"))
            {
                string arguments = match.Groups[1].Value;
                Assert(!arguments.Contains(".Password") && !arguments.Contains(".Key") &&
                    !arguments.Contains("AccountKey") && !arguments.Contains("accountKey") &&
                    !arguments.Contains(".Address"),
                    "Diagnostic stage/message received account identity: " + arguments);
            }
        }
        Assert(sync.Contains("PlatformDiagnostics.Failure(\"MailSyncService sync\", ex)") &&
            !sync.Contains("\"MailSyncService sync \" +"),
            "Mail sync diagnostic stage must be fixed and account-free");
        foreach (string stage in new[]
        {
            "InboxLiveService sign-in", "InboxLiveService live session",
            "InboxLiveService fallback sync", "InboxLiveService live sync",
            "InboxLiveService pending traffic sync"
        })
        {
            Assert(live.Contains("PlatformDiagnostics.Failure(\"" + stage + "\", ex)") &&
                !live.Contains("\"" + stage + " \" +"),
                "Live diagnostic stage is not fixed/account-free: " + stage);
        }
        return Task.CompletedTask;
    }

    private static async Task MessageCacheHitCases()
    {
        await SignIn();
        string attachmentPart = "Content-Type: application/octet-stream\r\nContent-Disposition: attachment; filename*=utf-8''test.bin\r\nContent-Transfer-Encoding: base64\r\n\r\n" + Convert.ToBase64String(Encoding.Latin1.GetBytes("attachment content"));
        string mime = "Content-Type: multipart/mixed; boundary=B\r\n\r\n--B\r\n" +
            Part("full message body\nwith lines" + new string('p', 70000)) + "\r\n--B\r\n" + attachmentPart + "\r\n--B--\r\n";
        byte[] original = Encoding.Latin1.GetBytes(mime);

        // Network download stores only after Finish and preserves every byte.
        var firstProgress = new ProgressLog();
        const int firstChunk = 65536;
        Reply(Open() + Fetch(mime.Substring(0, firstChunk), 1, mime.Length, 0) + "A3 OK fetched\r\n" +
            Fetch(mime.Substring(firstChunk), 1, mime.Length, firstChunk) + "A4 OK fetched\r\n");
        var first = await LoadMessageDocumentAsync("INBOX:7:1", progress: firstProgress);
        Assert(File.ReadAllBytes(first.RawPath).SequenceEqual(original), "Network original bytes changed");
        Assert((await first.ReadPageAsync(0)).Contains("full message body"), "Network body missing");
        Equal(1, first.Attachments.Count, "Network attachment count");
        Assert(File.ReadAllBytes(first.Attachments[0].Path).SequenceEqual(Encoding.Latin1.GetBytes("attachment content")),
            "Network attachment bytes changed");
        Assert(firstProgress.Values.Any(value => value.Downloaded > 0 && value.Downloaded < value.Total),
            "Network download was not progressive");
        await first.DeleteAsync();

        var handle = await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:1");
        Assert(handle != null && handle.ByteSize == original.Length, "Complete original was not cached");
        string expectedDigest;
        using (var sha = System.Security.Cryptography.SHA256.Create())
            expectedDigest = BitConverter.ToString(sha.ComputeHash(original)).Replace("-", "");
        Equal(expectedDigest, handle.Entry.Sha256, "Cached SHA256 does not match the exact original bytes");
        var storedOriginal = await ApplicationData.Current.LocalCacheFolder.GetFileAsync(handle.RawFileName);
        Assert(File.ReadAllBytes(storedOriginal.Path).SequenceEqual(original),
            "Cache storage did not round-trip the exact original bytes");

        // No reply is queued: this load can only succeed through exact replay.
        int connections = StreamSocket.Connections.Count;
        var replayProgress = new ProgressLog();
        var second = await LoadMessageDocumentAsync("INBOX:7:1", progress: replayProgress);
        Equal(connections, StreamSocket.Connections.Count, "Cache hit opened an IMAP connection");
        Equal(0, StreamSocket.Replies.Count, "Cache hit consumed an IMAP reply");
        Assert(File.ReadAllBytes(second.RawPath).SequenceEqual(original), "Replay changed original bytes");
        Assert((await second.ReadPageAsync(0)).Contains("full message body"), "Replay body missing");
        Equal(1, second.Attachments.Count, "Replay attachment count");
        Assert(File.ReadAllBytes(second.Attachments[0].Path).SequenceEqual(Encoding.Latin1.GetBytes("attachment content")),
            "Replay attachment bytes changed");
        Assert(replayProgress.Values.Count > 0 && replayProgress.Values.Any(value => value.Downloaded > 0),
            "Replay did not report progressive parsing");
        await second.DeleteAsync();

        var opened = await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:1");
        Assert(opened.Entry.LastAccess > handle.Entry.LastAccess, "Successful replay did not advance LRU");
    }

    private static async Task MessageCacheCorruptCases()
    {
        await SignIn();
        string body = Part("valid body");
        ReplyDownload("INBOX:7:2", body);
        var initial = await LoadMessageDocumentAsync("INBOX:7:2");
        await initial.DeleteAsync();
        var handle = await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:2");
        Assert(handle != null, "Message not cached for corruption test");

        // Truncate after metadata lookup but before streaming. Replay therefore
        // feeds partial bytes into the first document, detects the size mismatch,
        // and the helper must discard that document before its network-only retry.
        var cachedFile = await ApplicationData.Current.LocalCacheFolder.GetFileAsync(handle.RawFileName);
        StorageFile.BeforeOpenReadAsync = file =>
        {
            if (file.Path == cachedFile.Path) File.WriteAllText(file.Path, "corrupted data");
            return Task.CompletedTask;
        };
        int connections = StreamSocket.Connections.Count;
        ReplyDownload("INBOX:7:2", body);
        MessageDocument recovered;
        try { recovered = await LoadMessageDocumentAsync("INBOX:7:2"); }
        finally { StorageFile.BeforeOpenReadAsync = null; }
        Equal(connections + 1, StreamSocket.Connections.Count, "Corrupt entry did not use network fallback");
        Assert((await recovered.ReadPageAsync(0)).Contains("valid body"), "Clean fallback returned corrupt content");
        Assert(File.ReadAllBytes(recovered.RawPath).SequenceEqual(Encoding.Latin1.GetBytes(body)),
            "Network-only retry did not replace the original");
        await recovered.DeleteAsync();

        var replacement = await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:2");
        Assert(replacement != null && replacement.ByteSize == body.Length,
            "Corrupt entry was not replaced by the complete network original");

        // Same-length corruption passes the size check and must be rejected by
        // SHA256 through the real EmailDetailViewModel fallback (not the helper).
        var sameLength = await ApplicationData.Current.LocalCacheFolder.GetFileAsync(replacement.RawFileName);
        byte[] damaged = Enumerable.Repeat((byte)'Z', (int)replacement.ByteSize).ToArray();
        File.WriteAllBytes(sameLength.Path, damaged);
        connections = StreamSocket.Connections.Count;
        ReplyDownload("INBOX:7:2", body);
        var reader = new EmailDetailViewModel();
        try
        {
            await reader.OpenAsync(new Email { Id = "INBOX:7:2", Body = "preview", IsRead = true });
            await Until(() => !reader.IsLoading);
            Equal(connections + 1, StreamSocket.Connections.Count, "Digest mismatch did not use network fallback");
            Assert(reader.LastError == null && !reader.CanRetry && reader.PageBody.Contains("valid body"),
                "Reader retained stale corrupt progress or did not recover cleanly");
            Assert(reader.SaveOriginalCommand.CanExecute(null), "Recovered reader has no complete original");
        }
        finally { await reader.CloseAsync(); }
        var verified = await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:2");
        Assert(verified != null && verified.ByteSize == body.Length && verified.Entry.Sha256 == replacement.Entry.Sha256,
            "Reader fallback did not restore the verified original cache entry");

        // Physical corruption cleanup is deliberately blocked. Network fallback
        // and reader completion must proceed; Close alone waits for the detached
        // replacement store before deleting its working raw file.
        var cleanupFile = await ApplicationData.Current.LocalCacheFolder.GetFileAsync(verified.RawFileName);
        File.WriteAllBytes(cleanupFile.Path, damaged);
        var cleanupStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleanupRelease = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<MessageDocument> recovery = null;
        Task recoveryClose = null;
        try
        {
            StorageFile.BeforeDeleteAsync = async file =>
            {
                if (file.Path == cleanupFile.Path)
                {
                    cleanupStarted.TrySetResult(true);
                    await cleanupRelease.Task;
                }
            };
            ReplyDownload("INBOX:7:2", body);
            recovery = LoadMessageDocumentAsync("INBOX:7:2");
            await Task.WhenAny(recovery, Task.Delay(2000));
            Assert(recovery.IsCompleted, "Corruption cleanup delayed network fallback");
            await Task.WhenAny(cleanupStarted.Task, Task.Delay(2000));
            Assert(cleanupStarted.Task.IsCompleted, "Detached corruption cleanup did not start");
            recoveryClose = (await recovery).DeleteAsync();
            Assert(!recoveryClose.IsCompleted, "Close did not drain the blocked replacement store");
        }
        finally
        {
            cleanupRelease.TrySetResult(true);
            StorageFile.BeforeDeleteAsync = null;
            if (recoveryClose == null && recovery != null && recovery.IsCompleted)
            {
                try { await (await recovery).DeleteAsync(); } catch (Exception) { }
            }
        }
        await recovery;
        await recoveryClose;
        await MessageCacheService.CleanupTempFilesAsync();
        Assert(await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:2") != null,
            "Detached corruption recovery did not leave a valid replacement");
    }

    private static async Task MessageCachePartialCases()
    {
        await SignIn();
        string body = Part("partial test " + new string('x', 70000));
        using (var cancellation = new CancellationTokenSource())
        {
            var progress = new ProgressLog();
            // Cancel synchronously inside the first Append progress callback.
            // Finish therefore cannot run and StoreAsync is never reached.
            progress.OnReport = value => { if (value.Downloaded > 0) cancellation.Cancel(); };
            var document = await MessageDocument.CreateAsync(cancellation.Token, progress);
            ReplyDownload("INBOX:7:3", body);
            await Throws<OperationCanceledException>(() =>
                EmailService.LoadDocumentAsync("INBOX:7:3", document, cancellation.Token));
            Assert(!document.Complete, "Cancelled document was marked complete");
            await document.DeleteAsync();
        }
        Assert(await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:3") == null,
            "Partial/cancelled download was cached");

        // A later complete attempt remains usable and is cached normally.
        ReplyDownload("INBOX:7:3", body);
        var completed = await LoadMessageDocumentAsync("INBOX:7:3");
        await completed.DeleteAsync();
        var handle = await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:3");
        Assert(handle != null && handle.ByteSize == body.Length, "Complete retry was not cached");

        // Cancelling a valid replay propagates without deleting the entry or
        // opening a fallback IMAP connection.
        using (var cancellation = new CancellationTokenSource())
        {
            var progress = new ProgressLog();
            progress.OnReport = value => { if (value.Downloaded > 0) cancellation.Cancel(); };
            var replay = await MessageDocument.CreateAsync(cancellation.Token, progress);
            int connections = StreamSocket.Connections.Count;
            await Throws<OperationCanceledException>(() =>
                EmailService.LoadDocumentAsync("INBOX:7:3", replay, cancellation.Token));
            Equal(connections, StreamSocket.Connections.Count, "Cancelled replay triggered network fallback");
            await replay.DeleteAsync();
        }
        Assert(await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:3") != null,
            "Cancelled replay deleted a valid cache entry");

        // A delete during active streaming marks the entry pending but cannot
        // unlink its leased file. Release completes the deletion without turning
        // the valid replay into false corruption.
        var leased = await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:3");
        string rawPath = Path.Combine(ApplicationData.Current.LocalCacheFolder.Path, leased.RawFileName);
        var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var deletionEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var deletionRelease = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var replayDocument = await MessageDocument.CreateAsync(CancellationToken.None, new ProgressLog());
        Task replayTask = null;
        try
        {
            StorageFile.BeforeOpenReadAsync = async file =>
            {
                if (file.Path == rawPath)
                {
                    entered.TrySetResult(true);
                    await release.Task;
                }
            };
            try
            {
                replayTask = EmailService.LoadDocumentAsync("INBOX:7:3", replayDocument, CancellationToken.None);
                await Task.WhenAny(entered.Task, Task.Delay(2000));
                Assert(entered.Task.IsCompleted, "Replay did not reach the lease gate");
                await MessageCacheService.DeleteAsync(Account.Key, "INBOX:7:3");
                Assert(File.Exists(rawPath), "Leased original was unlinked during replay");
                Assert(await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:3") == null,
                    "Pending-delete entry remained visible to new lookups");
                StorageFile.BeforeDeleteAsync = async file =>
                {
                    if (file.Path == rawPath)
                    {
                        deletionEntered.TrySetResult(true);
                        await deletionRelease.Task;
                    }
                };
            }
            finally
            {
                release.TrySetResult(true);
                StorageFile.BeforeOpenReadAsync = null;
            }
            await replayTask;
            Assert(replayDocument.Complete, "Delete/replay race corrupted an otherwise valid replay");
            await Task.WhenAny(deletionEntered.Task, Task.Delay(2000));
            Assert(deletionEntered.Task.IsCompleted && File.Exists(rawPath),
                "Lease cleanup did not reach the detached deletion gate");
            deletionRelease.TrySetResult(true);
            StorageFile.BeforeDeleteAsync = null;
            await MessageCacheService.CleanupTempFilesAsync();
            Assert(!File.Exists(rawPath), "Pending deletion did not run when the replay lease closed");
        }
        finally
        {
            release.TrySetResult(true);
            deletionRelease.TrySetResult(true);
            StorageFile.BeforeOpenReadAsync = null;
            StorageFile.BeforeDeleteAsync = null;
            if (replayTask != null) { try { await replayTask; } catch (Exception) { } }
            await replayDocument.DeleteAsync();
        }
    }

    private static async Task MessageCacheSizeCases()
    {
        Equal(25L * 1024 * 1024, MessageCacheService.MaxMessageBytes, "Production per-message limit changed");
        Equal(100L * 1024 * 1024, MessageCacheService.MaxTotalBytes, "Production global limit changed");
        Equal(typeof(ulong), typeof(BasicProperties).GetProperty("Size").PropertyType,
            "The portable BasicProperties.Size substitute must match WinRT ulong");

        var conversion = typeof(MessageCacheService).GetMethod("ToSignedByteSize",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        Assert(conversion != null, "Missing checked WinRT ulong-to-long byte-size conversion");
        Func<ulong, long> convertSize = size =>
        {
            try { return (long)conversion.Invoke(null, new object[] { size }); }
            catch (System.Reflection.TargetInvocationException ex) { throw ex.InnerException; }
        };
        Equal(0L, convertSize(0UL), "Zero byte size did not convert exactly");
        Equal(123456789L, convertSize(123456789UL), "Byte size did not convert exactly");
        Equal(long.MaxValue, convertSize((ulong)long.MaxValue), "Signed byte-size boundary changed");
        bool rejectedOversize = false;
        try { convertSize((ulong)long.MaxValue + 1UL); }
        catch (InvalidDataException) { rejectedOversize = true; }
        Assert(rejectedOversize, "A WinRT byte size above long.MaxValue wrapped or was accepted");

        await SignIn();
        string numericBody = Part("numeric storage size");
        ReplyDownload("INBOX:7:99", numericBody);
        var numericDocument = await LoadMessageDocumentAsync("INBOX:7:99");
        await numericDocument.DeleteAsync();
        var numericEntry = await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:99");
        Assert(numericEntry != null, "Missing numeric conversion cache fixture");
        StorageFile.SizeOverride = file => file.Name == numericEntry.RawFileName
            ? (ulong?)ulong.MaxValue : null;
        try
        {
            await Throws<MessageCacheCorruptException>(() =>
                MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:99"));
        }
        finally { StorageFile.SizeOverride = null; }
        await MessageCacheService.ClearAllAsync();

        MessageCacheService.TestMaxMessageBytes = 10 * 1024;
        try
        {
            // The document still downloads successfully; only caching is refused.
            string oversized = Part(new string('x', 20 * 1024));
            ReplyDownload("INBOX:7:100", oversized);
            var document = await LoadMessageDocumentAsync("INBOX:7:100");
            await document.DeleteAsync();
            Assert(await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:100") == null,
                "Message above the per-message limit was cached");
        }
        finally { MessageCacheService.ResetTestLimits(); }

        await MessageCacheService.ClearAllAsync();
        MessageCacheService.TestMaxTotalBytes = 50 * 1024;
        MessageCacheService.TestMaxMessageBytes = 5 * 1024;
        try
        {
            string small = Part("small body " + new string('x', 1000));
            for (int i = 1; i <= 80; i++)
            {
                string id = "INBOX:7:" + (200 + i);
                ReplyDownload(id, small);
                var document = await LoadMessageDocumentAsync(id);
                await document.DeleteAsync();
            }
            long size = await MessageCacheService.GetCacheSizeAsync();
            Assert(size > 0 && size <= MessageCacheService.TestMaxTotalBytes,
                "Global byte limit was not enforced: " + size);
            Assert(await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:201") == null,
                "LRU did not evict the oldest entry");
            Assert(await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:280") != null,
                "LRU evicted the newest entry");
        }
        finally { MessageCacheService.ResetTestLimits(); }

        await MessageCacheService.ClearAllAsync();
        MessageCacheService.TestMaxMessageBytes = 5 * 1024;
        MessageCacheService.TestMaxTotalBytes = 2500;
        try
        {
            string small = Part("small body " + new string('x', 1000));
            foreach (string id in new[] { "INBOX:7:400", "INBOX:7:401" })
            {
                ReplyDownload(id, small);
                var document = await LoadMessageDocumentAsync(id);
                await document.DeleteAsync();
            }
            var older = await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:400");
            var middle = await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:401");
            var opened = await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:400");
            Assert(opened.Entry.LastAccess > middle.Entry.LastAccess && opened.Entry.LastAccess > older.Entry.LastAccess,
                "Opening the old entry did not advance the persisted access sequence");
            ReplyDownload("INBOX:7:402", small);
            var newest = await LoadMessageDocumentAsync("INBOX:7:402");
            await newest.DeleteAsync();
            Assert(await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:400") != null,
                "Recently opened old entry was evicted");
            Assert(await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:401") == null,
                "Strict LRU did not evict the least recently opened entry");
            Assert(await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:402") != null,
                "Newest entry was evicted instead of the LRU entry");
        }
        finally { MessageCacheService.ResetTestLimits(); }
    }

    private static async Task MessageCachePurgeCases()
    {
        await SignIn();
        string body = Part("purge test");
        string[] initial = { "INBOX:7:50", "INBOX:7:51", "SENT:7:60" };
        foreach (string id in initial)
        {
            ReplyDownload(id, body);
            var document = await LoadMessageDocumentAsync(id);
            if (id == "INBOX:7:50")
                await MessageCacheService.StoreAsync("cache-b@example.com", id, document);
            await document.DeleteAsync();
        }

        await MessageCacheService.PurgeAccountAsync(Account.Key);
        foreach (string id in initial)
            Assert(await MessageCacheService.TryGetCachedAsync(Account.Key, id) == null,
                "Account purge retained " + id);
        Assert(await MessageCacheService.TryGetCachedAsync("cache-b@example.com", "INBOX:7:50") != null,
            "Account purge removed another account's message");

        string[] folders = { "INBOX:7:70", "INBOX:7:71", "SENT:7:80" };
        foreach (string id in folders)
        {
            ReplyDownload(id, body);
            var document = await LoadMessageDocumentAsync(id);
            await document.DeleteAsync();
        }
        await MessageCacheService.PurgeAccountFolderAsync(Account.Key, "INBOX");
        Assert(await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:70") == null &&
            await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:71") == null,
            "UIDVALIDITY folder purge retained INBOX messages");
        Assert(await MessageCacheService.TryGetCachedAsync(Account.Key, "SENT:7:80") != null,
            "UIDVALIDITY folder purge removed SENT messages");

        ReplyDownload("INBOX:7:90", body);
        var trashed = await LoadMessageDocumentAsync("INBOX:7:90");
        await trashed.DeleteAsync();
        Reply("* OK ready\r\nA1 OK login\r\n* CAPABILITY IMAP4rev1 MOVE\r\nA2 OK capabilities\r\n" +
            "* LIST (\\Trash) \"/\" \"[Gmail]/Trash\"\r\nA3 OK list\r\n* OK [UIDVALIDITY 7]\r\n" +
            "A4 OK selected\r\nA5 OK moved\r\n");
        Assert(await EmailService.DeleteEmailAsync("INBOX:7:90"), "Trash mutation failed");
        Assert(await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:90") == null,
            "Successful Trash did not purge the full message");

        ReplyDownload("INBOX:7:95", body);
        var purged = await LoadMessageDocumentAsync("INBOX:7:95");
        await purged.DeleteAsync();
        await MessageCacheService.PurgePurgedIdsAsync(Account.Key, new[] { "INBOX:7:95" });
        Assert(await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:95") == null,
            "Durable purged-ID marker did not purge the full message");

        var barrierDocument = await CreateCompleteDocumentAsync(body);
        try
        {
            // Model a download that finished after each invalidating operation.
            // Its old token must not recreate data; a post-purge load must work.
            Func<string, Func<Task>, Task> checkBarrier = async (id, purge) =>
            {
                long stale = MessageCacheService.CaptureGeneration();
                await purge();
                await MessageCacheService.StoreAsync(Account.Key, id, barrierDocument, stale);
                Assert(await MessageCacheService.TryGetCachedAsync(Account.Key, id) == null,
                    "Pre-purge store recreated " + id);
                await MessageCacheService.StoreAsync(Account.Key, id, barrierDocument);
                Assert(await MessageCacheService.TryGetCachedAsync(Account.Key, id) != null,
                    "Post-purge store was incorrectly rejected for " + id);
                await MessageCacheService.DeleteAsync(Account.Key, id);
            };
            await checkBarrier("INBOX:7:500", () => MessageCacheService.DeleteAsync(Account.Key, "INBOX:7:500"));
            await checkBarrier("INBOX:7:501", () => MessageCacheService.PurgeAccountAsync(Account.Key));
            await checkBarrier("INBOX:7:502", () => MessageCacheService.PurgeAccountFolderAsync(Account.Key, "INBOX"));
            await checkBarrier("INBOX:7:503", () => MessageCacheService.PurgePurgedIdsAsync(Account.Key, new[] { "INBOX:7:503" }));
            await checkBarrier("INBOX:7:504", () => MessageCacheService.ClearAllAsync());
        }
        finally { await barrierDocument.DeleteAsync(); }
    }

    private static async Task MessageCacheOrderingCases()
    {
        await SignIn();
        string body = Part("ordering test");
        await PreviewCacheService.SaveAsync(Account.Key, "INBOX", "primary", new PreviewCacheSnapshot
        {
            Emails = new[] { new Email { Id = "INBOX:7:200" } }, UidValidity = "7",
            FirstPageCursor = "INBOX:7:200", LastSuccessfulSyncUtc = DateTime.UtcNow
        });

        ReplyDownload("INBOX:7:200", body);
        var initial = await LoadMessageDocumentAsync("INBOX:7:200");
        await initial.DeleteAsync();
        var handle = await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:200");
        Assert(handle != null, "Initial message was not cached");
        string orphanPath = Path.Combine(ApplicationData.Current.LocalCacheFolder.Path, handle.RawFileName);
        Equal(0, Directory.GetFiles(ApplicationData.Current.LocalCacheFolder.Path, "message-index-v1.json*.tmp").Length,
            "Successful index replacement left private temporary metadata");
        Equal(0, Directory.GetFiles(ApplicationData.Current.LocalCacheFolder.Path, "msg-v1-write-*.tmp").Length,
            "Successful raw replacement left a temporary message original");

        // A transient index read failure is not corruption: no pending-delete
        // rebuild may remove this or any other account's offline originals.
        byte[] readableIndex = File.ReadAllBytes(Path.Combine(
            ApplicationData.Current.LocalCacheFolder.Path, "message-index-v1.json"));
        try
        {
            StorageFile.BeforeOpenReadAsync = file =>
            {
                if (file.Name == "message-index-v1.json")
                    throw new IOException("Simulated transient index read failure");
                return Task.CompletedTask;
            };
            await Throws<IOException>(() => MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:200"));
        }
        finally { StorageFile.BeforeOpenReadAsync = null; }
        Assert(File.Exists(orphanPath), "Transient index I/O deleted a cached original");
        Assert(readableIndex.SequenceEqual(File.ReadAllBytes(Path.Combine(
            ApplicationData.Current.LocalCacheFolder.Path, "message-index-v1.json"))),
            "Transient index I/O rewrote the durable index");
        Assert(await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:200") != null,
            "Cache did not recover after transient index I/O");

        // A destroyed index rebuilds empty and removes unrecoverable raw files.
        // It must not pretend the unindexed original is still a valid cache hit.
        var indexFile = await ApplicationData.Current.LocalCacheFolder.GetFileAsync("message-index-v1.json");
        File.WriteAllText(indexFile.Path, "{ invalid json }");
        Equal(0L, await MessageCacheService.GetCacheSizeAsync(), "Corrupt index was not rebuilt empty");
        Assert(!File.Exists(orphanPath), "Corrupt index left an orphaned raw original");
        Assert(await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:200") == null,
            "Unindexed raw content was recovered as a valid entry");
        Assert(await PreviewCacheService.LoadAsync(Account.Key, "INBOX", "primary") != null,
            "Message index recovery damaged preview data");

        int connections = StreamSocket.Connections.Count;
        ReplyDownload("INBOX:7:200", body);
        var recovered = await LoadMessageDocumentAsync("INBOX:7:200");
        await recovered.DeleteAsync();
        Equal(connections + 1, StreamSocket.Connections.Count, "Empty rebuilt index did not use IMAP");
        ReplyDownload("INBOX:7:201", body);
        var second = await LoadMessageDocumentAsync("INBOX:7:201");
        await second.DeleteAsync();
        Assert(await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:200") != null &&
            await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:201") != null,
            "Stores after index recovery were not both retained");

        // Block active index I/O (not a predecessor). The whole lookup must time
        // out, network must complete, and Close must drain the detached store
        // before deleting the working original.
        var activeDocument = await MessageDocument.CreateAsync(CancellationToken.None, new ProgressLog());
        var indexEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var indexRelease = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task activeLoad = null, activeClose = null;
        string activeFolder = Path.GetDirectoryName(activeDocument.RawPath);
        try
        {
            StorageFile.BeforeOpenReadAsync = async file =>
            {
                if (file.Name == "message-index-v1.json")
                {
                    indexEntered.TrySetResult(true);
                    await indexRelease.Task;
                }
            };
            int activeConnections = StreamSocket.Connections.Count;
            ReplyDownload("INBOX:7:200", body);
            activeLoad = EmailService.LoadDocumentAsync("INBOX:7:200", activeDocument, CancellationToken.None);
            await Task.WhenAny(indexEntered.Task, Task.Delay(2000));
            Assert(indexEntered.Task.IsCompleted, "Lookup did not reach the active index gate");
            await Until(() => StreamSocket.Connections.Count == activeConnections + 1);
            await Task.WhenAny(activeLoad, Task.Delay(2000));
            Assert(activeLoad.IsCompleted && activeDocument.Complete,
                "Active lookup timeout or detached store blocked reader completion");
            activeClose = activeDocument.DeleteAsync();
            Assert(!activeClose.IsCompleted && Directory.Exists(activeFolder),
                "Close deleted the working original before its cache snapshot drained");
        }
        finally
        {
            indexRelease.TrySetResult(true);
            StorageFile.BeforeOpenReadAsync = null;
            if (activeClose == null)
            {
                try { await activeDocument.DeleteAsync(); } catch (Exception) { }
            }
        }
        await activeLoad;
        await activeClose;
        Assert(!Directory.Exists(activeFolder), "Drained reader folder was not removed");
        await MessageCacheService.CleanupTempFilesAsync();
        Assert(await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:200") != null,
            "Detached store did not commit after the active lookup resumed");

        MessageDocument preDocument = null, postDocument = null, replacementDocument = null;
        try
        {
            ReplyDownload("INBOX:7:300", body);
            preDocument = await LoadMessageDocumentAsync("INBOX:7:300");
            ReplyDownload("INBOX:7:301", body);
            postDocument = await LoadMessageDocumentAsync("INBOX:7:301");

            // Hold the first store inside the global operation. Queued user
            // cancellation and the bounded replay wait must escape without running
            // their lookup; Clear and the post-clear store retain invocation order.
            var entered = new ManualResetEventSlim(false);
            var release = new ManualResetEventSlim(false);
            int blockedThread = 0;
            Task preStore = null, clear = null, postStore = null, timeoutLoad = null;
            MessageDocument timeoutDocument = null;
            try
            {
                StorageFolder.BeforePathAccess = () =>
                {
                    if (Interlocked.CompareExchange(ref blockedThread, Thread.CurrentThread.ManagedThreadId, 0) == 0)
                    {
                        entered.Set();
                        release.Wait();
                    }
                };
                preStore = MessageCacheService.StoreAsync("cache-a@example.com", "INBOX:7:300", preDocument);
                Assert(entered.Wait(2000), "Store did not reach the ordering gate");
                using (var cancellation = new CancellationTokenSource())
                {
                    Task<MessageCacheService.CacheHandle> pending = MessageCacheService.TryGetCachedAsync(
                        Account.Key, "INBOX:7:200", cancellation.Token);
                    cancellation.CancelAfter(50);
                    await Throws<OperationCanceledException>(() => pending);
                }

                timeoutDocument = await MessageDocument.CreateAsync(CancellationToken.None, new ProgressLog());
                int timeoutConnections = StreamSocket.Connections.Count;
                ReplyDownload("INBOX:7:304", body);
                timeoutLoad = EmailService.LoadDocumentAsync("INBOX:7:304", timeoutDocument, CancellationToken.None);
                await Until(() => StreamSocket.Connections.Count == timeoutConnections + 1);

                clear = MessageCacheService.ClearAllAsync();
                postStore = MessageCacheService.StoreAsync("cache-b@example.com", "INBOX:7:301", postDocument);
                await Task.Delay(60);
                Assert(!clear.IsCompleted && !postStore.IsCompleted,
                    "Clear or post-clear store overtook the earlier store (pre=" + preStore.Status +
                    ", clear=" + clear.Status + "/" + (clear.Exception == null ? "none" : clear.Exception.ToString()) +
                    ", post=" + postStore.Status + "/" + (postStore.Exception == null ? "none" : postStore.Exception.ToString()) +
                    ", timeout=" + timeoutLoad.Status + ")");
            }
            finally
            {
                release.Set();
                StorageFolder.BeforePathAccess = null;
            }
            await Task.WhenAll(preStore, clear, postStore, timeoutLoad);
            Assert(timeoutDocument.Complete, "Bounded cache wait did not fall back to a complete network load");
            await timeoutDocument.DeleteAsync();
            Assert(await MessageCacheService.TryGetCachedAsync(Account.Key, "INBOX:7:304") == null,
                "Pre-clear network store survived ClearAll");
            Assert(await MessageCacheService.TryGetCachedAsync("cache-a@example.com", "INBOX:7:300") == null,
                "Pre-clear store recreated data after ClearAll");
            Assert(await MessageCacheService.TryGetCachedAsync("cache-b@example.com", "INBOX:7:301") != null,
                "Legitimate post-clear store was lost");

            // Stores on different accounts share one index and one ordered queue.
            await Task.WhenAll(
                MessageCacheService.StoreAsync("cache-a@example.com", "INBOX:7:302", preDocument),
                MessageCacheService.StoreAsync("cache-b@example.com", "INBOX:7:303", postDocument));
            Assert(await MessageCacheService.TryGetCachedAsync("cache-a@example.com", "INBOX:7:302") != null &&
                await MessageCacheService.TryGetCachedAsync("cache-b@example.com", "INBOX:7:303") != null,
                "Concurrent-account stores overwrote the global index");

            string cachePath = ApplicationData.Current.LocalCacheFolder.Path;
            await MessageCacheService.ClearAllAsync();
            await MessageCacheService.StoreAsync("cache-a@example.com", "INBOX:7:350", preDocument);
            await MessageCacheService.StoreAsync("cache-a@example.com", "INBOX:7:351", postDocument);
            var locked = await MessageCacheService.TryGetCachedAsync("cache-a@example.com", "INBOX:7:350");
            var removable = await MessageCacheService.TryGetCachedAsync("cache-a@example.com", "INBOX:7:351");
            string lockedPath = Path.Combine(cachePath, locked.RawFileName);
            string removablePath = Path.Combine(cachePath, removable.RawFileName);
            try
            {
                StorageFile.BeforeDeleteAsync = file =>
                {
                    if (file.Path == lockedPath) throw new IOException("Simulated locked cache original");
                    return Task.CompletedTask;
                };
                await MessageCacheService.ClearAllAsync();
            }
            finally { StorageFile.BeforeDeleteAsync = null; }
            Assert(File.Exists(lockedPath) && !File.Exists(removablePath),
                "ClearAll stopped at the first locked file or deleted the wrong original");
            Assert(await MessageCacheService.TryGetCachedAsync("cache-a@example.com", "INBOX:7:350") == null,
                "Pending-delete locked original remained readable");
            Equal(new FileInfo(lockedPath).Length, await MessageCacheService.GetCacheSizeAsync(),
                "Size reported zero while a pending-delete original remained");
            await MessageCacheService.CleanupTempFilesAsync();
            Assert(!File.Exists(lockedPath) && await MessageCacheService.GetCacheSizeAsync() == 0,
                "Maintenance did not retry/remove the pending locked original");

            // A failed atomic index commit must leave the previous digest entry
            // and raw file intact, and must clean the uncommitted replacement.
            await MessageCacheService.StoreAsync("cache-a@example.com", "INBOX:7:360", preDocument);
            var committed = await MessageCacheService.TryGetCachedAsync("cache-a@example.com", "INBOX:7:360");
            string committedPath = Path.Combine(cachePath, committed.RawFileName);
            replacementDocument = await CreateCompleteDocumentAsync(Part("replacement body"));
            int rawCount = Directory.GetFiles(cachePath, "msg-v1-*.eml").Length;
            try
            {
                StorageFile.BeforeCopyAndReplaceAsync = file =>
                {
                    if (file.Name.StartsWith("message-index-v1.json", StringComparison.OrdinalIgnoreCase))
                        throw new IOException("Simulated index commit failure");
                    return Task.CompletedTask;
                };
                await MessageCacheService.StoreAsync("cache-a@example.com", "INBOX:7:360", replacementDocument);
            }
            finally { StorageFile.BeforeCopyAndReplaceAsync = null; }
            var afterFailure = await MessageCacheService.TryGetCachedAsync("cache-a@example.com", "INBOX:7:360");
            Assert(afterFailure.RawFileName == committed.RawFileName && afterFailure.Entry.Sha256 == committed.Entry.Sha256 &&
                File.ReadAllBytes(committedPath).SequenceEqual(File.ReadAllBytes(preDocument.RawPath)),
                "Failed index commit damaged or replaced the committed original");
            Equal(rawCount, Directory.GetFiles(cachePath, "msg-v1-*.eml").Length,
                "Failed index commit leaked the uncommitted replacement");
            await MessageCacheService.StoreAsync("cache-a@example.com", "INBOX:7:360", replacementDocument);
            var afterRetry = await MessageCacheService.TryGetCachedAsync("cache-a@example.com", "INBOX:7:360");
            Assert(afterRetry.RawFileName != committed.RawFileName && !File.Exists(committedPath),
                "Successful replacement did not commit the new digest and retire the old original");

            // Destructive main-index failures are observable and still physically
            // remove the selected originals. The separate pending index drives
            // later metadata reconciliation without touching other accounts.
            Func<Func<Task<bool>>, Task<bool>> failMainCommit = async operation =>
            {
                StorageFile.BeforeCopyAndReplaceAsync = file =>
                {
                    if (file.Name.StartsWith("message-index-v1.json", StringComparison.OrdinalIgnoreCase))
                        throw new IOException("Simulated destructive index failure");
                    return Task.CompletedTask;
                };
                try { return await operation(); }
                finally { StorageFile.BeforeCopyAndReplaceAsync = null; }
            };
            string pendingIndex = Path.Combine(cachePath, "message-pending-v1.json");
            await MessageCacheService.StoreAsync("cache-a@example.com", "INBOX:7:370", preDocument);
            await MessageCacheService.StoreAsync("cache-a@example.com", "SENT:7:371", postDocument);
            await MessageCacheService.StoreAsync("cache-b@example.com", "INBOX:7:372", replacementDocument);
            var deleteEntry = await MessageCacheService.TryGetCachedAsync("cache-a@example.com", "INBOX:7:370");
            string deletePath = Path.Combine(cachePath, deleteEntry.RawFileName);
            Assert(!await failMainCommit(() => MessageCacheService.DeleteAsync("cache-a@example.com", "INBOX:7:370")),
                "Delete reported success despite repeated tombstone commit failures");
            Assert(!File.Exists(deletePath) && File.Exists(pendingIndex),
                "Failed Delete did not physically remove its target and persist pending metadata");
            await MessageCacheService.CleanupTempFilesAsync();
            Assert(await MessageCacheService.TryGetCachedAsync("cache-a@example.com", "INBOX:7:370") == null &&
                !File.Exists(pendingIndex), "Delete pending metadata was not reconciled");

            var accountSent = await MessageCacheService.TryGetCachedAsync("cache-a@example.com", "SENT:7:371");
            var otherAccount = await MessageCacheService.TryGetCachedAsync("cache-b@example.com", "INBOX:7:372");
            string accountSentPath = Path.Combine(cachePath, accountSent.RawFileName);
            string otherAccountPath = Path.Combine(cachePath, otherAccount.RawFileName);
            Assert(!await failMainCommit(() => MessageCacheService.PurgeAccountAsync("cache-a@example.com")),
                "Account purge reported success despite repeated commit failures");
            Assert(!File.Exists(accountSentPath) && File.Exists(otherAccountPath),
                "Failed account purge did not physically remove exactly its own originals");
            await MessageCacheService.CleanupTempFilesAsync();
            Assert(await MessageCacheService.TryGetCachedAsync("cache-b@example.com", "INBOX:7:372") != null,
                "Account purge retry damaged the other account");

            await MessageCacheService.StoreAsync("cache-a@example.com", "INBOX:7:374", preDocument);
            await MessageCacheService.StoreAsync("cache-a@example.com", "SENT:7:375", postDocument);
            var folderInbox = await MessageCacheService.TryGetCachedAsync("cache-a@example.com", "INBOX:7:374");
            var folderSent = await MessageCacheService.TryGetCachedAsync("cache-a@example.com", "SENT:7:375");
            string folderInboxPath = Path.Combine(cachePath, folderInbox.RawFileName);
            string folderSentPath = Path.Combine(cachePath, folderSent.RawFileName);
            Assert(!await failMainCommit(() => MessageCacheService.PurgeAccountFolderAsync("cache-a@example.com", "INBOX")),
                "Folder purge reported success despite repeated commit failures");
            Assert(!File.Exists(folderInboxPath) && File.Exists(folderSentPath),
                "Failed folder purge did not physically remove exactly its folder originals");
            await MessageCacheService.CleanupTempFilesAsync();
            Assert(await MessageCacheService.TryGetCachedAsync("cache-a@example.com", "SENT:7:375") != null,
                "Folder purge retry removed another folder");

            Assert(!await failMainCommit(() => MessageCacheService.ClearAllAsync()),
                "ClearAll reported success despite repeated empty-index commit failures");
            Equal(0, Directory.GetFiles(cachePath, "msg-v1-*.eml").Length,
                "Failed ClearAll did not physically remove full-message originals");
            await MessageCacheService.CleanupTempFilesAsync();
            Assert(!File.Exists(pendingIndex), "ClearAll pending metadata survived successful retry");

            string orphan = Path.Combine(cachePath, "msg-v1-orphan.eml");
            string messageTemp = Path.Combine(cachePath, "msg-v1-interrupted.tmp");
            string previewTemp = Path.Combine(cachePath, "preview-independent.tmp");
            File.WriteAllText(orphan, "orphan"); File.WriteAllText(messageTemp, "temp"); File.WriteAllText(previewTemp, "preview");
            await MessageCacheService.CleanupTempFilesAsync();
            Assert(!File.Exists(orphan) && !File.Exists(messageTemp), "Maintenance retained message orphans/temp files");
            Assert(File.Exists(previewTemp), "Maintenance deleted an independent preview temp file");

            // Raw temp bytes are cache bytes too. A locked temp remains pending,
            // contributes its exact size, and is retried without touching preview.
            File.WriteAllBytes(messageTemp, new byte[257]);
            try
            {
                StorageFile.BeforeDeleteAsync = file =>
                {
                    if (file.Path == messageTemp) throw new IOException("Simulated locked raw temp");
                    return Task.CompletedTask;
                };
                await MessageCacheService.ClearAllAsync();
            }
            finally { StorageFile.BeforeDeleteAsync = null; }
            Assert(File.Exists(messageTemp), "Locked raw temp was dropped without pending cleanup");
            Equal(257L, await MessageCacheService.GetCacheSizeAsync(),
                "Raw temp bytes were omitted from cache size");
            await MessageCacheService.CleanupTempFilesAsync();
            Assert(!File.Exists(messageTemp) && await MessageCacheService.GetCacheSizeAsync() == 0,
                "Raw temp pending cleanup was not retried");
            Assert(File.Exists(previewTemp), "Raw temp cleanup touched preview data");

            await MessageCacheService.ClearAllAsync();
            Equal(0L, await MessageCacheService.GetCacheSizeAsync(), "ClearAll left full-message data");
            Assert(await PreviewCacheService.LoadAsync(Account.Key, "INBOX", "primary") != null,
                "ClearAll removed preview cache");
            Assert(File.Exists(previewTemp), "ClearAll removed a non-message temp file");
            File.Delete(previewTemp);
        }
        finally
        {
            StorageFolder.BeforePathAccess = null;
            if (preDocument != null) await preDocument.DeleteAsync();
            if (postDocument != null) await postDocument.DeleteAsync();
            if (replacementDocument != null) await replacementDocument.DeleteAsync();
        }
    }

    private static async Task ImapSyncCases()
    {
        // Empty and large unread counts come from one bounded STATUS command.
        Reply(Open(4) + StatusLine(0, 10));
        using (var imap = new GmailImap())
        {
            var snapshot = await imap.SyncInboxAsync(Account, null, 0);
            Equal(0, snapshot.UnreadCount, "Empty unread count");
            Equal(10L, snapshot.UidNext, "STATUS UIDNEXT");
            Equal("7", snapshot.UidValidity, "STATUS UIDVALIDITY");
            Equal(0, snapshot.NewMessages.Length, "Baseline must not fetch previews");
        }
        string baseline = StreamSocket.Connections.Last().Written;
        Assert(baseline.Contains("STATUS \"INBOX\" (UNSEEN UIDNEXT UIDVALIDITY)"), "STATUS command missing");
        Assert(!baseline.Contains("UID SEARCH") && !baseline.Contains("UID FETCH"),
            "A baseline must not scan or fetch history");

        Reply(Open(4) + StatusLine(999999, 11));
        using (var imap = new GmailImap())
            Equal(999999, (await imap.SyncInboxAsync(Account, null, 0)).UnreadCount, "Large unread count");

        // A changed UIDVALIDITY is a baseline even when a high-water mark exists.
        Reply(Open(4) + StatusLine(2, 400, 8));
        using (var imap = new GmailImap())
        {
            var snapshot = await imap.SyncInboxAsync(Account, "7", 300);
            Equal("8", snapshot.UidValidity, "Reset validity");
            Equal(0, snapshot.NewMessages.Length, "A reset must report no history");
        }
        Assert(!StreamSocket.Connections.Last().Written.Contains("UID SEARCH"),
            "A reset must not scan the old high-water mark");

        // Incremental: only UIDs after the high-water mark, ascending order.
        // The sync path fetches a bounded MIME prefix without marking mail read.
        string header = SyncHeader("Alice <alice@example.com>", "new mail");
        Reply(Open(4) + StatusLine(3, 105) +
            "* SEARCH 100 102 104\r\nA4 OK search\r\n" +
            HeaderFetch(header, uid: 100) + HeaderFetch(header, uid: 102) +
            HeaderFetch(header, uid: 104) + "A5 OK fetch\r\n");
        using (var imap = new GmailImap())
        {
            var snapshot = await imap.SyncInboxAsync(Account, "7", 99);
            Equal(3, snapshot.NewMessageCount, "New UID count");
            Equal(3, snapshot.NewMessages.Length, "New preview count");
            Equal("INBOX:7:100", snapshot.NewMessages[0].Id, "Ascending UID order (first)");
            Equal("INBOX:7:104", snapshot.NewMessages[2].Id, "Ascending UID order (last)");
            Equal("Alice <alice@example.com>", snapshot.NewMessages[1].From, "Header sender parsed");
            Equal("new mail", snapshot.NewMessages[1].Subject, "Header subject parsed");
            Equal(new DateTime(2026, 12, 16, 10, 0, 0, DateTimeKind.Utc), snapshot.NewMessages[1].Timestamp, "Header date parsed");
            Equal(string.Empty, snapshot.NewMessages[1].Body, "Sync preview must not contain a body");
            Equal(string.Empty, snapshot.NewMessages[1].Snippet, "Sync preview must not contain a snippet");
            Equal(104L, snapshot.HighestFetchedUid, "Highest fetched UID");
        }
        string incremental = StreamSocket.Connections.Last().Written;
        Assert(incremental.Contains("UID SEARCH UID 100:*"), "High-water search missing");
        Assert(incremental.Contains("UID FETCH 100,102,104 ") &&
            incremental.Contains("UID FLAGS BODY.PEEK[]<0.8192>"),
            "Sync previews must request a bounded, non-marking 8 KiB MIME prefix");
        Assert(!incremental.Contains("BODY.PEEK[])") && !incremental.Contains("RFC822"),
            "Sync must not fetch unbounded bodies or attachments");

        var previewMime = "From: Alice <alice@example.com>\r\nSubject: Preview\r\nContent-Type: text/html; charset=utf-8\r\n\r\n<p>Actual &amp; clean preview</p><style>unclosed css";
        Reply(Open(1) + StatusLine(1, 101) + "* SEARCH 100\r\nA4 OK search\r\n" +
            HeaderFetch(previewMime, uid: 100) + "A5 OK fetch\r\n");
        using (var imap = new GmailImap())
        {
            var previewSnapshot = await imap.SyncInboxAsync(Account, "7", 99);
            Equal("Actual & clean preview", previewSnapshot.NewMessages[0].Snippet, "Sync lost clean tile body preview");
            Equal(string.Empty, previewSnapshot.NewMessages[0].Body, "Sync retained full MIME body");
        }

        // A long absence keeps only the 25 newest new previews.
        var search = new StringBuilder("* SEARCH");
        for (int uid = 200; uid < 240; uid++) search.Append(' ').Append(uid);
        search.Append("\r\nA4 OK search\r\n");
        var fetch = new StringBuilder();
        for (int uid = 215; uid < 240; uid++) fetch.Append(HeaderFetch(header, uid: uid));
        fetch.Append("A5 OK fetch\r\n");
        Reply(Open(4) + StatusLine(1, 240) + search + fetch);
        using (var imap = new GmailImap())
        {
            var snapshot = await imap.SyncInboxAsync(Account, "7", 199);
            Equal(40, snapshot.NewMessageCount, "Backlog count");
            Equal(25, snapshot.NewMessages.Length, "Preview limit");
            Equal("INBOX:7:215", snapshot.NewMessages[0].Id, "Newest window start");
            Equal("INBOX:7:239", snapshot.NewMessages[24].Id, "Newest window end");
        }
        string limited = StreamSocket.Connections.Last().Written;
        Assert(Regex.Matches(limited, "UID FETCH ").Count == 1 &&
            limited.Contains("UID FETCH 215,") && limited.Contains(",239 "),
            "Only the newest 25 UIDs may be fetched");

        // A long header block is still parsed as headers only, with no body.
        string longHeader = SyncHeader("Long <long@example.com>", new string('s', 300));
        Reply(Open(4) + StatusLine(1, 101) + "* SEARCH 100\r\nA4 OK search\r\n" +
            HeaderFetch(longHeader, uid: 100) + "A5 OK fetch\r\n");
        using (var imap = new GmailImap())
        {
            var snapshot = await imap.SyncInboxAsync(Account, "7", 99);
            Equal(1, snapshot.NewMessages.Length, "Header preview present");
            Equal(new string('s', 300), snapshot.NewMessages[0].Subject, "Long subject header preserved");
            Equal(string.Empty, snapshot.NewMessages[0].Body, "Header-only preview body empty");
            Equal(string.Empty, snapshot.NewMessages[0].Snippet, "Header-only preview snippet empty");
            Assert(!snapshot.NewMessages[0].IsPartial, "Header-only preview is not a partial body");
        }
        string headerWire = StreamSocket.Connections.Last().Written;
        Assert(headerWire.Contains("BODY.PEEK[]<0.8192>") && !headerWire.Contains("RFC822"),
            "Long header sync fetch body command changed");

        // An arrival between EXAMINE (0 EXISTS) and STATUS is still found by
        // the incremental UID search; an empty EXAMINE count must not skip it.
        Reply(Open(0) + StatusLine(1, 100) + "* SEARCH 99\r\nA4 OK search\r\n" +
            HeaderFetch(header, uid: 99) + "A5 OK fetch\r\n");
        using (var imap = new GmailImap())
        {
            var snapshot = await imap.SyncInboxAsync(Account, "7", 98);
            Equal(1, snapshot.NewMessageCount, "Arrival after empty EXAMINE counted");
            Equal(1, snapshot.NewMessages.Length, "Arrival after empty EXAMINE fetched");
            Equal("INBOX:7:99", snapshot.NewMessages[0].Id, "Arrival stable ID");
            Equal(99L, snapshot.HighestFetchedUid, "Arrival highest UID");
        }
        string arrivalWire = StreamSocket.Connections.Last().Written;
        Assert(arrivalWire.Contains("UID SEARCH UID 99:*") &&
            arrivalWire.Contains("BODY.PEEK[]<0.8192>"),
            "Empty EXAMINE skipped the incremental header search");
    }

    private static async Task SyncStateCases()
    {
        await ResetAccounts();
        var key = Account.Key;
        SyncStateStore.Clear(key);
        SyncStateStore.Clear("state@example.com");
        try
        {
            // Persistence round trip uses the normalized key and no password.
            var saved = new SyncState
            {
                AccountKey = " State@Example.com ",
                UidValidity = "7",
                HighWaterUid = 42,
                UnreadCount = 3,
                LastSuccessfulSyncUtc = new DateTime(2026, 12, 16, 1, 2, 3, DateTimeKind.Utc),
                IsBaselineInitialized = true,
                NotifiedUidValidity = "7",
                LastNotifiedUid = 40,
                LastNewMessageCount = 2,
                LastNotificationUtc = new DateTime(2026, 12, 16, 2, 0, 0, DateTimeKind.Utc)
            };
            Assert(SyncStateStore.Save(saved), "State save failed");
            var loaded = SyncStateStore.Load("state@example.COM");
            Equal("state@example.com", loaded.AccountKey, "Normalized account key");
            Equal("7", loaded.UidValidity, "Stored UIDVALIDITY");
            Equal(42L, loaded.HighWaterUid, "Stored high-water");
            Equal(3, loaded.UnreadCount, "Stored unread count");
            Equal(DateTimeKind.Utc, loaded.LastSuccessfulSyncUtc.Kind, "Stored sync time is UTC");
            Equal(new DateTime(2026, 12, 16, 1, 2, 3, DateTimeKind.Utc), loaded.LastSuccessfulSyncUtc, "Stored sync time");
            Assert(loaded.IsBaselineInitialized, "Stored baseline flag");
            Equal(40L, loaded.LastNotifiedUid, "Stored notification dedupe");
            Equal(new DateTime(2026, 12, 16, 2, 0, 0, DateTimeKind.Utc), loaded.LastNotificationUtc, "Stored notification time");
            Assert(SyncStateStore.RecordNotification("state@example.com", "7", 43, 1), "Notification record");
            Equal(43L, SyncStateStore.Load("state@example.com").LastNotifiedUid, "Notification dedupe persisted");
            Assert(!SyncStateStore.RecordNotification("unknown@example.com", "7", 1, 1),
                "No baseline means no notification record");
            Equal(0L, SyncStateStore.Load("unknown@example.com").LastNotifiedUid, "Unknown account state");
            Assert(!SyncStateStore.Save(null) && !SyncStateStore.Save(new SyncState { AccountKey = "  " }),
                "Invalid keys must not be stored");

            // Corrupt storage degrades to a first run instead of throwing.
            string storageKey = null;
            foreach (var pair in ApplicationData.Current.LocalSettings.Values)
            {
                var text = pair.Value as string;
                if (text != null && pair.Key.StartsWith("mail_sync_state_", StringComparison.Ordinal) &&
                    text.Contains("state@example.com"))
                    storageKey = pair.Key;
            }
            Assert(storageKey != null, "State storage key missing");
            ApplicationData.Current.LocalSettings.Values[storageKey] = "{not json";
            Assert(!SyncStateStore.Load("state@example.com").IsBaselineInitialized,
                "Corrupt state must reset to a baseline");
            SyncStateStore.Clear("state@example.com");
            Assert(!SyncStateStore.Load("state@example.com").IsBaselineInitialized, "State clear");

            // First-ever run establishes a baseline with zero historical mail.
            PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", Account.Address, Account.Password));
            await AuthService.InitializeAsync();
            // A STATUS without UIDNEXT cannot establish a safe high-water mark.
            Reply(Open(2) + "* STATUS \"INBOX\" (MESSAGES 2 UNSEEN 2 UIDVALIDITY 7)\r\nA3 OK status\r\n");
            var unresolved = await MailSyncService.RequestAsync(MailSyncTrigger.Foreground, CancellationToken.None);
            Assert(unresolved.Results[0].IsRecoverable && !unresolved.Results[0].IsSuccess,
                "Missing UIDNEXT stays recoverable");
            Assert(!SyncStateStore.Load(key).IsBaselineInitialized,
                "Missing UIDNEXT must not initialize a baseline");

            Reply(Open(2) + StatusLine(2, 100));
            var first = await MailSyncService.RequestAsync(MailSyncTrigger.Foreground, CancellationToken.None);
            var firstResult = first.Results[0];
            Assert(firstResult.IsSuccess && firstResult.IsBaseline, "First run must be a successful baseline");
            Equal(0, firstResult.NewMessages.Count, "Baseline reports no history");
            var state = SyncStateStore.Load(key);
            Assert(state.IsBaselineInitialized, "Baseline not persisted");
            Equal(99L, state.HighWaterUid, "Baseline high-water");
            Equal(99L, state.LastNotifiedUid, "Baseline dedupe starts at the high-water mark");
            Equal("7", state.UidValidity, "Baseline validity");
            Equal(0, firstResult.NewMessageCount, "Baseline new count");

            // Restart: the state is read back from storage, so only UIDs after
            // the high-water mark are previewed.
            Reply(Open(2) + StatusLine(2, 104) + "* SEARCH 100 102 103\r\nA4 OK search\r\n" +
                Fetch(Part("one"), uid: 100) + Fetch(Part("two"), uid: 102) +
                Fetch(Part("three"), uid: 103) + "A5 OK fetch\r\n");
            var second = await MailSyncService.RequestAsync(MailSyncTrigger.Foreground, CancellationToken.None);
            var secondResult = second.Results[0];
            Assert(secondResult.IsSuccess && !secondResult.IsBaseline, "Restart must not rebaseline");
            Equal(3, secondResult.NewMessages.Count, "Only UIDs after high-water");
            Equal("INBOX:7:100", secondResult.NewMessages[0].Id, "Oldest new message first");
            Equal(103L, SyncStateStore.Load(key).HighWaterUid, "Incremental high-water");
            Equal(3, secondResult.NewMessageCount, "New message count");
            Assert(StreamSocket.Connections.Last().Written.Contains("UID SEARCH UID 100:*"),
                "High-water search after restart");

            // No new mail: nothing is repeated and the unread count refreshes.
            Reply(Open(2) + StatusLine(1, 104) + "* SEARCH\r\nA4 OK search\r\n");
            var third = await MailSyncService.RequestAsync(MailSyncTrigger.Foreground, CancellationToken.None);
            Equal(0, third.Results[0].NewMessages.Count, "Processed mail must not repeat");
            Equal(103L, SyncStateStore.Load(key).HighWaterUid, "High-water unchanged without new mail");
            Equal(1, SyncStateStore.Load(key).UnreadCount, "Unread count refreshed");

            // A failed state write is a recoverable failure: no success/new
            // messages are claimed, previous state is retained, next run retries.
            string retryReply = Open(0) + StatusLine(1, 105) + "* SEARCH 104\r\nA4 OK search\r\n" +
                HeaderFetch(SyncHeader("Retry <r@example.com>", "Retry subject"), uid: 104) + "A5 OK fetch\r\n";
            Reply(retryReply);
            MailSyncRun saveFailed;
            ApplicationDataContainer.FailWrites = true;
            try
            {
                saveFailed = await MailSyncService.RequestAsync(MailSyncTrigger.Foreground, CancellationToken.None);
            }
            finally { ApplicationDataContainer.FailWrites = false; }
            var failedResult = saveFailed.Results[0];
            Assert(!failedResult.IsSuccess && failedResult.IsRecoverable,
                "Failed state save must be a recoverable failure");
            Equal(0, failedResult.NewMessages.Count, "Failed state save must not claim new messages");
            Equal(0, failedResult.NewMessageCount, "Failed state save must not claim new count");
            var retained = SyncStateStore.Load(key);
            Equal(103L, retained.HighWaterUid, "Failed state save must retain previous high-water");
            Equal(1, retained.UnreadCount, "Failed state save must retain previous unread count");
            Equal("7", retained.UidValidity, "Failed state save must retain previous validity");

            // Retrying the same arrival succeeds and advances state normally.
            Reply(retryReply);
            var retried = await MailSyncService.RequestAsync(MailSyncTrigger.Foreground, CancellationToken.None);
            Assert(retried.Results[0].IsSuccess && !retried.Results[0].IsRecoverable,
                "Retry after failed state save did not succeed");
            Equal(1, retried.Results[0].NewMessages.Count, "Retry after failed state save saw arrival");
            Equal("INBOX:7:104", retried.Results[0].NewMessages[0].Id, "Retry arrival ID");
            Equal(104L, SyncStateStore.Load(key).HighWaterUid, "Retry high-water advanced");

            // This test runs without a notification subscriber. Model a
            // successful toast before asserting the next incremental search.
            Assert(SyncStateStore.RecordNotification(key, "7", 104, 1), "Could not acknowledge test arrival");

            // UIDNEXT moving without any fetched/processed UID must not advance
            // the high-water mark over unseen arrivals.
            Reply(Open(0) + StatusLine(0, 110) + "* SEARCH\r\nA4 OK search\r\n");
            var gap = await MailSyncService.RequestAsync(MailSyncTrigger.Foreground, CancellationToken.None);
            Assert(gap.Results[0].IsSuccess && !gap.Results[0].IsBaseline, "Incremental gap run failed");
            Equal(0, gap.Results[0].NewMessages.Count, "Gap run had no arrivals");
            Equal(104L, SyncStateStore.Load(key).HighWaterUid,
                "No fetched UID must keep previous high-water instead of UIDNEXT-1");
            Assert(StreamSocket.Connections.Last().Written.Contains("UID SEARCH UID 105:*"),
                "Incremental search must still run when EXAMINE reports zero");

            // Arrival between EXAMINE (0 EXISTS) and STATUS is reported, not skipped.
            Reply(Open(0) + StatusLine(1, 111) + "* SEARCH 110\r\nA4 OK search\r\n" +
                HeaderFetch(SyncHeader("Arrived <a@example.com>", "Arrived subject"), uid: 110) + "A5 OK fetch\r\n");
            var arrival = await MailSyncService.RequestAsync(MailSyncTrigger.Foreground, CancellationToken.None);
            Assert(arrival.Results[0].IsSuccess, "Arrival run failed");
            Equal(1, arrival.Results[0].NewMessages.Count, "Arrival between EXAMINE and STATUS missed");
            Equal("INBOX:7:110", arrival.Results[0].NewMessages[0].Id, "Arrival message ID");
            Equal(110L, SyncStateStore.Load(key).HighWaterUid, "Arrival high-water");

            // A changed UIDVALIDITY discards the high-water mark and stays silent.
            Reply(Open(2) + StatusLine(4, 12, 9));
            var reset = await MailSyncService.RequestAsync(MailSyncTrigger.Foreground, CancellationToken.None);
            Assert(reset.Results[0].IsBaseline, "UIDVALIDITY reset is a baseline");
            Equal("9", reset.Results[0].UidValidity, "Reset validity");
            Equal(0, reset.Results[0].NewMessages.Count, "Reset history suppressed");
            Equal(11L, SyncStateStore.Load(key).HighWaterUid, "Reset high-water");
            Assert(!StreamSocket.Connections.Last().Written.Contains("UID SEARCH"),
                "Reset must not scan the old mailbox");

            // A persisted cursor at/above UIDNEXT is also a reset decision from
            // GmailImap. MailSyncService must consume it rather than repeatedly
            // searching from the impossible high-water mark.
            Reply(Open(1) + StatusLine(0, 10, 9));
            var cursorReset = await MailSyncService.RequestAsync(MailSyncTrigger.Foreground, CancellationToken.None);
            Assert(cursorReset.Results[0].IsBaseline && cursorReset.Results[0].IsSuccess,
                "Invalid high-water cursor did not become a successful baseline");
            Equal(9L, SyncStateStore.Load(key).HighWaterUid, "Invalid cursor was not reset");
            Equal(9L, SyncStateStore.Load(key).LastNotifiedUid,
                "Cursor reset retained the old notification floor");
            Assert(!StreamSocket.Connections.Last().Written.Contains("UID SEARCH"),
                "Invalid cursor recovery searched from the stale high-water mark");

            // No stored state value may contain the account secret.
            foreach (var pair in ApplicationData.Current.LocalSettings.Values)
            {
                var text = pair.Value as string;
                if (text == null) continue;
                Assert(!text.Contains(Account.Password), "Password leaked into settings: " + pair.Key);
            }
        }
        finally
        {
            SyncStateStore.Clear("state@example.com");
            SyncStateStore.Clear(key);
            await ResetAccounts();
        }
    }

    private static async Task SyncSequentialAccountCases()
    {
        await ResetAccounts();
        var active = new MailAccount("alpha@example.com", "abcdefghijklmnop");
        var offline = new MailAccount("beta@example.com", "1234567890abcdef");
        var healthy = new MailAccount("gamma@example.com", "fedcba0987654321");
        PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", active.Address, active.Password));
        PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", offline.Address, offline.Password));
        PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", healthy.Address, healthy.Password));
        await AuthService.InitializeAsync();
        Equal(active.Key, AuthService.Current.Key, "Active account selection");
        SyncStateStore.Clear(active.Key);
        SyncStateStore.Clear(offline.Key);
        SyncStateStore.Clear(healthy.Key);
        int connections = StreamSocket.Connections.Count;
        try
        {
            Reply("* OK ready\r\nA1 NO [AUTHENTICATIONFAILED] invalid credentials\r\n");
            Reply("* OK ready\r\nA1 OK login\r\n* BYE connection lost\r\n");
            Reply(Open(2) + StatusLine(0, 50));
            var run = await MailSyncService.RequestAsync(MailSyncTrigger.Background, CancellationToken.None);
            Equal(3, StreamSocket.Connections.Count - connections, "Every saved account attempted once");
            Equal(3, run.Results.Count, "Every saved account reported");
            Equal(active.Key, run.Results[0].AccountKey, "Active account first");
            Equal(offline.Key, run.Results[1].AccountKey, "Remaining accounts in address order");
            Equal(healthy.Key, run.Results[2].AccountKey, "Last saved account");
            Assert(run.Results[0].IsRejected && !run.Results[0].IsSuccess, "Rejected account reported: " + run.Results[0].Error);
            Assert(run.Results[1].IsRecoverable && !run.Results[1].IsSuccess, "Offline account recoverable");
            Assert(run.Results[2].IsSuccess && run.Results[2].IsBaseline, "Later account continues after failures");
            Assert(!SyncStateStore.Load(active.Key).IsBaselineInitialized, "Rejected state not advanced");
            Assert(!SyncStateStore.Load(offline.Key).IsBaselineInitialized, "Offline state not advanced");
            Assert(SyncStateStore.Load(healthy.Key).IsBaselineInitialized, "Healthy state saved");
            bool rejectedCredentialKept = false;
            foreach (var entry in PasswordVault.Entries)
                if (string.Equals(entry.UserName, active.Address, StringComparison.OrdinalIgnoreCase))
                    rejectedCredentialKept = true;
            Assert(!rejectedCredentialKept, "Rejected credential must be removed");

            // The rejected account is gone; the remaining accounts are retried
            // sequentially and the healthy one advances normally.
            Reply(Open(2) + StatusLine(0, 50));
            Reply(Open(2) + StatusLine(0, 51) + "* SEARCH 50\r\nA4 OK search\r\n" +
                Fetch(Part("late"), uid: 50) + "A5 OK fetch\r\n");
            var retry = await MailSyncService.RequestAsync(MailSyncTrigger.Background, CancellationToken.None);
            Equal(2, retry.Results.Count, "Rejected account removed from the next pass");
            Equal(offline.Key, retry.Results[0].AccountKey, "Fallback account runs first");
            Assert(retry.ResultFor(healthy.Key).IsSuccess, "Healthy account still synchronized");
            Equal(1, retry.ResultFor(healthy.Key).NewMessages.Count, "New mail after the previous pass");
            Equal(50L, SyncStateStore.Load(healthy.Key).HighWaterUid, "Healthy high-water advanced");
        }
        finally
        {
            SyncStateStore.Clear(active.Key);
            SyncStateStore.Clear(offline.Key);
            SyncStateStore.Clear(healthy.Key);
            await ResetAccounts();
        }
    }

    private static async Task SyncCoalescingCases()
    {
        await ResetAccounts();
        PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", Account.Address, Account.Password));
        await AuthService.InitializeAsync();
        SyncStateStore.Clear(Account.Key);
        int notifications = 0;
        EventHandler<MailSyncCompletedEventArgs> onInbox = (sender, args) => notifications++;
        MailSyncService.InboxChanged += onInbox;
        int connections = StreamSocket.Connections.Count;
        try
        {
            StreamSocket.DelayMilliseconds = 40;
            Reply(Open(1) + StatusLine(0, 50));
            Reply(Open(1) + StatusLine(1, 51) + "* SEARCH 50\r\nA4 OK search\r\n" +
                Fetch(Part("new"), uid: 50) + "A5 OK fetch\r\n");

            var first = MailSyncService.RequestAsync(MailSyncTrigger.Foreground, CancellationToken.None);
            var second = MailSyncService.RequestAsync(MailSyncTrigger.Foreground, CancellationToken.None);
            var third = MailSyncService.RequestAsync(MailSyncTrigger.Foreground, CancellationToken.None);
            Assert(ReferenceEquals(second, third), "Overlapping triggers share one follow-up");
            var runs = await Task.WhenAll(first, second, third);
            Equal(2, StreamSocket.Connections.Count - connections,
                "One pass plus one coalesced follow-up, never a parallel duplicate");
            Equal(1, runs[0].Results[0].NewMessages.Count, "The follow-up saw the new mail");
            Equal("INBOX:7:50", runs[1].Results[0].NewMessages[0].Id, "Follow-up result shared");
            Equal(2, notifications, "Every actual foreground pass reconciles once");
        }
        finally
        {
            StreamSocket.DelayMilliseconds = 0;
            MailSyncService.InboxChanged -= onInbox;
            SyncStateStore.Clear(Account.Key);
            await ResetAccounts();
        }
    }

    private static async Task SyncAccountScopeCases()
    {
        await ResetAccounts();
        var active = new MailAccount("scope-a@example.com", "aaaaaaaaaaaaaaaa");
        var other = new MailAccount("scope-b@example.com", "bbbbbbbbbbbbbbbb");
        PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", active.Address, active.Password));
        PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", other.Address, other.Password));
        AccountStore.SetActiveAddress(active.Address);
        await AuthService.InitializeAsync();
        SyncStateStore.Clear(active.Key);
        SyncStateStore.Clear(other.Key);
        int connections = StreamSocket.Connections.Count;
        try
        {
            Reply(Open(1) + StatusLine(0, 50));
            var activeRun = await MailSyncService.RequestAsync(MailSyncTrigger.Foreground,
                MailSyncScope.ActiveOnly, active.Key, CancellationToken.None);
            Equal(MailSyncScope.ActiveOnly, activeRun.Scope, "Live scope");
            Equal(active.Key, activeRun.AccountKey, "Captured live account");
            Equal(1, activeRun.Results.Count, "Active-only touched another account");
            Equal(active.Key, activeRun.Results[0].AccountKey, "Wrong active-only account");
            Equal(1, StreamSocket.Connections.Count - connections, "Active-only connection count");

            Reply(Open(1) + StatusLine(0, 51) + "* SEARCH\r\nA4 OK search\r\n");
            Reply(Open(2) + StatusLine(0, 70));
            var all = await MailSyncService.RequestAsync(MailSyncTrigger.Background,
                MailSyncScope.AllAccounts, null, CancellationToken.None);
            Equal(MailSyncScope.AllAccounts, all.Scope, "Manual/all-account scope");
            Equal(2, all.Results.Count, "All-account pass skipped an account");
            Assert(all.ResultFor(active.Key) != null && all.ResultFor(other.Key) != null,
                "All-account results are incomplete");

            StreamSocket.DelayMilliseconds = 80;
            Reply(Open(1) + StatusLine(0, 52) + "* SEARCH\r\nA4 OK search\r\n");
            var changing = MailSyncService.RequestAsync(MailSyncTrigger.Foreground,
                MailSyncScope.ActiveOnly, active.Key, CancellationToken.None);
            await Task.Delay(15);
            Assert(await AuthService.SwitchAccountAsync(other.Address), "Scope test account switch failed");
            var discarded = await changing;
            Assert(discarded.IsCancelled && discarded.Results.Count == 0,
                "A live pass switched to or published after the new active account");
        }
        finally
        {
            StreamSocket.DelayMilliseconds = 0;
            SyncStateStore.Clear(active.Key);
            SyncStateStore.Clear(other.Key);
            await ResetAccounts();
        }
    }

    private static async Task SyncRemovalLifecycleCases()
    {
        await GoalDAddAccounts("remove-sync-a@example.com", "remove-sync-b@example.com");
        const string first = "remove-sync-a@example.com";
        const string second = "remove-sync-b@example.com";
        GoalDResetStores(first, second);
        GoalDSaveBaseline(first, 1);
        GoalDSaveBaseline(second, 1);
        MailNotificationService.EnsureSubscribed();
        try
        {
            bool removed = false;
            StreamSocket.ConnectedAsync = async socket =>
            {
                if (removed) return;
                removed = true;
                Assert(await AuthService.RemoveSavedAccountAsync(first),
                    "Could not remove the captured sync account");
            };
            Reply(Open(1) + StatusLine(1, 101) + "* SEARCH 100\r\nA4 OK search\r\n" +
                HeaderFetch(SyncHeader("Removed <removed@example.com>", "Must not publish"), 100) + "A5 OK fetch\r\n");
            Reply(Open(1) + StatusLine(0, 101) + "* SEARCH\r\nA4 OK search\r\n");
            var run = await MailSyncService.RequestAsync(MailSyncTrigger.Background,
                MailSyncScope.AllAccounts, null, CancellationToken.None);
            Assert(removed, "Sync removal fixture did not run");
            Assert(run.ResultFor(first) == null && run.ResultFor(second) != null,
                "Removed account committed a result or blocked the remaining account");
            Assert(!SyncStateStore.Load(first).IsBaselineInitialized,
                "Captured sync restored state after account removal purge");
            Assert(!ToastNotifier.Shown.Any(toast => toast.Group == MailNotificationService.GetGroup(first)),
                "Captured sync published a toast after account removal");
            Assert(!NotificationLaunchStore.TryGet(first, "INBOX:7:100", out NotificationLaunchRecord record),
                "Captured sync restored launch metadata after account removal");
        }
        finally
        {
            StreamSocket.ConnectedAsync = null;
            GoalDResetStores(first, second);
            await ResetAccounts();
        }
    }

    private static async Task SyncIndependentCoalescingCases()
    {
        await ResetAccounts();
        var active = new MailAccount("coalesce-a@example.com", "aaaaaaaaaaaaaaaa");
        var other = new MailAccount("coalesce-b@example.com", "bbbbbbbbbbbbbbbb");
        PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", active.Address, active.Password));
        PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", other.Address, other.Password));
        AccountStore.SetActiveAddress(active.Address);
        await AuthService.InitializeAsync();
        SyncStateStore.Clear(active.Key);
        SyncStateStore.Clear(other.Key);
        int inboxChanges = 0;
        EventHandler<MailSyncCompletedEventArgs> onInbox = (sender, args) => inboxChanges++;
        MailSyncService.InboxChanged += onInbox;
        int connections = StreamSocket.Connections.Count;
        var cancellation = new CancellationTokenSource();
        try
        {
            StreamSocket.DelayMilliseconds = 50;
            Reply(Open(1) + StatusLine(0, 50));
            Reply(Open(1) + StatusLine(1, 51) + "* SEARCH 50\r\nA4 OK search\r\n" +
                HeaderFetch(SyncHeader("Broker <b@example.com>", "Broker follow-up"), uid: 50) + "A5 OK fetch\r\n");
            Reply(Open(1) + StatusLine(0, 70));

            var initial = MailSyncService.RequestAsync(MailSyncTrigger.Foreground,
                MailSyncScope.ActiveOnly, active.Key, CancellationToken.None);
            await Task.Delay(10);
            var cancelledPending = MailSyncService.RequestAsync(MailSyncTrigger.Foreground,
                MailSyncScope.ActiveOnly, active.Key, cancellation.Token);
            var broker = MailSyncService.RequestAsync(MailSyncTrigger.Background,
                MailSyncScope.ActiveOnly, active.Key, CancellationToken.None);
            var allAccounts = MailSyncService.RequestAsync(MailSyncTrigger.Background,
                MailSyncScope.AllAccounts, null, CancellationToken.None);
            var expiringWake = MailSyncService.RequestAsync(MailSyncTrigger.Background,
                MailSyncScope.ActiveOnly, active.Key, cancellation.Token);
            cancellation.Cancel();
            await Throws<OperationCanceledException>(async () => { await expiringWake; });
            await Throws<OperationCanceledException>(async () => { await cancelledPending; });

            await Task.WhenAll(initial, broker, allAccounts);
            var followUp = await broker;
            Assert(!followUp.IsCancelled, "A caller token cancelled the shared broker follow-up");
            Equal(MailSyncTrigger.Background, followUp.Trigger,
                "Background provenance was lost during coalescing");
            Equal(MailSyncScope.AllAccounts, followUp.Scope, "AllAccounts did not win the merged scope");
            Equal(2, followUp.Results.Count, "Merged all-account follow-up was incomplete");
            Equal(1, followUp.ResultFor(active.Key).NewMessages.Count, "Broker arrival missing");
            Equal(3, StreamSocket.Connections.Count - connections,
                "Cancelled pending wait starved or duplicated the shared follow-up");
            Equal(1, inboxChanges, "Merged background pass raised a foreground inbox event");
        }
        finally
        {
            cancellation.Dispose();
            StreamSocket.DelayMilliseconds = 0;
            MailSyncService.InboxChanged -= onInbox;
            SyncStateStore.Clear(active.Key);
            SyncStateStore.Clear(other.Key);
            await ResetAccounts();
        }
    }

    // The sign-in re-ensure is deliberately fire-and-forget in shipping code,
    // so the check waits for the registration to appear instead of assuming a
    // scheduling order.
    private static int MailTaskCount() => BackgroundTaskRegistration.AllTasks.Values
        .Count(task => task.Name == BackgroundSyncService.TaskName);

    private static async Task<bool> WaitForMailTaskAsync(int milliseconds = 2000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (DateTime.UtcNow < deadline)
        {
            if (MailTaskCount() > 0) return true;
            await Task.Delay(10);
        }
        return MailTaskCount() > 0;
    }

    private static async Task BackgroundRegistrationCases()
    {
        await ResetAccounts();
        PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", Account.Address, Account.Password));
        await AuthService.InitializeAsync();
        BackgroundTaskRegistration.ResetForTests();
        BackgroundSyncService.ResetForTests();
        BackgroundExecutionManager.ResetForTests();
        var settings = MailUpdateSettings.Current;
        bool enabled = settings.BackgroundChecksEnabled;
        int interval = settings.BackgroundIntervalMinutes;
        try
        {
            settings.BackgroundChecksEnabled = true;
            settings.BackgroundIntervalMinutes = 15;
            var status = await BackgroundSyncService.EnsureRegisteredAsync();
            Equal(BackgroundSyncRegistrationStatus.Registered, status.Status, "First registration");
            Equal(15, status.IntervalMinutes, "Registered interval reported");
            Equal(1, MailTaskCount(), "One registration");
            var registration = (BackgroundTaskRegistration)BackgroundTaskRegistration.AllTasks.Values.Single(t => t.Name == BackgroundSyncService.TaskName);
            var trigger = registration.Trigger as TimeTrigger;
            Assert(trigger != null && trigger.FreshnessTime == 15 && !trigger.OneShot,
                "Recurring 15-minute TimeTrigger");
            Assert(registration.IsNetworkRequested, "IsNetworkRequested must be true");
            Assert(registration.Conditions.OfType<SystemCondition>()
                .Any(condition => condition.ConditionType == SystemConditionType.InternetAvailable),
                "InternetAvailable condition missing");
            Assert(BackgroundTaskBuilder.Created.All(builder => builder.TaskEntryPoint == null),
                "In-process task must not set TaskEntryPoint");
            Equal(1, BackgroundExecutionManager.RequestCount, "Access requested once");

            var again = await BackgroundSyncService.EnsureRegisteredAsync();
            Equal(BackgroundSyncRegistrationStatus.AlreadyRegistered, again.Status, "Stable re-registration");
            Equal(1, MailTaskCount(), "No duplicate registrations");

            // Interval change replaces the task exactly once.
            settings.BackgroundIntervalMinutes = 30;
            var changed = await BackgroundSyncService.EnsureRegisteredAsync();
            Equal(BackgroundSyncRegistrationStatus.Registered, changed.Status, "Interval change re-registers");
            Equal(1, MailTaskCount(), "Interval change leaves one task");
            Assert(registration.IsUnregistered, "Old interval registration removed");
            var current = (BackgroundTaskRegistration)BackgroundTaskRegistration.AllTasks.Values.Single(t => t.Name == BackgroundSyncService.TaskName);
            Equal(30u, ((TimeTrigger)current.Trigger).FreshnessTime, "Re-registered interval");

            settings.BackgroundIntervalMinutes = 60;
            var slower = await BackgroundSyncService.EnsureRegisteredAsync();
            Equal(BackgroundSyncRegistrationStatus.Registered, slower.Status, "Second interval change re-registers");
            Equal(1, MailTaskCount(), "Second interval change leaves one task");
            Assert(current.IsUnregistered, "Thirty-minute registration removed");
            var latest = (BackgroundTaskRegistration)BackgroundTaskRegistration.AllTasks.Values.Single(t => t.Name == BackgroundSyncService.TaskName);
            Equal(60u, ((TimeTrigger)latest.Trigger).FreshnessTime, "Sixty-minute interval");

            // Disabling unregisters and performs no access request.
            settings.BackgroundChecksEnabled = false;
            int requestsBefore = BackgroundExecutionManager.RequestCount;
            var disabled = await BackgroundSyncService.EnsureRegisteredAsync();
            Equal(BackgroundSyncRegistrationStatus.Disabled, disabled.Status, "Disabled status");
            Equal(0, BackgroundTaskRegistration.AllTasks.Count, "Disabled removes the registration");
            Equal(requestsBefore, BackgroundExecutionManager.RequestCount, "Disabled must not request access");

            // Denied access is reported cleanly, registers nothing and never throws.
            settings.BackgroundChecksEnabled = true;
            foreach (var denied in new[]
            {
                BackgroundAccessStatus.DeniedByUser,
                BackgroundAccessStatus.DeniedBySystemPolicy,
                BackgroundAccessStatus.Denied
            })
            {
                BackgroundExecutionManager.NextStatus = denied;
                var result = await BackgroundSyncService.EnsureRegisteredAsync();
                Assert(result.IsDenied && result.Status == BackgroundSyncRegistrationStatus.Denied,
                    "Denied access reported: " + denied);
                Equal(denied, result.Access, "Denial source exposed to Settings");
                Equal(0, BackgroundTaskRegistration.AllTasks.Count, "Denied access registers nothing");
            }

            // AllowedSubjectToSystemPolicy is honored, not treated as denial.
            BackgroundExecutionManager.NextStatus = BackgroundAccessStatus.AllowedSubjectToSystemPolicy;
            var allowed = await BackgroundSyncService.EnsureRegisteredAsync();
            Assert(allowed.IsRegistered, "AllowedSubjectToSystemPolicy accepted");
            Equal(1, MailTaskCount(), "System-policy registration");

            // H2: a successful foreground sign-in re-ensures the TimeTrigger,
            // so the first account and sign-out -> sign-in restore background
            // checks without a relaunch.
            settings.BackgroundChecksEnabled = true;
            settings.BackgroundIntervalMinutes = 15;
            await AuthService.SignOutAsync();
            BackgroundTaskRegistration.ResetForTests();
            BackgroundExecutionManager.ResetForTests();
            Reply(Open());
            // Explicit re-authentication uses a new secret, which clears the
            // old sign-out tombstone only after verification/save succeeds.
            SignInDialog.NextSecret = "cccccccccccccccc";
            Assert(await AuthService.SignInAsync(), "Sign-in for background restore failed");
            Assert(await WaitForMailTaskAsync(), "Sign-in did not restore the background TimeTrigger");
            Equal(1, MailTaskCount(), "Sign-in registered more than one TimeTrigger");
            var restored = BackgroundTaskRegistration.AllTasks.Values
                .First(task => task.Name == BackgroundSyncService.TaskName) as BackgroundTaskRegistration;
            Assert(restored != null && restored.Trigger is TimeTrigger &&
                ((TimeTrigger)restored.Trigger).FreshnessTime == 15,
                "Sign-in restored the wrong TimeTrigger interval");

            // A repeated sign-in re-ensures the same registration instead of
            // adding a second task.
            Reply(Open());
            Assert(await AuthService.SignInAsync(), "Repeated sign-in failed");
            Assert(await WaitForMailTaskAsync(), "Repeated sign-in lost the TimeTrigger");
            Equal(1, MailTaskCount(), "Repeated sign-in duplicated the TimeTrigger");

            // Disabled background checks stay disabled: sign-in neither
            // registers a task nor requests access while the preference is off.
            settings.BackgroundChecksEnabled = false;
            await AuthService.SignOutAsync();
            BackgroundTaskRegistration.ResetForTests();
            BackgroundExecutionManager.ResetForTests();
            Reply(Open());
            SignInDialog.NextSecret = "dddddddddddddddd";
            Assert(await AuthService.SignInAsync(), "Sign-in with disabled background checks failed");
            await Task.Delay(50);
            Equal(0, BackgroundTaskRegistration.AllTasks.Count, "Disabled sign-in registered a timer");
            Equal(0, BackgroundExecutionManager.RequestCount, "Disabled sign-in requested background access");
        }
        finally
        {
            settings.BackgroundChecksEnabled = enabled;
            settings.BackgroundIntervalMinutes = interval;
            BackgroundSyncService.ResetForTests();
            BackgroundTaskRegistration.ResetForTests();
            BackgroundExecutionManager.ResetForTests();
            SignInDialog.NextSecret = Account.Password;
            await ResetAccounts();
        }
    }

    private sealed class FakeBackgroundTask : IBackgroundTaskInstance
    {
        public Guid InstanceId { get; } = Guid.NewGuid();
        public BackgroundTaskRegistration Task { get; set; }
        public object TriggerDetails { get; set; }
        public uint Progress { get; set; }
        public uint SuspendedCount => 0;
        public int DeferralRequests;
        public BackgroundTaskDeferral Deferral { get; private set; }
#pragma warning disable 67
        public event BackgroundTaskCanceledEventHandler Canceled;
#pragma warning restore 67
        public BackgroundTaskDeferral GetDeferral()
        {
            DeferralRequests++;
            Deferral = new BackgroundTaskDeferral();
            return Deferral;
        }
        public void RaiseCanceled()
        {
            Canceled?.Invoke(this, BackgroundTaskCancellationReason.Abort);
        }
    }

    private static async Task BackgroundActivationCases()
    {
        BackgroundTaskRegistration.ResetForTests();
        BackgroundSyncService.ResetForTests();
        BackgroundExecutionManager.ResetForTests();
        var settings = MailUpdateSettings.Current;
        bool enabled = settings.BackgroundChecksEnabled;
        int interval = settings.BackgroundIntervalMinutes;
        int notifications = 0;
        EventHandler<MailSyncCompletedEventArgs> onInbox = (sender, args) => notifications++;
        MailSyncService.InboxChanged += onInbox;
        try
        {
            settings.BackgroundChecksEnabled = true;
            settings.BackgroundIntervalMinutes = 15;
            await ResetAccounts();
            SyncStateStore.Clear(Account.Key);
            int connections = StreamSocket.Connections.Count;

            // Signed out: no network, and the deferral is still completed.
            var signedOut = new FakeBackgroundTask();
            await BackgroundSyncService.RunActivationAsync(signedOut, null);
            Equal(1, signedOut.DeferralRequests, "Deferral requested for a signed-out activation");
            Assert(signedOut.Deferral.IsCompleted, "Signed-out deferral completed");
            Equal(BackgroundSyncRunStatus.SignedOut, BackgroundSyncService.LastRun.Status, "Signed-out status");
            Equal(connections, StreamSocket.Connections.Count, "Signed-out run must not use the network");

            // Background disabled: no network even with stored credentials.
            PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", Account.Address, Account.Password));
            await AuthService.InitializeAsync();
            settings.BackgroundChecksEnabled = false;
            var disabled = new FakeBackgroundTask();
            await BackgroundSyncService.RunActivationAsync(disabled, null);
            Equal(BackgroundSyncRunStatus.Disabled, BackgroundSyncService.LastRun.Status, "Disabled status");
            Assert(disabled.Deferral.IsCompleted, "Disabled deferral completed");
            Equal(connections, StreamSocket.Connections.Count, "Disabled run must not use the network");

            // A normal pass reuses the App-provided deferral and stays silent.
            settings.BackgroundChecksEnabled = true;
            Reply(Open(1) + StatusLine(0, 50));
            var instance = new FakeBackgroundTask();
            var deferral = instance.GetDeferral();
            await BackgroundSyncService.RunActivationAsync(instance, deferral);
            Assert(deferral.IsCompleted, "Provided deferral completed");
            Equal(1, instance.DeferralRequests, "App-provided deferral not duplicated");
            Equal(BackgroundSyncRunStatus.Completed, BackgroundSyncService.LastRun.Status, "Completed status");
            Assert(BackgroundSyncService.LastRun.Sync.Results[0].IsBaseline, "Background baseline");
            Equal(0, notifications, "Background runs must not notify the visible page");

            Assert(BackgroundSyncService.LastTimerCheckUtc.HasValue && BackgroundSyncService.LastAttemptUtc.HasValue &&
                BackgroundSyncService.LastTimerCheckUtc >= BackgroundSyncService.LastAttemptUtc, "Timer success missing from Settings");
            // Simulate process loss while keeping the saved baseline and vault.
            var savedCredential = PasswordVault.Entries.Single();
            var savedBaseline = SyncStateStore.Load(Account.Key);
            await ResetAccounts();
            Assert(SyncStateStore.Save(savedBaseline), "Could not restore the cold activation baseline");
            Assert(!AuthService.IsAuthenticated, "Cold activation fixture retained the foreground account");
            PasswordVault.Entries.Add(savedCredential);
            MailNotificationService.ResetForTests();
            MailNotificationService.EnsureSubscribed();
            settings.NotificationsEnabled = true;
            int beforeToast = ToastNotifier.Shown.Count;
            Reply(Open(1) + StatusLine(1, 51) + "* SEARCH 50\r\nA4 OK search\r\n" +
                HeaderFetch(SyncHeader("Sender", "Timer arrival"), 50) + "A5 OK fetch\r\n");
            var arrival = new FakeBackgroundTask();
            await BackgroundSyncService.RunActivationAsync(arrival, null);
            Assert(arrival.Deferral.IsCompleted && ToastNotifier.Shown.Count == beforeToast + 1 &&
                !ToastNotifier.Shown.Last().SuppressPopup, "Scheduled mail check did not publish a background toast");

            // Task cancellation is linked and still completes the deferral. The
            // scripted read has no reply and can finish only if cancellation also
            // reaches the underlying background-only IMAP operation.
            var canceled = new FakeBackgroundTask();
            var blockedRead = GoalEScript("");
            DateTime successfulBeforeCancel = SyncStateStore.Load(Account.Key).LastSuccessfulSyncUtc;
            StreamSocket.ConnectedAsync = socket =>
            {
                canceled.RaiseCanceled();
                return Task.CompletedTask;
            };
            await BackgroundSyncService.RunActivationAsync(canceled, null);
            Assert(canceled.Deferral.IsCompleted, "Cancelled deferral completed");
            Equal(BackgroundSyncRunStatus.Cancelled, BackgroundSyncService.LastRun.Status, "Cancelled status");
            StreamSocket.ConnectedAsync = null;
            await Task.Delay(50);
            Equal(successfulBeforeCancel, SyncStateStore.Load(Account.Key).LastSuccessfulSyncUtc,
                "Background work committed after its activation was canceled");

            // A dropped session reports a recoverable result and still completes.
            Reply("* OK ready\r\nA1 OK login\r\n* BYE connection lost\r\n");
            var offline = new FakeBackgroundTask();
            await BackgroundSyncService.RunActivationAsync(offline, null);
            Assert(offline.Deferral.IsCompleted, "Offline deferral completed");
            Assert(BackgroundSyncService.LastAttemptUtc > BackgroundSyncService.LastTimerCheckUtc,
                "Failed timer check masked the last successful check");
            Equal(BackgroundSyncRunStatus.Partial, BackgroundSyncService.LastRun.Status, "Offline run reported");
            Assert(BackgroundSyncService.LastRun.Sync.Results[0].IsRecoverable, "Offline result recoverable");

            // Only a foreground pass reconciles the visible page.
            Reply(Open(1) + StatusLine(0, 51) + "* SEARCH\r\nA4 OK search\r\n");
            var foreground = await MailSyncService.RequestAsync(MailSyncTrigger.Foreground, CancellationToken.None);
            Assert(!foreground.IsCancelled, "Foreground pass completed");
            Assert(foreground.Results[0].IsSuccess, "Foreground result successful: " +
                (foreground.IsCancelled ? "cancelled" : foreground.Results[0].Error));
            Equal(1, notifications, "Foreground sync notifies the visible page");
        }
        finally
        {
            MailSyncService.InboxChanged -= onInbox;
            StreamSocket.ConnectedAsync = null;
            settings.BackgroundChecksEnabled = enabled;
            settings.BackgroundIntervalMinutes = interval;
            BackgroundSyncService.ResetForTests();
            BackgroundTaskRegistration.ResetForTests();
            BackgroundExecutionManager.ResetForTests();
            SyncStateStore.Clear(Account.Key);
            await ResetAccounts();
        }
    }

    // ---- Goal D helpers ----
    private static Email GoalDEmail(string id, string from, string subject)
    {
        return new Email
        {
            Id = id,
            From = from,
            To = "me@example.com",
            Subject = subject,
            Snippet = "preview snippet",
            Body = "preview body",
            Timestamp = new DateTime(2026, 12, 16, 10, 0, 0, DateTimeKind.Utc)
        };
    }

    private static MailSyncResult GoalDResult(string accountKey, string address, string validity,
        bool baseline, int newMessageCount, params Email[] emails)
    {
        return new MailSyncResult(MailSyncTrigger.Background, accountKey, address)
        {
            UidValidity = validity,
            UidNext = 1000,
            UnreadCount = Math.Max(0, newMessageCount),
            NewMessages = Array.AsReadOnly(emails == null ? new Email[0] : emails),
            NewMessageCount = newMessageCount,
            IsBaseline = baseline,
            IsSuccess = true
        };
    }

    private static void GoalDSaveBaseline(string key, int unread, string validity = "7", long highWater = 99, long notified = 99)
    {
        Assert(SyncStateStore.Save(new SyncState
        {
            AccountKey = key,
            UidValidity = validity,
            HighWaterUid = highWater,
            UnreadCount = unread,
            LastSuccessfulSyncUtc = DateTime.UtcNow,
            IsBaselineInitialized = true,
            NotifiedUidValidity = validity,
            LastNotifiedUid = notified,
            LastNewMessageCount = 0
        }), "Goal D baseline save failed for " + key);
    }

    private static void GoalDResetStores(params string[] keys)
    {
        foreach (var key in keys)
        {
            NotificationLaunchStore.ClearAccount(key);
            TileMessageStore.Clear(key);
            SyncStateStore.Clear(key);
        }
        MailNotificationService.ResetForTests();
        LiveTileService.ResetForTests();
        ToastNotificationManager.ResetForTests();
        TileUpdateManager.ResetForTests();
        BadgeUpdateManager.ResetForTests();
        var settings = MailUpdateSettings.Current;
        settings.NotificationsEnabled = true;
        settings.NotifyWhileForeground = false;
        settings.ShowMessageDetails = true;
    }

    private static async Task GoalDAddAccounts(params string[] addresses)
    {
        await ResetAccounts();
        string[] passwords = { "aaaaaaaaaaaaaaaa", "bbbbbbbbbbbbbbbb", "cccccccccccccccc" };
        for (int i = 0; i < addresses.Length; i++)
            PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", addresses[i], passwords[i % passwords.Length]));
        await AuthService.InitializeAsync();
    }

    private static List<string> ToastTexts(ToastNotification toast)
    {
        var doc = XDocument.Parse(toast.Content.GetXml());
        return doc.Descendants("text").Select(e => e.Value).ToList();
    }

    private static string ToastLaunch(ToastNotification toast)
    {
        var doc = XDocument.Parse(toast.Content.GetXml());
        return (string)doc.Root.Attribute("launch");
    }

    private sealed class GoalDFakeNavigator : IToastActivationNavigator
    {
        internal readonly List<Email> Messages = new List<Email>();
        internal readonly List<string> MessageAccounts = new List<string>();
        internal readonly List<string> InboxAccounts = new List<string>();
        internal int InboxCalls;
        internal bool FailMessage;
        public Task<bool> ShowInboxAsync(string accountKey)
        {
            InboxCalls++;
            InboxAccounts.Add(accountKey);
            return Task.FromResult(true);
        }
        public Task<bool> ShowMessageAsync(string accountKey, Email email)
        {
            if (FailMessage) return Task.FromResult(false);
            Messages.Add(email);
            MessageAccounts.Add(accountKey);
            return Task.FromResult(true);
        }
    }

    private static async Task CursorRecoveryCases()
    {
        await GoalEAccountAsync(Account.Address);
        GoalDResetStores(Account.Key);
        GoalDSaveBaseline(Account.Key, 0, highWater: 49, notified: 49);
        MailNotificationService.EnsureSubscribed();
        try
        {
            int connections = StreamSocket.Connections.Count;
            ApplicationDataContainer.FailCursorReads = true;
            var failed = await MailSyncService.RequestAsync(MailSyncTrigger.Background, CancellationToken.None);
            Assert(failed.Results.Single().IsRecoverable && !failed.Results.Single().IsSuccess &&
                StreamSocket.Connections.Count == connections, "Failed read attempted IMAP or silently reset");
            Assert(!SyncStateStore.RecordNotification(Account.Key, "7", 50, 1) &&
                !SyncStateStore.RepairInvalid(Account.Key), "Outage allowed destructive mutation");
            ApplicationDataContainer.FailCursorReads = false;
            var state = SyncStateStore.Load(Account.Key);
            Assert(state.HighWaterUid == 49 && state.LastNotifiedUid == 49, "Failed read overwrote a cursor");
            Reply(ArrivalReply(50));
            await MailSyncService.RequestAsync(MailSyncTrigger.Background, CancellationToken.None);
            Reply(Open() + StatusLine(1, 51) + "* SEARCH\r\nA4 OK search\r\n");
            await MailSyncService.RequestAsync(MailSyncTrigger.Background, CancellationToken.None);
            Equal(1, ToastNotifier.Shown.Count, "Recovery must submit exactly once");
            var values = ApplicationData.Current.LocalSettings.Values;
            var storage = values.Single(pair => pair.Key.StartsWith("mail_sync_state_") &&
                pair.Value.ToString().Contains(Account.Key)).Key;
            values[storage] = "{broken";
            var invalid = await MailSyncService.RequestAsync(MailSyncTrigger.Background, CancellationToken.None);
            Assert(invalid.Results.Single().IsRecoverable && (string)values[storage] == "{broken",
                "Invalid record was overwritten");
            Assert(SyncStateStore.RepairInvalid(Account.Key), "Cannot repair invalid state");
            Reply(Open() + StatusLine(2, 60));
            var reset = await MailSyncService.RequestAsync(MailSyncTrigger.Background, CancellationToken.None);
            Assert(reset.Results.Single().IsBaseline && ToastNotifier.Shown.Count == 1 &&
                !SyncStateStore.RepairInvalid(Account.Key), "Repair replayed history or erased healthy data");
        }
        finally
        {
            ApplicationDataContainer.FailCursorReads = false;
            GoalDResetStores(Account.Key);
            await ResetAccounts();
        }
    }

    private static async Task SummaryRecoveryCases()
    {
        await GoalEAccountAsync(Account.Address);
        GoalDResetStores(Account.Key);
        GoalDSaveBaseline(Account.Key, 0, highWater: 49, notified: 49);
        MailNotificationService.EnsureSubscribed();
        try
        {
            var ids = Enumerable.Range(25, 30).Select(i => i * 2).ToList();
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (attempt == 2)
                {
                    ids.RemoveAt(0);
                    ids.Add(112);
                    ids.Add(117);
                }
                ToastNotifier.ThrowOnShow = attempt < 2;
                Reply(Open(ids.Count) + StatusLine(ids.Count, ids.Last() + 1) +
                    "* SEARCH " + string.Join(" ", ids) + "\r\nA4 OK search\r\n" +
                    string.Concat(ids.Skip(ids.Count - 25).Select(uid =>
                        HeaderFetch(SyncHeader("From", "Mail"), uid))) + "A5 OK fetch\r\n");
                var run = await MailSyncService.RequestAsync(MailSyncTrigger.Background, CancellationToken.None);
                var result = run.Results.Single();
                Equal(25, result.NewMessages.Count, "Exceeded preview budget");
                Equal(ids.Count, result.NewMessageCount, "Lost arrivals outside preview page");
                Equal(attempt < 2 ? 50L : 0L, SyncStateStore.Load(Account.Key).NotificationRetryUid, "Retry floor");
                Assert(StreamSocket.Connections.Last().Written.Contains("UID SEARCH UID 50:*"), "Incorrect retry search");
                MailNotificationService.ResetForTests();
                MailNotificationService.EnsureSubscribed();
                if (attempt == 0)
                {
                    ApplicationDataContainer.FailCursorReads = true;
                    await MailSyncService.RequestAsync(MailSyncTrigger.Background, CancellationToken.None);
                    ApplicationDataContainer.FailCursorReads = false;
                    Equal(50L, SyncStateStore.Load(Account.Key).NotificationRetryUid, "Pending retry erased");
                    Reply(Open() + StatusLine(0, 109) + "* SEARCH\r\nA4 OK search\r\n");
                    await MailSyncService.RequestAsync(MailSyncTrigger.Background, CancellationToken.None);
                    Equal(50L, SyncStateStore.Load(Account.Key).NotificationRetryUid, "One empty search lost pending mail");
                }
            }
            Assert(ToastTexts(ToastNotifier.Shown.Single()).First().Contains("31"), "Summary used preview count");
            Reply(Open() + StatusLine(31, 118) + "* SEARCH\r\nA4 OK search\r\n");
            await MailSyncService.RequestAsync(MailSyncTrigger.Background, CancellationToken.None);
            Equal(1, ToastNotifier.Shown.Count, "Restart replayed accepted summary");
        }
        finally
        {
            ApplicationDataContainer.FailCursorReads = false;
            GoalDResetStores(Account.Key);
            await ResetAccounts();
        }
    }

    private static async Task DeliveryScheduleCases()
    {
        string[] accounts = { Account.Key, "second@example.com", "third@example.com" };
        await GoalEAccountAsync(accounts);
        var settings = MailUpdateSettings.Current;
        bool enabled = settings.BackgroundChecksEnabled;
        try
        {
            settings.BackgroundChecksEnabled = true;
            foreach (var key in accounts) DeliveryStatus.Clear(key);
            var prior = BackgroundSyncService.LastTimerCheckUtc;
            foreach (var key in accounts)
            {
                Reply(Open() + StatusLine(0, 50) + "* SEARCH\r\nA4 OK search\r\n");
                Reply("* OK ready\r\nA1 OK login\r\n* BYE offline\r\n");
                Reply("* OK ready\r\nA1 OK login\r\n* BYE offline\r\n");
                var run = await BackgroundSyncService.RunBackgroundAsync(CancellationToken.None);
                Equal(key, run.Sync.Results.First().AccountKey, "Full-budget slot did not rotate");
                Equal(BackgroundSyncRunStatus.Partial, run.Status, "Failure masked by one success");
                Equal(prior, BackgroundSyncService.LastTimerCheckUtc, "Partial check advanced global success");
                string report = DeliveryStatus.Describe(key);
                Assert(report.Contains("Timer") && !report.Contains("@"), "Diagnostic source or privacy");
            }
        }
        finally
        {
            settings.BackgroundChecksEnabled = enabled;
            foreach (var key in accounts) { DeliveryStatus.Clear(key); SyncStateStore.Clear(key); }
            await ResetAccounts();
        }
    }

    private static async Task DismissalCases()
    {
        await GoalEAccountAsync(Account.Address);
        GoalDResetStores(Account.Key);
        GoalDSaveBaseline(Account.Key, 0, highWater: 49, notified: 49);
        try
        {
            var mail = GoalDEmail("INBOX:7:50", "From", "Mail");
            MailNotificationService.HandleResult(GoalDResult(Account.Key, Account.Address, "7", false, 1, mail));
            var shown = ToastNotifier.Shown.Single();
            var other = new ToastNotification(shown.Content) { Tag = shown.Tag, Group = "other" };
            ToastNotifier.Shown.Add(other);
            Reply(Open() + "* 1 FETCH (UID 50)\r\nA3 OK exists\r\nA4 NO failed\r\n");
            await Throws<IOException>(() => EmailService.MarkReadAsync(mail.Id, CancellationToken.None));
            Equal(2, ToastNotifier.Shown.Count, "Failed read dismissed a toast");
            Reply(Open() + "* 1 FETCH (UID 50)\r\nA3 OK exists\r\nA4 OK stored\r\n");
            await EmailService.MarkReadAsync(mail.Id, CancellationToken.None);
            Equal(other, ToastNotifier.Shown.Single(), "Dismissal crossed accounts");
        }
        finally { GoalDResetStores(Account.Key); await ResetAccounts(); }
    }

    private static async Task InterruptedNotificationCases()
    {
        await GoalEAccountAsync(Account.Address);
        try
        {
            MailUpdateSettings.Current.NotificationsEnabled = true;
            MailNotificationService.ResetForTests();
            // No completion subscriber models termination after saving the
            // mailbox but before the background run can submit a toast.
            Reply(ArrivalReply(50));
            var first = await MailSyncService.RequestAsync(MailSyncTrigger.Background, CancellationToken.None);
            Assert(first.ResultFor(Account.Key).HasNewArrivals, "Missing initial arrival");
            var saved = SyncStateStore.Load(Account.Key);
            Equal(50L, saved.HighWaterUid, "Arrival not saved");
            Equal(50L, saved.NotificationRetryUid, "Interrupted submission lost its retry cursor");
            MailNotificationService.EnsureSubscribed();
            int before = ToastNotifier.Shown.Count;
            Reply(ArrivalReply(50));
            var replay = await MailSyncService.RequestAsync(MailSyncTrigger.Background, CancellationToken.None);
            Assert(!replay.ResultFor(Account.Key).HasNewArrivals, "Retry counted twice in the Inbox");
            Assert(StreamSocket.Connections.Last().Written.Contains("UID SEARCH UID 50:*"), "Skipped undelivered UID");
            Equal(before + 1, ToastNotifier.Shown.Count, "Missing retry toast");
            Equal(0L, SyncStateStore.Load(Account.Key).NotificationRetryUid, "Successful replay still pending");

            var large = Enumerable.Range(100, 25).Select(uid =>
            {
                var mail = GoalDEmail("INBOX:7:" + uid, new string('界', 200), new string('界', 300));
                mail.To = new string('界', 200);
                mail.Snippet = new string('界', 500);
                return mail;
            }).ToArray();
            Assert(NotificationLaunchStore.RecordBatch(Account.Key, large, true), "Large preview batch blocked toast");
            NotificationLaunchRecord latest;
            Assert(NotificationLaunchStore.TryGet(Account.Key, "INBOX:7:124", out latest) &&
                latest.Subject == large.Last().Subject, "Newest multibyte launch record was unreadable");
        }
        finally { await GoalEResetAsync(); }
    }

    private static async Task GoalDToastCases()
    {
        await GoalDAddAccounts("me@example.com");
        var key = Account.Key;
        GoalDSaveBaseline(key, 1);
        GoalDResetStores(key);
        GoalDSaveBaseline(key, 1);
        MailNotificationService.EnsureSubscribed();
        MailNotificationService.EnsureSubscribed();
        try
        {
            // Real sync pass through the subscribed handler: exactly one toast.
            int connections = StreamSocket.Connections.Count;
            Reply(Open(1) + StatusLine(1, 101) + "* SEARCH 100\r\nA4 OK search\r\n" +
                HeaderFetch(SyncHeader("Alice <alice@example.com>", "Hello there"), uid: 100) + "A5 OK fetch\r\n");
            var run = await MailSyncService.RequestAsync(MailSyncTrigger.Background, CancellationToken.None);
            Equal(1, StreamSocket.Connections.Count - connections, "Goal D integration connection");
            Assert(run.Results[0].IsSuccess && run.Results[0].NewMessages.Count == 1, "Goal D integration result");
            Equal(string.Empty, run.Results[0].NewMessages[0].Body, "Sync result notification body empty");
            Equal(string.Empty, run.Results[0].NewMessages[0].Snippet, "Sync result notification snippet empty");
            Equal(1, ToastNotifier.Shown.Count, "Subscribed sync shows exactly one toast");
            Assert(!ToastNotifier.Shown[0].SuppressPopup, "Background toast should not suppress popup");
            Assert(ToastTexts(ToastNotifier.Shown[0]).Any(t => t.Contains("Alice")) &&
                ToastTexts(ToastNotifier.Shown[0]).Any(t => t.Contains("Hello there")),
                "Header-only sync toast lacks sender/subject");

            // The same UID from a second source (direct entry) is deduped.
            var first = GoalDEmail("INBOX:7:100", "Alice <alice@example.com>", "Hello there");
            Equal(0, MailNotificationService.HandleResult(
                GoalDResult(key, "me@example.com", "7", false, 1, first)), "Duplicate source suppressed");
            Equal(1, ToastNotifier.Shown.Count, "Duplicate source stacked a toast");

            // One new message -> single-message toast targeted to that Email.
            var single = GoalDEmail("INBOX:7:101", "Bob <bob@example.com>", "Lunch?");
            Equal(1, MailNotificationService.HandleResult(
                GoalDResult(key, "me@example.com", "7", false, 1, single)), "Single toast shown");
            Equal(2, ToastNotifier.Shown.Count, "Single toast count");
            var singleToast = ToastNotifier.Shown[1];
            Equal(MailNotificationService.GetGroup(key), singleToast.Group, "Stable per-account group");
            Equal("inbox-v7-u101", singleToast.Tag, "Per-message tag");
            Equal(MailNotificationService.BuildMessageArgument(key, single.Id), ToastLaunch(singleToast), "Single launch argument");
            var singleTexts = ToastTexts(singleToast);
            Equal("Lunch?", singleTexts[0], "Subject is not the toast heading");
            Assert(singleTexts.Any(t => t.Contains("Bob")) && singleTexts.Any(t => t.Contains("Lunch?")) &&
                singleTexts.Any(t => t == "me@example.com"), "Single toast lacks sender/subject/account: " + string.Join("|", singleTexts));
            NotificationLaunchRecord record;
            Assert(NotificationLaunchStore.TryGet(key, single.Id, out record), "Single launch record missing");
            Equal("Bob <bob@example.com>", record.ToEmail().From, "Launch record sender");
            Equal("Lunch?", record.ToEmail().Subject, "Launch record subject");
            Equal(string.Empty, record.Body, "Launch record must not persist body");
            Equal(string.Empty, record.ToEmail().Body, "Launch preview must not expose a body");
            foreach (var pair in ApplicationData.Current.LocalSettings.Values)
                Assert(!pair.Key.StartsWith("mail_notification_launch_", StringComparison.Ordinal),
                    "Launch records must not use LocalSettings: " + pair.Key);
            var launchFiles = await ApplicationData.Current.LocalFolder.GetFilesAsync();
            Assert(launchFiles.Any(f => f.Name.StartsWith("mail_notification_launch_", StringComparison.Ordinal)),
                "Launch record file missing from LocalFolder");

            // Multiple -> one summary toast, account target only.
            var m1 = GoalDEmail("INBOX:7:102", "Carol <carol@example.com>", "One");
            var m2 = GoalDEmail("INBOX:7:103", "Dan <dan@example.com>", "Two");
            Equal(1, MailNotificationService.HandleResult(
                GoalDResult(key, "me@example.com", "7", false, 2, m2, m1)), "Summary toast shown");
            Equal(3, ToastNotifier.Shown.Count, "Multiple messages must not flood");
            var summaryToast = ToastNotifier.Shown[2];
            Equal("summary-v7-u103", summaryToast.Tag, "Summary tag");
            Equal(MailNotificationService.BuildSummaryArgument(key), ToastLaunch(summaryToast), "Summary launch argument");
            Assert(ToastTexts(summaryToast).Any(t => t.Contains("2")), "Summary title lacks count");
            Assert(ToastTexts(summaryToast)[1].Contains("Dan"), "Summary must show newest UID");
            string summaryTarget;
            Assert(NotificationLaunchStore.TryGetSummaryTarget(key, out summaryTarget) && summaryTarget == key,
                "Summary target not recorded");
            Assert(NotificationLaunchStore.TryGet(key, m2.Id, out record), "Summary member preview missing");

            // Baseline/reset never notifies history and records no preview.
            var history = GoalDEmail("INBOX:7:104", "History <h@example.com>", "Old");
            Equal(0, MailNotificationService.HandleResult(
                GoalDResult(key, "me@example.com", "7", true, 0, history)), "Baseline notified");
            Equal(3, ToastNotifier.Shown.Count, "Baseline stacked a toast");
            Assert(!NotificationLaunchStore.TryGet(key, history.Id, out record), "Baseline preview recorded");

            // Show failure must leave the UID retryable; dedupe commits only
            // after a successful Show.
            ToastNotifier.ThrowOnShow = true;
            var retryShow = GoalDEmail("INBOX:7:106", "Retry <r@example.com>", "RetryShow");
            int shownBefore = ToastNotifier.Shown.Count;
            Equal(0, MailNotificationService.HandleResult(
                GoalDResult(key, "me@example.com", "7", false, 1, retryShow)), "Show failure reported toast");
            Equal(shownBefore, ToastNotifier.Shown.Count, "Show failure added a toast");
            Equal(103L, SyncStateStore.Load(key).LastNotifiedUid, "Show failure advanced dedupe");
            Equal(106L, SyncStateStore.Load(key).NotificationRetryUid,
                "Show failure did not persist a retry cursor");
            ToastNotifier.ThrowOnShow = false;
            Equal(1, MailNotificationService.HandleResult(
                GoalDResult(key, "me@example.com", "7", false, 1, retryShow)), "Retry after Show failure missing");
            Equal(shownBefore + 1, ToastNotifier.Shown.Count, "Retry toast count");
            Equal(106L, SyncStateStore.Load(key).LastNotifiedUid, "Retry dedupe not committed");
            Equal(0L, SyncStateStore.Load(key).NotificationRetryUid,
                "Accepted retry did not clear its persistent cursor");
            Equal(0, MailNotificationService.HandleResult(
                GoalDResult(key, "me@example.com", "7", false, 1, retryShow)), "Retry toast not deduped");

            // A missing launch preview can still open the correct account Inbox.
            string failureId = "INBOX:7:107";
            var retryLaunch = GoalDEmail(failureId, "Launch <l@example.com>", "RetryLaunch");
            StorageFile.FailCopyAndReplace = true;
            try
            {
                Equal(1, MailNotificationService.HandleResult(
                    GoalDResult(key, "me@example.com", "7", false, 1, retryLaunch)), "Preview failure lost a toast");
                Equal(shownBefore + 2, ToastNotifier.Shown.Count, "Inbox fallback toast count");
                Equal(MailNotificationService.BuildSummaryArgument(key), ToastLaunch(ToastNotifier.Shown.Last()),
                    "Missing preview left a dead message link");
                Equal(107L, SyncStateStore.Load(key).LastNotifiedUid, "Fallback toast was not acknowledged");
                Equal(0L, SyncStateStore.Load(key).NotificationRetryUid, "Accepted fallback was left pending");
            }
            finally { StorageFile.FailCopyAndReplace = false; }
            Equal(0, MailNotificationService.HandleResult(
                GoalDResult(key, "me@example.com", "7", false, 1, retryLaunch)), "Fallback toast repeated");

            // Bounded 25-record file storage survives large bodies without
            // persisting them, and an atomic replace failure keeps prior data.
            for (int i = 0; i < 25; i++)
            {
                var bulk = GoalDEmail("INBOX:7:" + (500 + i), "Bulk <bulk@example.com>", "Bulk " + i);
                bulk.Body = new string('x', 8192);
                bulk.Snippet = new string('y', 400);
                Assert(NotificationLaunchStore.Record(key, bulk), "Bounded launch record " + i + " failed");
            }
            Equal(25, NotificationLaunchStore.Count(key), "Launch records must be bounded to 25");
            Assert(!NotificationLaunchStore.TryGet(key, single.Id, out record), "Oldest launch record not evicted");
            Assert(NotificationLaunchStore.TryGet(key, "INBOX:7:524", out record), "Newest launch record missing");
            Equal(string.Empty, record.Body, "Large body persisted in launch record");
            StorageFile.FailCopyAndReplace = true;
            try
            {
                Assert(!NotificationLaunchStore.Record(key, GoalDEmail("INBOX:7:525", "Fail", "Fail")),
                    "Failed atomic launch replace reported success");
                Assert(!NotificationLaunchStore.TryGet(key, "INBOX:7:525", out record),
                    "Failed atomic launch replace leaked record");
                Assert(NotificationLaunchStore.TryGet(key, "INBOX:7:524", out record),
                    "Failed atomic launch replace corrupted previous file");
            }
            finally { StorageFile.FailCopyAndReplace = false; }
            Assert(NotificationLaunchStore.Record(key, GoalDEmail("INBOX:7:525", "Ok", "Ok")),
                "Launch record retry after replace failure failed");
            Equal(25, NotificationLaunchStore.Count(key), "Retry launch record bound");
            launchFiles = await ApplicationData.Current.LocalFolder.GetFilesAsync();
            foreach (var file in launchFiles.Where(f =>
                f.Name.StartsWith("mail_notification_launch_", StringComparison.Ordinal) &&
                f.Name.EndsWith(".json", StringComparison.Ordinal)))
            {
                string json = Encoding.UTF8.GetString(File.ReadAllBytes(file.Path));
                Assert(!json.Contains(new string('x', 100)) && !json.Contains("preview body") &&
                    !json.Contains(Account.Password), "Launch file leaked body or secret");
            }

            // Rejection clears the account group.
            var rejected = GoalDResult(key, "me@example.com", "7", false, 0);
            rejected.IsSuccess = false;
            rejected.IsRejected = true;
            Equal(0, MailNotificationService.HandleResult(rejected), "Rejected toast shown");
            Assert(!ToastNotifier.Shown.Any(t => t.Group == MailNotificationService.GetGroup(key)),
                "Rejected account toasts remain");
            Assert(ToastNotificationHistory.RemovedGroups.Contains(MailNotificationService.GetGroup(key)),
                "Rejected group removal not recorded");
            Equal(107L, SyncStateStore.Load(key).LastNotifiedUid, "Persisted dedupe did not advance to last handled UID");
        }
        finally
        {
            GoalDResetStores(key);
            await ResetAccounts();
        }
    }

    private static async Task GoalDToastPreferenceCases()
    {
        await GoalDAddAccounts("me@example.com");
        var key = Account.Key;
        GoalDResetStores(key);
        GoalDSaveBaseline(key, 0);
        var settings = MailUpdateSettings.Current;
        try
        {
            // Notifications off.
            settings.NotificationsEnabled = false;
            Equal(0, MailNotificationService.HandleResult(GoalDResult(key, "me@example.com", "7", false, 1,
                GoalDEmail("INBOX:7:110", "A <a@example.com>", "S110"))), "Disabled notifications showed");
            settings.NotificationsEnabled = true;

            // Foreground + preference off -> still posted to Action Center with
            // SuppressPopup=true; replay after leaving foreground is deduped.
            MailNotificationService.ForegroundOverrideForTests = true;
            settings.NotifyWhileForeground = false;
            var foregroundMail = GoalDEmail("INBOX:7:111", "<p>Bob</p> <b@example.com>", "&lt;p&gt;Lunch &amp;amp; tea&lt;/p&gt;");
            Equal(1, MailNotificationService.HandleResult(
                GoalDResult(key, "me@example.com", "7", false, 1, foregroundMail)), "Foreground Action Center toast missing");
            Equal(1, ToastNotifier.Shown.Count, "Foreground preference dropped toast");
            var details = ToastTexts(ToastNotifier.Shown.Last());
            Equal("Lunch & tea", details[0], "Escaped tags in toast heading");
            Equal("Bob <b@example.com>", details[1], "Markup in toast sender");
            Equal("<p>Bob</p> <b@example.com>", foregroundMail.From, "Notification mutated reply target");
            Assert(ToastNotifier.Shown.Last().SuppressPopup, "Foreground-disabled toast must suppress popup");
            MailNotificationService.ForegroundOverrideForTests = false;
            Equal(0, MailNotificationService.HandleResult(
                GoalDResult(key, "me@example.com", "7", false, 1, foregroundMail)), "Handled foreground batch resurfaced");

            // Foreground + preference on -> shown with popup.
            MailNotificationService.ForegroundOverrideForTests = true;
            settings.NotifyWhileForeground = true;
            Equal(1, MailNotificationService.HandleResult(GoalDResult(key, "me@example.com", "7", false, 1,
                GoalDEmail("INBOX:7:112", "C <c@example.com>", "<p>&nbsp;</p>"))), "Foreground-enabled toast missing");
            Equal("C <c@example.com>", ToastTexts(ToastNotifier.Shown.Last())[0], "Missing subject did not promote the sender");
            Equal(2, ToastNotifier.Shown.Count, "Foreground-enabled toast count");
            Assert(!ToastNotifier.Shown.Last().SuppressPopup, "Foreground-enabled toast must not suppress popup");
            settings.NotifyWhileForeground = false;
            MailNotificationService.ForegroundOverrideForTests = false;

            // Private mode: counts/generic only, no sender/subject/address.
            settings.ShowMessageDetails = false;
            Equal(1, MailNotificationService.HandleResult(GoalDResult(key, "me@example.com", "7", false, 1,
                GoalDEmail("INBOX:7:113", "SecretSenderZZZ <s@example.com>", "SecretSubjectZZZ"))), "Private toast missing");
            string privateXml = ToastNotifier.Shown.Last().Content.GetXml();
            Assert(!privateXml.Contains("SecretSenderZZZ") && !privateXml.Contains("SecretSubjectZZZ") &&
                !privateXml.Contains("me@example.com"), "Private toast leaked details: " + privateXml);
            Assert(privateXml.Contains(AppStrings.Current.NotificationPrivateMessageBody), "Private generic text missing");
            settings.ShowMessageDetails = true;

            var blockingSettings = new[] { NotificationSetting.DisabledForApplication,
                NotificationSetting.DisabledForUser, NotificationSetting.DisabledByGroupPolicy,
                NotificationSetting.DisabledByManifest };
            var reasons = new HashSet<string>();
            foreach (var blockingSetting in blockingSettings)
            {
                reasons.Add(MailNotificationService.DescribeNotificationSetting(blockingSetting));
                ToastNotifier.NextSetting = blockingSetting;
                Equal(0, MailNotificationService.HandleResult(GoalDResult(key, "me@example.com", "7", false, 1,
                    GoalDEmail("INBOX:7:114", "D <d@example.com>", "S114"))), "Blocked toast shown");
                Equal(114L, SyncStateStore.Load(key).NotificationRetryUid, "Blocked toast lost retry cursor");
            }
            Equal(4, reasons.Count, "Notification blockers must have distinct actionable explanations");
            // System setting disabled -> no crash, no toast; re-enabled works.
            ToastNotifier.NextSetting = NotificationSetting.DisabledForUser;
            Equal(0, MailNotificationService.HandleResult(GoalDResult(key, "me@example.com", "7", false, 1,
                GoalDEmail("INBOX:7:114", "D <d@example.com>", "S114"))), "System-disabled toast shown");
            ToastNotifier.NextSetting = NotificationSetting.Enabled;
            Equal(1, MailNotificationService.HandleResult(GoalDResult(key, "me@example.com", "7", false, 1,
                GoalDEmail("INBOX:7:115", "D <d@example.com>", "S115"))), "System-enabled toast missing");
            Equal(4, ToastNotifier.Shown.Count, "Preference toast total");
        }
        finally
        {
            GoalDResetStores(key);
            await ResetAccounts();
        }
    }

    private static Task GoalDLiveTileCases()
    {
        return GoalDLiveTileCasesAsync();
    }

    private static Task MalformedMarkupCases()
    {
        foreach (var source in new[]
        {
            "<P dir='ltr'>One &amp; two</P><div>Three</div>",
            "<div dir='ltr'>&lt;p&gt;One &amp;amp; two&lt;/p&gt;&lt;p&gt;Three&lt;/p&gt;</div>",
            "&lt;p&gt;One &amp;amp; two&lt;/p&gt;&lt;div&gt;Three&lt;/div&gt;",
            "&amp;lt;p&amp;gt;One &amp;amp;amp; two&amp;lt;/p&amp;gt;&amp;lt;div&amp;gt;Three&amp;lt;/div&amp;gt;",
            "\r\n<!-- generator -->\r\n<div>One &amp; two<br>Three</div>"
        })
        foreach (var type in new[] { "text/plain", "text/html" })
        foreach (var encoding in new[] { "8bit", "quoted-printable", "base64" })
        {
            string body = encoding == "base64" ? Convert.ToBase64String(Encoding.UTF8.GetBytes(source)) :
                encoding == "8bit" ? source : source.Replace("=", "=3D").Replace("<", "=3C").Insert(2, "=\r\n");
            string message = Part(body, type, encoding);
            var parsed = MailMime.Parse(Encoding.UTF8.GetBytes(message));
            Equal("One & two Three", parsed.Snippet, "Unexpected markup in preview " + encoding);
            foreach (int chunk in new[] { 1, 7, 8192 })
                Equal(parsed.Snippet, MailPreviewText.Plain(Text(Paged(Parse(message, chunk), 256))),
                    "Reader/preview disagree " + type + " " + encoding + " chunk " + chunk);
        }
        var inferred = Paged(Parse(Part("<p><a href='https://example.com'>word</a><img src='https://example.com/a'></p>"), 3), 256);
        Assert(inferred.SelectMany(l => l.Spans).All(s => !s.IsImage && s.Link == null),
            "Inferred HTML enabled a remote resource or link");
        var crossing = "&lt;p&gt;" + new string('x', 2037) + "&lt;/p&gt;";
        Equal(new string('x', 2037), Text(Paged(Parse(Part(crossing), 1), 256)).Trim(), "Split escaped closing tag");
        const string example = "Type <p> to start. 2 < 3 and <user@example.com>";
        Equal(example, MailPreviewText.Readable(example), "Code and addresses must survive");
        Equal("Hi", MailMime.Parse(Encoding.UTF8.GetBytes("Subject: greeting\n\n<p>Hi</p>")).Snippet, "Missing content type");
        Equal("Hi", MailMime.Parse(Encoding.UTF8.GetBytes(Part("<p>Hi</p><div cla"))).Snippet, "Truncated tag");
        return Task.CompletedTask;
    }

    private static async Task PreviewSelectionCases()
    {
        string mixed = Multi(Part("wrong file", "text/plain; name=notes.txt"),
            Part("<p>Actual message</p>", "text/html"), Part("later disclaimer"))
            .Replace("multipart/alternative", "multipart/mixed");
        Equal("Actual message", MailMime.Parse(Encoding.UTF8.GetBytes(mixed)).Snippet, "Selected attached text");
        string nested = Multi(Multi(Part(" "), Part("<div>Nested</div>", "text/html"))
            .Replace("boundary=B", "boundary=B-long").Replace("--B", "--B-long"));
        Equal("Nested", MailMime.Parse(Encoding.UTF8.GetBytes(nested.Replace("\r\n", "\n"))).Snippet,
            "Nested boundary prefixes or LF-only MIME failed");
        var legacy = Encoding.GetEncoding(1251).GetBytes("Привет");
        Equal("Привет", MailMime.Parse(Encoding.UTF8.GetBytes(Part(Convert.ToBase64String(legacy),
            "text/plain;\r\n charset=cp1251", "base64"))).Snippet, "Folded legacy charset");
        await SignIn();
        var snapshot = PreviewSnapshot(876);
        snapshot.Emails[0].Snippet = "<p>Cached &amp; readable</p>";
        snapshot.Emails[0].Body = "&lt;p&gt;Cached body&lt;/p&gt;";
        await PreviewCacheService.SaveAsync(Account.Key, "INBOX", "primary", snapshot);
        var saved = await PreviewCacheService.LoadAsync(Account.Key, "INBOX", "primary");
        Equal("Cached & readable", saved.Emails[0].Snippet, "Offline cached markup");
        Equal("Cached body", saved.Emails[0].Body, "Offline cached reader text");
        Equal(snapshot.FirstPageCursor, saved.FirstPageCursor, "Preview repair discarded paging state");
        await ClearPreviewCaches();
        await ResetAccounts();
    }

    private static Task PreviewTextCases()
    {
        Equal("Hello & welcome Next line", MailPreviewText.FromHtml("<html><head><style>.bad{color:red}</style></head><body><p>Hello &amp; welcome</p><div>Next line</div></body></html>"), "HTML formatting/entity cleanup");
        Equal("Re: Meeting", MailPreviewText.Header("Re: <p>Meeting</p>"), "Reply header still contains markup");
        Equal("Visible", MailPreviewText.FromHtml("<div title='" + new string('a', 20000) + "'>Visible</div>"), "Long quoted attribute hid the message");
        Equal("Visible", MailPreviewText.FromHtml("<p>Visible</p><script>hidden code"), "Truncated script leaked into preview");
        Equal("Visible", MailPreviewText.FromHtml("<p>Visible</p><!-- unfinished comment"), "Truncated comment leaked");
        Equal("2 < 3 && 5 > 4; <b>example</b>", MailPreviewText.Plain("2 < 3 && 5 > 4; <b>example</b>"), "Intentional plain text was stripped");
        var html = MailMime.Parse(Encoding.UTF8.GetBytes("Content-Type: text/html; charset=utf-8\r\n\r\n<p>First</p><p>Second &lt; 3</p><style>hidden css"));
        Equal("First Second < 3", html.Snippet, "List MIME preview leaked markup/code");
        var plain = MailMime.Parse(Encoding.UTF8.GetBytes("Content-Type: text/plain; charset=utf-8\r\n\r\n<b>example</b> &amp;"));
        Equal("<b>example</b> &amp;", plain.Snippet, "Plain MIME content was reinterpreted as HTML");
        return Task.CompletedTask;
    }

    private static async Task GoalDLiveTileCasesAsync()
    {
        await GoalDAddAccounts("tile-a@example.com", "tile-b@example.com");
        string keyA = "tile-a@example.com", keyB = "tile-b@example.com";
        GoalDResetStores(keyA, keyB);
        GoalDSaveBaseline(keyA, 3);
        GoalDSaveBaseline(keyB, 4);
        try
        {
            TileMessageStore.Merge(AuthService.GetAllAccounts().Single(a => a.Key == keyA), new[] { GoalDEmail("INBOX:7:201", "First Sender", "First Subject") });
            var latestB = GoalDEmail("INBOX:7:301", "Second Sender", "Second <Subject> & \"quoted\"");
            latestB.Snippet = "Readable body excerpt";
            latestB.Timestamp = DateTime.UtcNow.AddMinutes(1);
            TileMessageStore.Merge(AuthService.GetAllAccounts().Single(a => a.Key == keyB), new[] { latestB });

            var update = LiveTileService.Refresh();
            Equal(7, update.TotalUnread, "Aggregate unread");
            Equal(2, update.AccountCount, "Aggregate account count");
            Equal("Second Sender", update.LatestFrom, "Latest sender");
            Equal(2, TileUpdateManager.Updater.Shown.Count, "Each recent message must have a queued tile");
            string tileXml = TileUpdateManager.Updater.Shown.First().Content.GetXml();
            var tileDoc = XDocument.Parse(tileXml);
            Assert(tileDoc.Descendants("binding").Any(b => (string)b.Attribute("template") == "TileMedium"), "Square detailed binding missing");
            Assert(tileDoc.Descendants("binding").Any(b => (string)b.Attribute("template") == "TileWide"), "Wide detailed binding missing");
            Assert(tileXml.Contains("Readable body excerpt") && tileXml.Contains("First Subject"), "Detailed tile content missing");
            Assert(tileDoc.Descendants("text").Any(t => t.Value == "Second <Subject> & \"quoted\""),
                "XML escaping changed hostile subject text");
            Equal(1, BadgeUpdateManager.Updater.Shown.Count, "Badge published once");
            Assert(BadgeUpdateManager.Updater.Shown.Last().Content.GetXml().Contains("value=\"7\""), "Badge value is not the aggregate");

            // Private mode redacts the pinned tile immediately. A failed write
            // and a later failed read must not restore detailed rendering.
            LiveTileService.EnsureSubscribed();
            int detailedPublications = TileUpdateManager.Updater.Shown.Count;
            ApplicationDataContainer.FailWrites = true;
            MailUpdateSettings.Current.ShowMessageDetails = false;
            ApplicationDataContainer.FailWrites = false;
            Equal(1, TileUpdateManager.Updater.Shown.Count,
                "Privacy change did not immediately republish the pinned tile");
            var privateUpdate = LiveTileService.LastUpdate;
            Equal(7, privateUpdate.TotalUnread, "Private aggregate");
            Assert(!privateUpdate.ShowDetails && privateUpdate.LatestFrom == null && privateUpdate.LatestAddress == null,
                "Private update exposed latest fields");
            string privateXml = TileUpdateManager.Updater.Shown.Last().Content.GetXml();
            XDocument.Parse(privateXml);
            Assert(!privateXml.Contains("Second Sender") && !privateXml.Contains("Second") &&
                !privateXml.Contains(keyB), "Private tile leaked details: " + privateXml);
            MailUpdateSettings.Current.Reload();
            Assert(!MailUpdateSettings.Current.ShowMessageDetails,
                "Stale persisted value replaced a privacy choice whose write failed");
            ApplicationDataContainer.FailReads = true;
            MailUpdateSettings.Current.Reload();
            ApplicationDataContainer.FailReads = false;
            Assert(!MailUpdateSettings.Current.ShowMessageDetails,
                "Failed settings read restored detailed notification rendering");
            MailUpdateSettings.Current.ShowMessageDetails = true;

            // Hostile toast text also round-trips through DOM escaping.
            var hostile = GoalDEmail("INBOX:7:302", "A<B> & \"C\"\nLine", "<script>&bad;</script>");
            var hostileDoc = MailNotificationService.BuildToastXml("T<&>", hostile.From, hostile.Subject, "gmailmobile:toast:msg:x:y");
            var parsed = XDocument.Parse(hostileDoc.GetXml());
            Assert(parsed.Descendants("text").Any(t => t.Value.Contains("A<B>")), "Toast XML escaping changed sender");

            // Zero unread clears the badge but keeps recent message tiles.
            GoalDSaveBaseline(keyA, 0);
            GoalDSaveBaseline(keyB, 0);
            int badgeClears = BadgeUpdateManager.Updater.ClearCount;
            int tileClears = TileUpdateManager.Updater.ClearCount;
            var zero = LiveTileService.Refresh();
            Equal(0, zero.TotalUnread, "Zero aggregate");
            Equal(badgeClears + 1, BadgeUpdateManager.Updater.ClearCount, "Zero did not clear badge");
            Equal(tileClears, TileUpdateManager.Updater.ClearCount, "Badge update restarted the tile rotation");
            Equal(0, BadgeUpdateManager.Updater.Shown.Count, "Cleared badge still shows");
            Assert(LiveTileService.LastBadgeXml == null, "Cleared badge XML retained");
            Assert(XDocument.Parse(LiveTileService.LastTileXml) != null && zero.Messages.Count == 2 &&
                TileUpdateManager.Updater.Shown.Count == 2, "Zero unread incorrectly removed recent mail tiles");

            MailUpdateSettings.Current.ShowMessageDetails = true;
            var accountB = AuthService.GetAllAccounts().Single(a => a.Key == keyB);
            var recent = Enumerable.Range(400, 7).Select(uid => new Email {
                Id = "INBOX:7:" + uid, Subject = "Subject " + uid, Snippet = "Body " + uid,
                Timestamp = DateTime.UtcNow.AddMinutes(uid) }).ToArray();
            TileMessageStore.Merge(accountB, recent);
            var five = LiveTileService.Refresh();
            Equal(5, five.Messages.Count, "Tile must retain exactly five latest messages");
            Equal("INBOX:7:406", five.Messages[0].Id, "Newest tile message order");
            Equal(5, TileUpdateManager.Updater.Shown.Count, "Five-message tile queue");
            Assert(TileUpdateManager.Updater.NotificationQueueEnabled, "Tile cycling is not enabled");
            Assert(five.TotalUnread == 0 && five.Messages.Count == 5, "Read messages must remain on the tile");
            Assert(!TileUpdateManager.Updater.Shown.Any(n => n.Content.GetXml().Contains("Subject 401")),
                "Old tile messages survived queue replacement");
            int updates = TileUpdateManager.Updater.UpdateCount;
            int clears = TileUpdateManager.Updater.ClearCount;
            LiveTileService.Refresh();
            Equal(updates, TileUpdateManager.Updater.UpdateCount, "Identical refresh restarted rotation");
            recent[6].Snippet = "Updated headline excerpt";
            TileMessageStore.Merge(accountB, recent);
            LiveTileService.Refresh();
            Equal(updates + 2, TileUpdateManager.Updater.UpdateCount, "Changed preview must replace both cards containing it");
            Equal(clears, TileUpdateManager.Updater.ClearCount, "Replacing one preview reset the queue");
            Assert(TileUpdateManager.Updater.Shown.First().Content.GetXml().Contains("Updated headline excerpt"),
                "Replacement tile did not reach the queue");
            MailUpdateSettings.Current.ShowMessageDetails = false;
            Equal(0, TileUpdateManager.Updater.Shown.Count, "Private mode retained queued previews with zero unread");
            MailUpdateSettings.Current.ShowMessageDetails = true;
            TileMessageStore.Remove(keyB, "INBOX:7:406");
            Assert(TileMessageStore.Load(keyB).All(m => m.Id != "INBOX:7:406"), "Removed message retained on tile");

            // No saved accounts -> still zero/cleared, no network.
            await ResetAccounts();
            int connections = StreamSocket.Connections.Count;
            Equal(0, LiveTileService.Refresh().TotalUnread, "Signed-out aggregate");
            Equal(connections, StreamSocket.Connections.Count, "Tile refresh used the network");
        }
        finally
        {
            ApplicationDataContainer.FailReads = false;
            ApplicationDataContainer.FailWrites = false;
            GoalDResetStores(keyA, keyB);
            await ResetAccounts();
        }
    }

    private static async Task GoalDAccountPurgeCases()
    {
        await GoalDAddAccounts("purge-a@example.com", "purge-b@example.com");
        string keyA = "purge-a@example.com", keyB = "purge-b@example.com";
        GoalDResetStores(keyA, keyB);
        GoalDSaveBaseline(keyA, 5);
        GoalDSaveBaseline(keyB, 6);
        try
        {
            Equal(1, MailNotificationService.HandleResult(GoalDResult(keyA, "purge-a@example.com", "7", false, 1,
                GoalDEmail("INBOX:7:100", "A Sender", "A Subject"))), "Purge A toast");
            Equal(1, MailNotificationService.HandleResult(GoalDResult(keyB, "purge-b@example.com", "7", false, 1,
                GoalDEmail("INBOX:7:100", "B Sender", "B Subject"))), "Purge B toast");
            Equal(2, ToastNotifier.Shown.Count, "Both account toasts");
            Assert(MailNotificationService.GetGroup(keyA) != MailNotificationService.GetGroup(keyB), "Account groups collide");
            string launchFolder = ApplicationData.Current.LocalFolder.Path;
            string canonicalLaunch = Directory.GetFiles(launchFolder, "mail_notification_launch_*.json")
                .Single(path => File.ReadAllText(path).Contains("\"account\":\"" + keyA + "\""));
            string orphanedLaunch = canonicalLaunch + ".orphan.tmp";
            File.WriteAllText(orphanedLaunch, "private launch metadata");
            Equal(0, Directory.GetFiles(launchFolder, "mail_notification_launch_*.json.*.tmp")
                .Count(path => path != orphanedLaunch), "Successful launch saves left temporary metadata");

            Assert(await AuthService.RemoveSavedAccountAsync("purge-a@example.com"), "Purge removal failed");
            Assert(!File.Exists(orphanedLaunch) && !File.Exists(canonicalLaunch),
                "Account purge left canonical or orphaned launch metadata");

            NotificationLaunchRecord record;
            Assert(!NotificationLaunchStore.TryGet(keyA, "INBOX:7:100", out record), "Removed account launch record retained");
            Assert(NotificationLaunchStore.TryGet(keyB, "INBOX:7:100", out record), "Remaining account launch record purged");
            Assert(!SyncStateStore.Load(keyA).IsBaselineInitialized, "Removed account sync state retained");
            Assert(SyncStateStore.Load(keyB).IsBaselineInitialized && SyncStateStore.Load(keyB).UnreadCount == 6,
                "Remaining account sync state touched");
            Assert(!ToastNotifier.Shown.Any(t => t.Group == MailNotificationService.GetGroup(keyA)),
                "Removed account toasts remain");
            Assert(ToastNotifier.Shown.Any(t => t.Group == MailNotificationService.GetGroup(keyB)),
                "Remaining account toasts removed");

            var tile = LiveTileService.Refresh();
            Equal(6, tile.TotalUnread, "Tile after purge still counts removed account");
            Assert(BadgeUpdateManager.Updater.Shown.Last().Content.GetXml().Contains("value=\"6\""),
                "Badge after purge is not the remaining aggregate");
        }
        finally
        {
            GoalDResetStores(keyA, keyB);
            await ResetAccounts();
        }
    }

    private static async Task GoalDActivationCases()
    {
        await GoalDAddAccounts("alpha@example.com", "beta@example.com");
        string keyA = "alpha@example.com", keyB = "beta@example.com";
        GoalDResetStores(keyA, keyB);
        GoalDSaveBaseline(keyA, 1);
        GoalDSaveBaseline(keyB, 1);
        try
        {
            Equal(keyA, AuthService.Current.Key, "Alpha must start active");
            var betaMail = GoalDEmail("INBOX:7:200", "Beta Sender", "Beta Subject");
            Assert(NotificationLaunchStore.Record(keyB, betaMail), "Beta launch record");

            // Cold: no prior navigation; the router restores accounts and
            // switches before opening the bounded preview.
            var cold = new GoalDFakeNavigator();
            var coldResult = await ActivationRouter.HandleAsync(
                new ToastNotificationActivatedEventArgs(MailNotificationService.BuildMessageArgument(keyB, betaMail.Id)), cold);
            Equal(ToastActivationOutcome.MessageOpened, coldResult.Outcome, "Cold message outcome");
            Equal(keyB, AuthService.Current.Key, "Cold activation did not switch account");
            Equal(1, cold.Messages.Count, "Cold navigation count");
            Equal(betaMail.Id, cold.Messages[0].Id, "Cold message id");
            Equal(keyB, cold.MessageAccounts[0], "Cold navigation lost the target account");
            Equal("Beta Sender", cold.Messages[0].From, "Cold message sender");
            Equal(0, cold.InboxCalls, "Cold activation opened inbox instead");

            // Warm: already on the target account, same argument opens again.
            var warm = new GoalDFakeNavigator();
            var warmResult = await ActivationRouter.HandleArgumentAsync(
                MailNotificationService.BuildMessageArgument(keyB, betaMail.Id), warm);
            Equal(ToastActivationOutcome.MessageOpened, warmResult.Outcome, "Warm message outcome");
            Equal(1, warm.Messages.Count, "Warm navigation count");

            // Summary: switches back to alpha, then inbox only.
            Assert(await AuthService.SwitchAccountAsync(keyA), "Switch back to alpha");
            var summaryNav = new GoalDFakeNavigator();
            var summaryResult = await ActivationRouter.HandleArgumentAsync(
                MailNotificationService.BuildSummaryArgument(keyB), summaryNav);
            Equal(ToastActivationOutcome.InboxOpened, summaryResult.Outcome, "Summary outcome");
            Equal(keyB, AuthService.Current.Key, "Summary did not switch account");
            Equal(1, summaryNav.InboxCalls, "Summary inbox count");
            Equal(keyB, summaryNav.InboxAccounts[0], "Summary navigation lost the target account");
            Equal(0, summaryNav.Messages.Count, "Summary opened a message");

            // A failing message navigation falls back to the inbox.
            var failing = new GoalDFakeNavigator { FailMessage = true };
            var failResult = await ActivationRouter.HandleArgumentAsync(
                MailNotificationService.BuildMessageArgument(keyB, betaMail.Id), failing);
            Equal(ToastActivationOutcome.FallbackInbox, failResult.Outcome, "Navigation failure outcome");
            Equal(1, failing.InboxCalls, "Navigation failure did not fall back");
            Assert(failing.InboxAccounts[0] == null,
                "Failed target navigation did not use the current-account safe fallback");
        }
        finally
        {
            GoalDResetStores(keyA, keyB);
            await ResetAccounts();
        }
    }

    private static async Task GoalDActivationFallbackCases()
    {
        await GoalDAddAccounts("alpha@example.com", "beta@example.com");
        string keyA = "alpha@example.com", keyB = "beta@example.com";
        GoalDResetStores(keyA, keyB);
        GoalDSaveBaseline(keyA, 1);
        GoalDSaveBaseline(keyB, 1);
        try
        {
            NotificationLaunchStore.Record(keyB, GoalDEmail("INBOX:7:200", "Beta Sender", "Beta Subject"));
            NotificationLaunchStore.Record(keyB, GoalDEmail("INBOX:8:201", "Stale Sender", "Stale Subject"));

            // Malformed and empty arguments.
            foreach (var bad in new[] { "garbage", "", null, "gmailmobile:toast:msg:onlyone" })
            {
                var nav = new GoalDFakeNavigator();
                var result = await ActivationRouter.HandleArgumentAsync(bad, nav);
                Equal(ToastActivationOutcome.FallbackInbox, result.Outcome, "Malformed outcome: " + (bad ?? "null"));
                Equal(1, nav.InboxCalls, "Malformed fallback count");
                Equal(0, nav.Messages.Count, "Malformed opened a message");
                Equal(AppStrings.Current.ToastActivationInvalid, result.Error, "Malformed error text");
                Assert(result.Error == null || !result.Error.Contains("aaaaaaaaaaaaaaaa"), "Error leaked a secret");
            }

            // Unknown account.
            var unknownNav = new GoalDFakeNavigator();
            var unknown = await ActivationRouter.HandleArgumentAsync(
                MailNotificationService.BuildMessageArgument("ghost@example.com", "INBOX:7:200"), unknownNav);
            Equal(ToastActivationOutcome.FallbackInbox, unknown.Outcome, "Unknown account outcome");
            Equal(AppStrings.Current.ToastActivationAccountUnavailable, unknown.Error, "Unknown account error");

            // Wrong account: the ID exists only under beta, argued as alpha.
            var wrongNav = new GoalDFakeNavigator();
            var wrong = await ActivationRouter.HandleArgumentAsync(
                MailNotificationService.BuildMessageArgument(keyA, "INBOX:7:200"), wrongNav);
            Equal(ToastActivationOutcome.FallbackInbox, wrong.Outcome, "Wrong-account outcome");
            Equal(0, wrongNav.Messages.Count, "Wrong-account opened a message");
            Equal(AppStrings.Current.ToastActivationMessageUnavailable, wrong.Error, "Wrong-account error");

            // Stale validity: record exists under validity 8, sync state is 7.
            var staleNav = new GoalDFakeNavigator();
            var stale = await ActivationRouter.HandleArgumentAsync(
                MailNotificationService.BuildMessageArgument(keyB, "INBOX:8:201"), staleNav);
            Equal(ToastActivationOutcome.FallbackInbox, stale.Outcome, "Stale validity outcome");
            Equal(0, staleNav.Messages.Count, "Stale validity opened a message");

            // Deleted/missing: no launch record for this identity.
            var missingNav = new GoalDFakeNavigator();
            var missing = await ActivationRouter.HandleArgumentAsync(
                MailNotificationService.BuildMessageArgument(keyB, "INBOX:7:999"), missingNav);
            Equal(ToastActivationOutcome.FallbackInbox, missing.Outcome, "Missing message outcome");
            Equal(0, missingNav.Messages.Count, "Missing message opened");

            // No saved accounts: safe inbox/sign-in fallback, no crash.
            await ResetAccounts();
            var signedOutNav = new GoalDFakeNavigator();
            var signedOut = await ActivationRouter.HandleArgumentAsync(
                MailNotificationService.BuildMessageArgument(keyB, "INBOX:7:200"), signedOutNav);
            Equal(ToastActivationOutcome.FallbackInbox, signedOut.Outcome, "Signed-out outcome");
            Equal(1, signedOutNav.InboxCalls, "Signed-out fallback count");
        }
        finally
        {
            GoalDResetStores(keyA, keyB);
            await ResetAccounts();
        }
    }

    private static Task GoalDSourceCases()
    {
        string root = Path.Combine(Root(), "src/UwpApp");
        var manifest = XDocument.Load(Path.Combine(root, "Package.appxmanifest"));
        XNamespace uap = "http://schemas.microsoft.com/appx/manifest/uap/windows10";
        var visual = manifest.Descendants(uap + "VisualElements").FirstOrDefault();
        Assert(visual != null && visual.Attribute("ToastCapable") == null,
            "Deprecated ToastCapable attribute must not appear on uap:VisualElements");
        var identity = manifest.Descendants().First(e => e.Name.LocalName == "Identity");
        Assert((string)identity.Attribute("Publisher") == "CN=GmailMobile Lumia", "Manifest publisher changed");
        Assert((string)identity.Attribute("Version") == "1.2.0.0", "Manifest version changed");

        string appSource = File.ReadAllText(Path.Combine(root, "App.xaml.cs"));
        Assert(appSource.Contains("OnActivated") && appSource.Contains("ToastNotificationActivatedEventArgs") &&
            appSource.Contains("ActivationRouter.HandleAsync") && appSource.Contains("EnsureStartupReadyAsync") &&
            appSource.Contains("MailNotificationService.EnsureSubscribed") && appSource.Contains("LiveTileService.EnsureSubscribed"),
            "App activation/subscription wiring missing");
        string inboxNavigation = MethodBody(appSource, "private async Task<bool> ShowInboxCoreAsync(");
        Assert(inboxNavigation.Contains("TryShowInbox(accountKey)") &&
            inboxNavigation.Contains("BackStack.Clear") && inboxNavigation.Contains("ForwardStack.Clear"),
            "Warm toast activation does not root a canonical INBOX with safe history");
        Assert(MethodBody(appSource, "private async Task<bool> ShowMessageCoreAsync(")
            .Contains("EmailOpenRequest(accountKey, email)"), "Toast reader navigation lost account identity");
        string mainPageSource = File.ReadAllText(Path.Combine(root, "Views/MainPage.xaml.cs"));
        Assert(MethodBody(mainPageSource, "internal bool TryShowInbox(").Contains("_vm.SelectedFolder = folder"),
            "Warm summary can remain in Sent/Drafts/Trash");
        string authSource = File.ReadAllText(Path.Combine(root, "Services/AuthService.cs"));
        Assert(authSource.Contains("MailNotificationService.ClearAccount") &&
            authSource.Contains("NotificationLaunchStore.ClearAccount") &&
            authSource.Contains("SyncStateStore.Clear") && authSource.Contains("LiveTileService.Refresh"),
            "Auth purge Goal D cleanup missing");

        // H1: the normal launch and cold/warm toast activation must run the
        // same shared delivery startup (timer re-ensure plus the foreground
        // live/broker layer), after the shared startup preparation.
        string onLaunched = MethodBody(appSource, "protected override async void OnLaunched(");
        string onActivated = MethodBody(appSource, "protected override void OnActivated(");
        foreach (var launchPath in new[] { onLaunched, onActivated })
        {
            Assert(launchPath.Contains("EnsureStartupReadyAsync") &&
                launchPath.Contains("EnsureDeliveryStartedAsync"),
                "Launch/toast activation does not invoke the shared startup and delivery wiring");
        }
        string delivery = MethodBody(appSource, "private Task EnsureDeliveryStartedAsync(");
        Assert(delivery.Contains("deliveryStartup == null") && delivery.Contains("deliveryStartup ="),
            "Shared delivery startup is not idempotent");
        string deliveryStart = MethodBody(appSource, "private static async Task StartDeliveryAsync(");
        Assert(deliveryStart.Contains("BackgroundSyncService.EnsureRegisteredAsync") &&
            deliveryStart.Contains("InboxLiveService.StartAsync") &&
            Regex.Matches(deliveryStart, @"catch \(Exception(?:\s+ex)?\)").Count >= 2,
            "Shared delivery startup must start the timer re-ensure and the live/broker layer with contained failures");
        Assert(appSource.Contains("InboxLiveService.ResumeAsync") &&
            appSource.Contains("InboxLiveService.SuspendAsync"),
            "OnLeavingBackground/OnSuspending live lifecycle wiring missing");

        // H2: a successful sign-in re-ensures background registration after the
        // account is activated and AuthChanged ran, i.e. outside the auth lock.
        string signIn = MethodBody(authSource, "public static async Task<bool> SignInAsync(");
        int signInRaised = signIn.IndexOf("RaiseAuthChanged(pending)", StringComparison.Ordinal);
        int signInReEnsure = signIn.IndexOf("EnsureBackgroundChecksAsync()", StringComparison.Ordinal);
        Assert(signInRaised >= 0 && signInReEnsure > signInRaised,
            "SignInAsync must re-ensure background registration after account activation/AuthChanged");
        string reEnsure = MethodBody(authSource, "private static async Task EnsureBackgroundChecksAsync(");
        Assert(reEnsure.Contains("BackgroundSyncService.EnsureRegisteredAsync") &&
            reEnsure.Contains("GetForCurrentThread") && reEnsure.Contains("catch (Exception)"),
            "Sign-in background re-ensure must be foreground-gated, contained and use EnsureRegisteredAsync");
        string toastSource = File.ReadAllText(Path.Combine(root, "Services/MailNotificationService.cs"));
        Assert(toastSource.Contains("RecordNotification") && toastSource.Contains("NotificationSetting.Enabled") &&
            !toastSource.Contains("http"), "Toast service dedupe/system-setting wiring missing");

        // EN/RU completeness for every new string, plus RaiseAll coverage.
        var expected = new[]
        {
            "NotificationNewMessageTitle", "NotificationNewMessageBody", "NotificationPrivateMessageBody",
            "NotificationMultipleTitle", "NotificationTapToOpenInbox", "NotificationAccessibilityUnread",
            "TileUnreadLine", "TileNoUnread", "ToastActivationInvalid",
            "ToastActivationAccountUnavailable", "ToastActivationMessageUnavailable"
        };
        foreach (var language in new[] { "en", "ru" })
        {
            AppStrings.Current.SetLanguage(language);
            foreach (string name in expected)
            {
                var property = typeof(AppStrings).GetProperty(name);
                Assert(property != null, "Missing AppStrings property: " + name);
                var value = (string)property.GetValue(AppStrings.Current);
                Assert(!string.IsNullOrEmpty(value) && value != name, "Empty " + language + " string: " + name);
            }
            Assert(AppStrings.Current.NotificationMultipleTitle.Contains("{0}"), "Multiple title lacks count placeholder");
            Assert(AppStrings.Current.NotificationAccessibilityUnread.Contains("{0}"), "Accessibility string lacks placeholder");
        }
        var raised = new List<string>();
        PropertyChangedEventHandler handler = (sender, args) => raised.Add(args.PropertyName);
        AppStrings.Current.PropertyChanged += handler;
        try
        {
            AppStrings.Current.SetLanguage("en");
            foreach (string name in expected)
                Assert(raised.Contains(name), "RaiseAll missing new property: " + name);
        }
        finally
        {
            AppStrings.Current.PropertyChanged -= handler;
            AppStrings.Current.SetLanguage("en");
        }
        return Task.CompletedTask;
    }


    // ---- Goal E helpers ----
    private static string GoalEIdleOpen(bool advertiseIdle = true, int exists = 1,
        string capabilities = "IMAP4rev1 IDLE", string validity = "7")
    {
        string caps = advertiseIdle ? capabilities : (capabilities == "IMAP4rev1 IDLE" ? "IMAP4rev1" : capabilities);
        return "* OK ready\r\n" +
            "A1 OK login\r\n" +
            "* CAPABILITY " + caps + "\r\nA2 OK capabilities\r\n" +
            "* " + exists + " EXISTS\r\n" +
            "* OK [UIDVALIDITY " + validity + "]\r\n" +
            "A3 OK selected\r\n";
    }

    private static ScriptedStream GoalEScript(string text)
    {
        var stream = new ScriptedStream(text);
        StreamSocket.ScriptedInputs.Enqueue(stream);
        return stream;
    }

    private static string GoalEWritten(StreamSocket socket) =>
        socket == null ? string.Empty : (socket.IsDisposed ? socket.Written : socket.CurrentWritten);

    private static async Task WaitUntil(Func<bool> condition, string message, int timeoutMs = 5000)
    {
        int started = Environment.TickCount;
        while (!condition())
        {
            if (unchecked(Environment.TickCount - started) > timeoutMs)
                throw new Exception("Timed out waiting for " + message);
            await Task.Delay(10);
        }
    }

    private static async Task GoalEAccountAsync(params string[] addresses)
    {
        await ResetAccounts();
        string[] secrets = { "aaaaaaaaaaaaaaaa", "bbbbbbbbbbbbbbbb", "cccccccccccccccc" };
        for (int i = 0; i < addresses.Length; i++)
            PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", addresses[i],
                secrets[i % secrets.Length]));
        AccountStore.SetActiveAddress(addresses[0]);
        await AuthService.InitializeAsync();
        Assert(AuthService.IsAuthenticated, "Goal E account restore failed");
        MailUpdateSettings.Current.LiveConnectionEnabled = true;
        // Protocol tests start after a completed baseline. Startup-baseline
        // behavior is exercised separately with this state explicitly removed.
        foreach (var address in addresses)
            SyncStateStore.Save(new SyncState
            {
                AccountKey = AccountStore.NormalizeKey(address), UidValidity = "7",
                HighWaterUid = 49, IsBaselineInitialized = true,
                NotifiedUidValidity = "7", LastNotifiedUid = 49,
                LastSuccessfulSyncUtc = DateTime.UtcNow
            });
    }

    private static async Task GoalEResetAsync()
    {
        try { await InboxLiveService.SuspendAsync(); }
        catch (Exception) { }
        InboxLiveService.ResetForTests();
        SocketBrokerService.ResetForTests();
        StreamSocket.ResetOwnershipForTests();
        StreamSocket.ConnectedAsync = null;
        BackgroundTaskRegistration.ResetForTests();
        BackgroundExecutionManager.ResetForTests();
        BackgroundSyncService.ResetForTests();
        SocketActivityTrigger.ResetForTests();
        Windows.System.Power.PowerManager.ResetForTests();
        Windows.Networking.Connectivity.NetworkInformation.ResetForTests();
        MailUpdateSettings.Current.LiveConnectionEnabled = true;
        await ResetAccounts();
    }

    private static Task GoalEWaitForIdle() => WaitUntil(() =>
        InboxLiveService.CurrentSession != null &&
        InboxLiveService.CurrentSession.SupportsIdle &&
        InboxLiveService.State == InboxLiveConnectionState.Idle,
        "foreground IDLE session");

    private static BackgroundTaskRegistration GoalEBrokerRegistration() =>
        BackgroundTaskRegistration.AllTasks.Values.OfType<BackgroundTaskRegistration>()
            .FirstOrDefault(registration => registration.Name == SocketBrokerService.TaskName);

    private static async Task<StreamSocket> GoalECreateBrokeredSocketAsync(string id,
        ScriptedStream script, string accountKey, bool persistOwnership = true,
        string idleTag = "A4", int sequence = 4)
    {
        var socket = new StreamSocket();
        socket.EnableTransferOwnership(SocketBrokerService.TaskId,
            SocketActivityConnectedStandbyAction.Wake);
        StreamSocket.ScriptedInputs.Enqueue(script);
        await socket.ConnectAsync(new Windows.Networking.HostName("imap.gmail.com"), "993",
            SocketProtectionLevel.Tls12);
        await socket.CancelIOAsync();
        socket.TransferOwnership(id, SocketBrokerService.CreateContext(accountKey, idleTag, sequence),
            TimeSpan.FromMinutes(25));
        if (persistOwnership)
        {
            ApplicationData.Current.LocalSettings.Values[SocketBrokerService.OwnershipSocketIdKey] = id;
            ApplicationData.Current.LocalSettings.Values[SocketBrokerService.OwnershipAccountKeyKey] =
                AccountStore.NormalizeKey(accountKey);
        }
        return socket;
    }

    private static SocketActivityTriggerDetails GoalEDetails(string id,
        SocketActivityTriggerReason reason)
    {
        return new SocketActivityTriggerDetails(reason, SocketActivityInformation.AllSockets[id]);
    }

    // ---- Goal E foreground IDLE ----
    private static async Task GoalEIdleProtocolCases()
    {
        await GoalEAccountAsync(Account.Address);
        var options = new IdleLiveOptions { ReIdleInterval = TimeSpan.FromMinutes(25) };
        try
        {
            using (var cancellation = new CancellationTokenSource())
            {
                var script = GoalEScript(GoalEIdleOpen());
                script.Append("+ idling\r\n");
                var session = new GmailIdleSession(Account, cancellation.Token, options);
                int activity = 0;
                EventHandler handler = (sender, args) => Interlocked.Increment(ref activity);
                try
                {
                    bool supports = await session.ConnectAsync();
                    Assert(supports && session.SupportsIdle && session.HasCapability("IDLE"),
                        "CAPABILITY IDLE not detected");
                    var socket = StreamSocket.Connections.Last();
                    string wire = GoalEWritten(socket);
                    Assert(wire.Contains("A1 LOGIN \"me@example.com\""), "LOGIN not sent through the shared validation");
                    Assert(wire.Contains("A2 CAPABILITY"), "CAPABILITY missing before IDLE");
                    Assert(wire.Contains("A3 SELECT \"INBOX\""), "SELECT INBOX missing");
                    Equal(0, activity, "Connecting must never be reported as new mail");

                    session.MailboxActivity += handler;
                    Task run = session.RunIdleAsync(cancellation.Token);
                    await WaitUntil(() => session.IsInIdle, "IDLE continuation");
                    Assert(GoalEWritten(socket).Contains("A4 IDLE"), "IDLE command missing");

                    script.Append("* 2 EXISTS\r\n* 3 FETCH (UID 77 FLAGS (\\Seen))\r\n" +
                        "* 1 EXPUNGE\r\n* OK no mailbox change\r\n");
                    await WaitUntil(() => session.ActivityCount >= 3, "EXISTS/FETCH/EXPUNGE activity");
                    Equal(3, session.ActivityCount, "Only EXISTS/FETCH/EXPUNGE raise activity");
                    Equal(3, activity, "MailboxActivity event count");

                    cancellation.Cancel();
                    try { await run; }
                    catch (OperationCanceledException) { }
                }
                finally { session.Dispose(); }
            }

            using (var cancellation = new CancellationTokenSource())
            {
                GoalEScript(GoalEIdleOpen(false));
                var session = new GmailIdleSession(Account, cancellation.Token, options);
                try
                {
                    bool supports = await session.ConnectAsync();
                    Assert(!supports && !session.SupportsIdle && !session.HasCapability("IDLE"),
                        "No-IDLE CAPABILITY was not honored");
                    Assert(!GoalEWritten(StreamSocket.Connections.Last()).Contains("IDLE"),
                        "The client must never send IDLE without CAPABILITY");
                    bool rejected = false;
                    try { await session.RunIdleAsync(cancellation.Token); }
                    catch (InvalidOperationException) { rejected = true; }
                    Assert(rejected, "RunIdle must refuse a server without IDLE");
                }
                finally { session.Dispose(); }
            }
        }
        finally { await GoalEResetAsync(); }
    }

    private static async Task GoalEIdleReIdleCases()
    {
        await GoalEAccountAsync(Account.Address);
        var options = new IdleLiveOptions { ReIdleInterval = TimeSpan.FromMilliseconds(100) };
        try
        {
            using (var cancellation = new CancellationTokenSource())
            {
                var script = GoalEScript(GoalEIdleOpen());
                script.Append("+ idling\r\n");
                var session = new GmailIdleSession(Account, cancellation.Token, options);
                try
                {
                    Assert(await session.ConnectAsync(), "IDLE CAPABILITY missing");
                    Task run = session.RunIdleAsync(cancellation.Token);
                    await WaitUntil(() => session.IsInIdle, "first IDLE");
                    var socket = StreamSocket.Connections.Last();
                    await WaitUntil(() => GoalEWritten(socket).Contains("A4 IDLE"), "first IDLE command");
                    // Expire the token armed by the IDLE write while the healthy
                    // untimed read continues. DONE must arm a fresh token rather
                    // than trying to revive this canceled source with CancelAfter.
                    var wireField = typeof(GmailIdleSession).GetField("wire",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    object wire = wireField.GetValue(session);
                    var timeoutField = typeof(MailConnection).GetField("timeout",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    ((CancellationTokenSource)timeoutField.GetValue(wire)).CancelAfter(TimeSpan.FromMilliseconds(20));
                    await WaitUntil(() => GoalEWritten(socket).Contains("\r\nDONE"), "clean DONE re-IDLE");
                    script.Append("A4 OK IDLE terminated\r\n+ idling\r\n");
                    await WaitUntil(() => GoalEWritten(socket).Contains("A5 IDLE"), "renewed IDLE command");
                    await WaitUntil(() => session.IsInIdle, "renewed IDLE continuation");
                    cancellation.Cancel();
                    try { await run; }
                    catch (OperationCanceledException) { }
                }
                finally { session.Dispose(); }
            }

            using (var cancellation = new CancellationTokenSource())
            {
                var script = GoalEScript(GoalEIdleOpen());
                script.Append("+ idling\r\n");
                var session = new GmailIdleSession(Account, cancellation.Token, options);
                try
                {
                    Assert(await session.ConnectAsync(), "IDLE CAPABILITY missing for cancellation");
                    Task run = session.RunIdleAsync(cancellation.Token);
                    await WaitUntil(() => session.IsInIdle, "cancellable IDLE");
                    cancellation.Cancel();
                    try { await run; }
                    catch (OperationCanceledException) { }
                    Assert(!GoalEWritten(StreamSocket.Connections.Last()).Contains("\r\nDONE"),
                        "Cancellation during IDLE must not send DONE");
                }
                finally { session.Dispose(); }
            }

            using (var cancellation = new CancellationTokenSource())
            {
                var script = GoalEScript(GoalEIdleOpen());
                script.Append("+ idling\r\n");
                var session = new GmailIdleSession(Account, cancellation.Token, options, socket => true);
                try
                {
                    Assert(await session.ConnectAsync(), "IDLE CAPABILITY missing for exact-tag transfer");
                    await session.EnterIdleForBrokerAsync(cancellation.Token);
                    script.Append("A999 OK wrong command\r\n");
                    await Throws<IOException>(() => session.PrepareForBrokerTransferAsync(cancellation.Token));
                    Assert(!GoalEWritten(StreamSocket.Connections.Last()).Contains("A5 IDLE"),
                        "Wrong tagged DONE response was followed by a half-transfer fresh IDLE");
                }
                finally { session.Dispose(); }
            }
        }
        finally { await GoalEResetAsync(); }
    }

    private static async Task LiveCatchupCases()
    {
        foreach (bool reconnect in new[] { true, false })
        {
            await GoalEAccountAsync(Account.Address);
            GoalDResetStores(Account.Key);
            GoalDSaveBaseline(Account.Key, 0);
            MailNotificationService.EnsureSubscribed();
            MailNotificationService.ForegroundOverrideForTests = true;
            MailUpdateSettings.Current.NotificationsEnabled = true;
            MailUpdateSettings.Current.NotifyWhileForeground = true;
            InboxLiveService.Options = new IdleLiveOptions
            {
                DebounceInterval = TimeSpan.FromMilliseconds(5),
                RecoveryInterval = TimeSpan.FromMilliseconds(20),
                ForegroundSafetyInterval = reconnect ? TimeSpan.FromMinutes(1) : TimeSpan.FromMilliseconds(60)
            };
            int changes = 0;
            EventHandler<MailSyncCompletedEventArgs> handler = (sender, args) => Interlocked.Increment(ref changes);
            MailSyncService.InboxChanged += handler;
            try
            {
                string greeting = GoalEIdleOpen();
                if (reconnect) greeting = greeting.Replace("A3 OK selected", "* OK [UIDNEXT 101]\r\nA3 OK selected");
                GoalEScript(greeting + "+ idling\r\n");
                Reply(Open(1) + StatusLine(1, 101) + "* SEARCH 100\r\nA4 OK search\r\n" +
                    HeaderFetch(SyncHeader("Sender <sender@example.com>", "New arrival"), uid: 100) + "A5 OK fetch\r\n");
                await InboxLiveService.StartAsync();
                await WaitUntil(() => Volatile.Read(ref changes) >= 1 && ToastNotifier.Shown.Count >= 1,
                    reconnect ? "SELECT catch-up without EXISTS" : "silent IDLE safety sync");
                Equal(100L, SyncStateStore.Load(Account.Key).HighWaterUid, "Catch-up did not advance processed UID");
                Equal(1, ToastNotifier.Shown.Count, "Catch-up duplicated notification");
                Assert(!ToastNotifier.Shown[0].SuppressPopup, "Foreground popup preference ignored");
                Assert(InboxLiveService.CurrentSession != null, "Safety sync replaced the live session");
            }
            finally
            {
                MailSyncService.InboxChanged -= handler;
                await GoalEResetAsync();
                MailNotificationService.ResetForTests();
                ToastNotificationManager.ResetForTests();
                MailUpdateSettings.Current.NotifyWhileForeground = false;
            }
        }
    }

    private static async Task ForegroundRecoveryCases()
    {
        await GoalEAccountAsync(Account.Address);
        InboxLiveService.Options = new IdleLiveOptions
        {
            DebounceInterval = TimeSpan.FromMilliseconds(10),
            RecoveryInterval = TimeSpan.FromMilliseconds(60)
        };
        try
        {
            var script = GoalEScript(GoalEIdleOpen() + "+ idling\r\n");
            await InboxLiveService.StartAsync();
            await GoalEWaitForIdle();
            DateTime beforeRecovery = SyncStateStore.Load(Account.Key).LastSuccessfulSyncUtc;
            Reply("* BYE temporarily unavailable\r\n");
            Reply(Open(1) + StatusLine(0, 51) + "* SEARCH\r\nA4 OK search\r\n");
            script.Append("* 2 EXISTS\r\n");
            await WaitUntil(() => SyncStateStore.Load(Account.Key).LastSuccessfulSyncUtc > beforeRecovery,
                "failed sync recovery without another IDLE event");
            Assert(InboxLiveService.SyncRequestCount >= 2, "Failed activity was not retried");
            int requests = InboxLiveService.SyncRequestCount;
            await Task.Delay(180);
            Equal(requests, InboxLiveService.SyncRequestCount, "Healthy IDLE kept polling after recovery");
        }
        finally { await GoalEResetAsync(); }
    }

    private static async Task ForegroundBaselineCases()
    {
        await GoalEAccountAsync(Account.Address);
        SyncStateStore.Clear(Account.Key);
        try
        {
            GoalEScript(Open(1) + StatusLine(0, 50));
            GoalEScript(GoalEIdleOpen() + "+ idling\r\n");
            await InboxLiveService.StartAsync();
            await GoalEWaitForIdle();
            var state = SyncStateStore.Load(Account.Key);
            Assert(state.IsBaselineInitialized && state.HighWaterUid == 49,
                "Fresh foreground session reached IDLE without establishing history");
            Assert(!StreamSocket.Connections.Last().IsDisposed, "Baseline closed the live session");
        }
        finally { await GoalEResetAsync(); }
    }

    private static async Task GoalELiveCoalescingCases()
    {
        await GoalEAccountAsync(Account.Address);
        InboxLiveService.Options = new IdleLiveOptions
        {
            ReIdleInterval = TimeSpan.FromMinutes(10),
            DebounceInterval = TimeSpan.FromMilliseconds(60),
            StableConnectionDuration = TimeSpan.Zero
        };
        int syncs = 0;
        MailSyncTrigger lastTrigger = MailSyncTrigger.Background;
        EventHandler<MailSyncCompletedEventArgs> handler = (sender, args) =>
        {
            syncs++;
            lastTrigger = args.Run.Trigger;
        };
        MailSyncService.SyncCompleted += handler;
        try
        {
            var script = GoalEScript(GoalEIdleOpen());
            script.Append("+ idling\r\n");
            await InboxLiveService.StartAsync();
            await GoalEWaitForIdle();
            Equal(0, syncs, "A live connection must not synchronize or notify merely on connect");

            Reply(Open(1) + StatusLine(0, 50));
            script.Append("* 2 EXISTS\r\n* 3 FETCH (UID 10 FLAGS ())\r\n* 2 EXPUNGE\r\n");
            await WaitUntil(() => InboxLiveService.SyncRequestCount >= 1, "debounced sync request");
            await WaitUntil(() => syncs >= 1, "shared MailSyncService pass");
            await Task.Delay(250);
            Equal(1, InboxLiveService.SyncRequestCount,
                "One debounced request for the whole activity burst");
            Equal(1, syncs, "The live path must not create duplicate sync passes");
            Equal(MailSyncTrigger.Foreground, lastTrigger, "Foreground activity uses the foreground trigger");
            Assert(InboxLiveService.ActivityEvents >= 3, "Every untagged change was observed");
            Equal(0, InboxLiveService.FallbackSyncRequestCount,
                "An IDLE-capable session must not use the status fallback");
        }
        finally
        {
            MailSyncService.SyncCompleted -= handler;
            await GoalEResetAsync();
        }
    }

    private static async Task GoalENoIdleFallbackCases()
    {
        await GoalEAccountAsync(Account.Address);
        InboxLiveService.Options = new IdleLiveOptions
        {
            ReIdleInterval = TimeSpan.FromMinutes(10),
            DebounceInterval = TimeSpan.FromMilliseconds(50),
            StableConnectionDuration = TimeSpan.Zero,
            NoIdleFallbackInterval = TimeSpan.FromMilliseconds(40),
            BackoffSeconds = new[] { 1 },
            BackoffDelayAsync = (delay, token) => Task.Delay(20, token)
        };
        MailSyncTrigger lastTrigger = MailSyncTrigger.Background;
        EventHandler<MailSyncCompletedEventArgs> handler = (sender, args) => lastTrigger = args.Run.Trigger;
        MailSyncService.SyncCompleted += handler;
        try
        {
            int firstConnection = StreamSocket.Connections.Count;
            GoalEScript(GoalEIdleOpen(false));
            Reply(Open(1) + StatusLine(0, 50));
            Reply(Open(1) + StatusLine(0, 51));
            bool queuedSecondScript = false;
            StreamSocket.ConnectedAsync = socket =>
            {
                // The first fallback sync has taken its Reply and its socket;
                // only now may the next live reconnect receive another
                // scripted no-IDLE protocol, without stealing the sync reply.
                if (!queuedSecondScript && InboxLiveService.NoIdleSessionCount >= 1)
                {
                    queuedSecondScript = true;
                    GoalEScript(GoalEIdleOpen(false));
                }
                return Task.CompletedTask;
            };
            await InboxLiveService.StartAsync();
            await WaitUntil(() => InboxLiveService.NoIdleSessionCount >= 2,
                "CAPABILITY re-check on reconnect");
            await WaitUntil(() => InboxLiveService.FallbackSyncRequestCount >= 2,
                "five-minute status fallback runs");
            Equal(MailSyncTrigger.Foreground, lastTrigger, "Open-app fallback uses the foreground gate");
            for (int i = firstConnection; i < StreamSocket.Connections.Count; i++)
                Assert(!GoalEWritten(StreamSocket.Connections[i]).Contains(" IDLE"),
                    "No-IDLE server must never receive IDLE");
            MailUpdateSettings.Current.LiveConnectionEnabled = false;
            await WaitUntil(() => InboxLiveService.State == InboxLiveConnectionState.Stopped,
                "disabled no-IDLE live service stops");
        }
        finally
        {
            MailSyncService.SyncCompleted -= handler;
            await GoalEResetAsync();
        }
    }

    private static async Task MailboxRecoveryWakeCases()
    {
        await GoalEAccountAsync(Account.Address);
        var vm = new MainPageViewModel();
        InboxLiveService.Options = new IdleLiveOptions { BackoffSeconds = new[] { 120 } };
        try
        {
            Reply("");
            StreamSocket.ConnectedAsync = socket => throw new System.Runtime.InteropServices.COMException(
                "refused", unchecked((int)0x800704C9));
            await InboxLiveService.StartAsync();
            await WaitUntil(() => InboxLiveService.State == InboxLiveConnectionState.Backoff, "refused live connection");
            StreamSocket.ConnectedAsync = null;
            InboxLiveService.MailboxReachable(new MailAccount("other@example.com", "irrelevant"));
            Equal(InboxLiveConnectionState.Backoff, InboxLiveService.State, "Other account interrupted delay");
            var mailbox = GoalEScript(PreviewPage(49));
            mailbox.End();
            GoalEScript(GoalEIdleOpen() + "+ idling\r\n");
            vm.Activate();
            await GoalEWaitForIdle();
            await WaitForIdle(vm);
            Assert(vm.Emails.Single().Id == "INBOX:7:49" && InboxLiveService.LastError == null,
                "Mailbox recovery failed to restore foreground IDLE");
        }
        finally
        {
            StreamSocket.ConnectedAsync = null;
            vm.Deactivate();
            await GoalEResetAsync();
        }
    }

    private static async Task GoalEReconnectBackoffCases()
    {
        await GoalEAccountAsync(Account.Address);
        var delays = new List<TimeSpan>();
        InboxLiveService.Options = new IdleLiveOptions
        {
            ReIdleInterval = TimeSpan.FromMinutes(10),
            DebounceInterval = TimeSpan.FromMilliseconds(20),
            StableConnectionDuration = TimeSpan.Zero,
            BackoffSeconds = new[] { 1, 2 },
            BackoffDelayAsync = async (delay, token) =>
            {
                lock (delays) delays.Add(delay);
                await Task.Delay(150, token).ConfigureAwait(false);
            }
        };
        try
        {
            var defaults = new IdleLiveOptions().BackoffSeconds;
            Assert(defaults.SequenceEqual(new[] { 5, 10, 30, 60, 120 }),
                "Production reconnect backoff is not bounded 5/10/30/60/120");

            await InboxLiveService.StartAsync();
            await WaitUntil(() => InboxLiveService.ReconnectAttempts >= 1, "first connection failure");
            var script = GoalEScript(GoalEIdleOpen());
            script.Append("+ idling\r\n");
            await GoalEWaitForIdle();
            await Task.Delay(50);
            script.End();
            await WaitUntil(() =>
            {
                lock (delays) return delays.Count >= 2;
            }, "failure after a stable connection");
            Assert(InboxLiveService.CurrentSession == null && StreamSocket.Connections.Last().IsDisposed,
                "Failed listener remained open during reconnect delay");
            lock (delays)
            {
                Assert(delays.Count >= 2, "Backoff delays were not observed");
                Equal(TimeSpan.FromSeconds(1), delays[0], "First bounded delay");
                Equal(TimeSpan.FromSeconds(1), delays[1],
                    "Stable connection must reset reconnect backoff");
            }
        }
        finally { await GoalEResetAsync(); }
    }

    private static async Task LiveCleanupCases()
    {
        await GoalEAccountAsync(Account.Address);
        try
        {
            foreach (bool stalled in new[] { false, true })
            {
                GoalEScript(GoalEIdleOpen());
                using (var session = new GmailIdleSession(Account, CancellationToken.None))
                {
                    await session.ConnectAsync();
                    var socket = StreamSocket.Connections.Last();
                    var loop = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    Task close = InboxLiveService.CloseSessionAfterLoopAsync(session, loop.Task);
                    Assert(!socket.IsDisposed && !close.IsCompleted, "Disposed while cancellation was pending");
                    if (!stalled) loop.SetResult(true);
                    Assert(await Task.WhenAny(close, Task.Delay(2500)) == close, "Cleanup waited indefinitely");
                    await close;
                    Assert(socket.IsDisposed, "Old listener leaked after shutdown");
                    if (stalled) loop.SetResult(true);
                }
            }
        }
        finally { await GoalEResetAsync(); }
    }

    private static async Task GoalEAccountSwitchCases()
    {
        await GoalEAccountAsync("switch-a@example.com", "switch-b@example.com");
        InboxLiveService.Options = new IdleLiveOptions
        {
            ReIdleInterval = TimeSpan.FromMinutes(10),
            DebounceInterval = TimeSpan.FromMilliseconds(50),
            StableConnectionDuration = TimeSpan.Zero
        };
        try
        {
            var first = GoalEScript(GoalEIdleOpen());
            first.Append("+ idling\r\n");
            await InboxLiveService.StartAsync();
            await GoalEWaitForIdle();
            var firstSocket = StreamSocket.Connections.Last();
            Assert(firstSocket.OwnershipEnabled, "Brokered foreground socket did not enable ownership");
            int connections = StreamSocket.Connections.Count;

            var second = GoalEScript(GoalEIdleOpen());
            second.Append("+ idling\r\n");
            await AuthService.SwitchAccountAsync("switch-b@example.com");
            string key = AccountStore.NormalizeKey("switch-b@example.com");
            await WaitUntil(() => InboxLiveService.CurrentAccountKey == key &&
                InboxLiveService.CurrentSession != null &&
                InboxLiveService.State == InboxLiveConnectionState.Idle,
                "new account live session");
            await WaitUntil(() => firstSocket.IsDisposed, "old account socket cleanup", 1000);
            Equal(connections + 1, StreamSocket.Connections.Count,
                "Exactly one new live connection after the switch");
            Assert(InboxLiveService.AccountSwitchCount >= 1, "Account switch was not counted");
            Assert(GoalEWritten(StreamSocket.Connections.Last()).Contains("A4 IDLE"),
                "The new account did not enter IDLE");
        }
        finally { await GoalEResetAsync(); }
    }

    private static async Task GoalENotificationCases()
    {
        await GoalEAccountAsync(Account.Address);
        string key = Account.Key;
        GoalDSaveBaseline(key, 1);
        GoalDResetStores(key);
        GoalDSaveBaseline(key, 1);
        MailNotificationService.EnsureSubscribed();
        InboxLiveService.Options = new IdleLiveOptions
        {
            ReIdleInterval = TimeSpan.FromMinutes(10),
            DebounceInterval = TimeSpan.FromMilliseconds(50),
            StableConnectionDuration = TimeSpan.Zero
        };
        try
        {
            var script = GoalEScript(GoalEIdleOpen());
            script.Append("+ idling\r\n");
            await InboxLiveService.StartAsync();
            await GoalEWaitForIdle();
            Equal(0, ToastNotifier.Shown.Count,
                "Connecting or entering IDLE must never show a notification");

            Reply(Open(1) + StatusLine(1, 101) + "* SEARCH 100\r\nA4 OK search\r\n" +
                Fetch(Part("live body"), uid: 100) + "A5 OK fetch\r\n");
            script.Append("* 2 EXISTS\r\n");
            await WaitUntil(() => ToastNotifier.Shown.Count >= 1, "live toast");
            await Task.Delay(250);
            Equal(1, ToastNotifier.Shown.Count,
                "One live activity burst must show exactly one toast");
            Equal(MailNotificationService.GetGroup(key), ToastNotifier.Shown[0].Group,
                "Live toast uses the stable per-account group");
            Equal("inbox-v7-u100", ToastNotifier.Shown[0].Tag, "Live toast target");
            Equal(1, InboxLiveService.SyncRequestCount, "One shared sync pass for the burst");

            // A second burst over the same live socket must reuse the shared
            // notification dedupe instead of stacking another toast.
            Reply(Open(1) + StatusLine(1, 101));
            script.Append("* 3 EXISTS\r\n");
            await WaitUntil(() => InboxLiveService.SyncRequestCount >= 2, "second live sync");
            await Task.Delay(250);
            Equal(1, ToastNotifier.Shown.Count,
                "Repeated live activity duplicated a notification");
            Equal(2, InboxLiveService.SyncRequestCount, "Live sync request count");
        }
        finally
        {
            await GoalEResetAsync();
            SyncStateStore.Clear(key);
            MailNotificationService.ResetForTests();
            ToastNotificationManager.ResetForTests();
            LiveTileService.ResetForTests();
            TileUpdateManager.ResetForTests();
            BadgeUpdateManager.ResetForTests();
            MailUpdateSettings.Current.NotificationsEnabled = true;
            MailUpdateSettings.Current.NotifyWhileForeground = false;
            MailUpdateSettings.Current.ShowMessageDetails = true;
        }
    }

    // ---- Goal E socket broker ----
    private static async Task GitHubReleaseCases()
    {
        const string bundle = "GmailMobile_1.2.0.0_arm.appxbundle";
        string Asset(string name) => "{\"state\":\"uploaded\",\"name\":\"" + name +
            "\",\"browser_download_url\":\"https://example.org/ignored\"}";
        string json = "{\"tag_name\":\"Release\",\"draft\":false,\"prerelease\":false,\"assets\":[" +
            Asset(bundle) + "]}";
        GitHubRelease Parse(string data) => GitHubRelease.Parse(Encoding.UTF8.GetBytes(data));
        var result = Parse(json);
        Equal(new Version(1, 2, 0, 0), result.Version, "Read the full package version");
        Equal("https://github.com/AlexGromov63/GmailMobileForLumia/releases/download/Release/" + bundle,
            result.DownloadUri.AbsoluteUri, "Download must stay in the official repository");
        var multi = Parse(json.Replace("Release", "v1.2").Replace(Asset(bundle),
            Asset(bundle.Replace("1.2.0.0", "1.2.0.10")) + "," +
            Asset(bundle.Replace("1.2.0.0", "1.2.0.2")) + "," + Asset(bundle)));
        Equal(new Version(1, 2, 0, 10), multi.Version, "Asset order and lexical versions");
        Assert(Parse(json.Replace("1.2.0.0", "1.1.0.0")).Version < result.Version, "Older version ordering");
        foreach (string invalid in new[] { json.Replace("Release", "../other"), json.Replace("uploaded", "new"),
            json.Replace("draft\":false", "draft\":true"), json.Replace("prerelease\":false", "prerelease\":true"),
            json.Replace(Asset(bundle), ""), json.Replace("_arm.", "_x86."), json.Replace("1.2.0.0", "1.2.0"),
            json.Replace("GmailMobile_", "GmailMobilePreview_"),
            json.Replace("1.2.0.0", "1.65536.0.0"), json.Replace(bundle, bundle + ".zip") })
            Assert(Parse(invalid) == null, "Invalid bundle offered: " + invalid);

        try
        {
            await GitHubRelease.CheckAsync(new CancellationToken(true));
            throw new Exception("Cancelled check ran");
        }
        catch (OperationCanceledException) { }

        string app = Path.Combine(Root(), "src/UwpApp");
        var callers = Directory.GetFiles(app, "*.cs", SearchOption.AllDirectories)
            .Where(file => File.ReadAllText(file).Contains("GitHubRelease.CheckAsync(")).ToArray();
        Assert(callers.Length == 1 && Path.GetFileName(callers[0]) == "SettingsPage.xaml.cs" &&
            MethodBody(File.ReadAllText(callers[0]), "private async void CheckRelease_Click").Contains("GitHubRelease.CheckAsync("),
            "Update request must be confined to the Settings button");
    }

    private static async Task BackgroundUpdateCases()
    {
        await GoalEAccountAsync(Account.Address);
        var settings = MailUpdateSettings.Current;
        bool original = settings.BackgroundChecksEnabled;
        var id = Windows.ApplicationModel.Package.Current.Id;
        string originalPackage = id.FullName;
        try
        {
            id.FullName = "GmailMobile_1.1.0.0_x86__test";
            settings.BackgroundChecksEnabled = true;
            await BackgroundSyncService.EnsureRegisteredAsync();
            await SocketBrokerService.EnsureRegisteredAsync();
            var oldBroker = GoalEBrokerRegistration();
            var oldTimer = (BackgroundTaskRegistration)BackgroundTaskRegistration.AllTasks.Values
                .Single(t => t.Name == BackgroundSyncService.TaskName);
            var oldSocket = await GoalECreateBrokeredSocketAsync("old-version", new ScriptedStream(""), Account.Key);
            int resets = BackgroundExecutionManager.RemoveCount;
            id.FullName = "GmailMobile_1.2.0.0_x86__test";
            await Task.WhenAll(SocketBrokerService.EnsureRegisteredAsync(), BackgroundSyncService.EnsureRegisteredAsync());
            Equal(resets + 1, BackgroundExecutionManager.RemoveCount, "Package access refresh count");
            Assert(oldTimer.IsUnregistered && oldBroker.IsUnregistered && oldSocket.IsDisposed,
                "Update reused an obsolete task or socket");
            Equal(3, BackgroundTaskRegistration.AllTasks.Count, "Update lost or duplicated registrations");
            var registrations = BackgroundTaskRegistration.AllTasks.Keys.ToArray();
            await Task.WhenAll(BackgroundSyncService.EnsureRegisteredAsync(), SocketBrokerService.EnsureRegisteredAsync());
            Equal(resets + 1, BackgroundExecutionManager.RemoveCount, "Same version reset Windows access");
            Assert(registrations.All(key => BackgroundTaskRegistration.AllTasks.ContainsKey(key)),
                "Same version restarted the timer or broker");

            id.FullName = "GmailMobile_1.2.0.1_x86__test";
            BackgroundExecutionManager.NextStatus = BackgroundAccessStatus.DeniedByUser;
            await Task.WhenAll(BackgroundSyncService.EnsureRegisteredAsync(), SocketBrokerService.EnsureRegisteredAsync());
            Equal(0, BackgroundTaskRegistration.AllTasks.Count, "Upgrade ignored background denial");
            Assert(BackgroundSyncService.LastStatus.IsDenied && SocketBrokerService.LastStatus ==
                SocketBrokerRegistrationStatus.Denied, "Denial after update was not surfaced");
        }
        finally
        {
            id.FullName = originalPackage;
            settings.BackgroundChecksEnabled = original;
            await GoalEResetAsync();
        }
    }

    private static async Task GoalEBrokerRegistrationCases()
    {
        await GoalEAccountAsync(Account.Address);
        var settings = MailUpdateSettings.Current;
        bool background = settings.BackgroundChecksEnabled;
        try
        {
            settings.BackgroundChecksEnabled = true;
            await BackgroundSyncService.EnsureRegisteredAsync();
            var status = await SocketBrokerService.EnsureRegisteredAsync();
            Equal(SocketBrokerRegistrationStatus.Registered, status, "Socket broker registration");
            Equal(3, BackgroundTaskRegistration.AllTasks.Count, "Timer, internet recovery and socket broker coexist");
            var broker = GoalEBrokerRegistration();
            Assert(broker != null && broker.Trigger is SocketActivityTrigger && broker.IsNetworkRequested,
                "SocketActivityTrigger registration shape");
            Assert(BackgroundTaskBuilder.Created.All(builder => builder.TaskEntryPoint == null),
                "In-process socket task must not set TaskEntryPoint");

            var again = await SocketBrokerService.EnsureRegisteredAsync();
            Equal(SocketBrokerRegistrationStatus.AlreadyRegistered, again, "Stable broker registration");
            Equal(1, BackgroundTaskRegistration.AllTasks.Values.Count(registration =>
                registration.Name == SocketBrokerService.TaskName), "No duplicate broker task");

            var wakeProbe = new StreamSocket();
            StreamSocket.RejectWakeStandby = true;
            try
            {
                Assert(SocketBrokerService.TryEnableTransferOwnership(wakeProbe),
                    "Wake failure did not fall back to DoNotWake");
                Equal(SocketActivityConnectedStandbyAction.DoNotWake, wakeProbe.OwnershipAction,
                    "Fallback standby action");
                Equal(1, StreamSocket.WakeEnableAttempts, "Wake was attempted first");
                Equal(1, StreamSocket.DoNotWakeEnableAttempts, "DoNotWake retry count");
            }
            finally
            {
                wakeProbe.Dispose();
                StreamSocket.RejectWakeStandby = false;
            }

            StreamSocket.RejectWakeStandby = true;
            StreamSocket.RejectDoNotWakeStandby = true;
            var unsupported = new StreamSocket();
            try
            {
                Assert(!SocketBrokerService.TryEnableTransferOwnership(unsupported),
                    "Unsupported ownership transfer was accepted");
                Assert(!SocketBrokerService.IsRegistered,
                    "Unsupported broker was not disabled cleanly");
                Equal(SocketBrokerRegistrationStatus.Unsupported, SocketBrokerService.LastStatus,
                    "Unsupported broker status");
                Assert(!BackgroundTaskRegistration.AllTasks.Values.Any(registration =>
                    registration.Name == SocketBrokerService.TaskName), "Broker task survived disablement");
                Assert(BackgroundTaskRegistration.AllTasks.Values.Any(registration =>
                    registration.Name == BackgroundSyncService.TaskName), "TimeTrigger was removed with the broker");
            }
            finally
            {
                unsupported.Dispose();
                StreamSocket.RejectWakeStandby = false;
                StreamSocket.RejectDoNotWakeStandby = false;
            }

            int latchedRequests = BackgroundExecutionManager.RequestCount;
            var stillLatched = await SocketBrokerService.EnsureRegisteredAsync();
            Equal(SocketBrokerRegistrationStatus.Unsupported, stillLatched,
                "Healthy power/network must not clear an API-failure latch");
            Equal(latchedRequests, BackgroundExecutionManager.RequestCount,
                "API-failure latch retried during the cooldown");
            ApplicationData.Current.LocalSettings.Values[SocketBrokerService.FailureTimeKey] =
                DateTime.UtcNow.AddMinutes(-2).Ticks;
            Equal(SocketBrokerRegistrationStatus.Registered, await SocketBrokerService.EnsureRegisteredAsync(),
                "A transient Windows failure permanently disabled background delivery");

            BackgroundExecutionManager.NextStatus = BackgroundAccessStatus.DeniedByUser;
            var denied = await SocketBrokerService.EnsureRegisteredAsync(force: true);
            Equal(SocketBrokerRegistrationStatus.Denied, denied, "Denied background access status");
            Assert(!BackgroundTaskRegistration.AllTasks.Values.Any(registration =>
                registration.Name == SocketBrokerService.TaskName), "Denied broker registered a task");
            Assert(BackgroundTaskRegistration.AllTasks.Values.Any(registration =>
                registration.Name == BackgroundSyncService.TaskName), "Denied broker removed the TimeTrigger");
        }
        finally
        {
            settings.BackgroundChecksEnabled = background;
            await GoalEResetAsync();
        }
    }

    private static async Task GoalEBrokerReclaimCases()
    {
        await GoalEAccountAsync(Account.Address);
        try
        {
            await SocketBrokerService.EnsureRegisteredAsync();
            var valid = await GoalECreateBrokeredSocketAsync("valid", new ScriptedStream(""), Account.Key,
                persistOwnership: false);
            var stale = await GoalECreateBrokeredSocketAsync("stale", new ScriptedStream(""),
                "old@example.com", persistOwnership: false);
            var duplicate = await GoalECreateBrokeredSocketAsync("duplicate", new ScriptedStream(""),
                Account.Key, persistOwnership: false);
            ApplicationData.Current.LocalSettings.Values[SocketBrokerService.OwnershipSocketIdKey] = "valid";
            ApplicationData.Current.LocalSettings.Values[SocketBrokerService.OwnershipAccountKeyKey] = Account.Key;
            SocketActivityInformation.AddForTests("datagram", SocketBrokerService.TaskId,
                SocketActivityKind.DatagramSocket, SocketBrokerService.CreateContext(Account.Key), null);

            var result = SocketBrokerService.ReclaimForActiveAccount();
            Assert(ReferenceEquals(valid, result.Socket), "Active account socket was not reclaimed");
            Equal(Account.Key, result.AccountKey, "Reclaimed account key");
            Equal(1, result.DiscardedStale, "Wrong-account socket was not discarded");
            Equal(1, result.DiscardedDuplicates, "Duplicate same-account socket was not discarded");
            Assert(stale.IsDisposed && duplicate.IsDisposed,
                "Discarded sockets were not closed");
            Assert(!valid.IsDisposed && !valid.IsOwnedByBroker,
                "Reclaimed active socket was closed or left owned");
            Assert(!SocketActivityInformation.AllSockets.ContainsKey("valid") &&
                !SocketActivityInformation.AllSockets.ContainsKey("stale") &&
                !SocketActivityInformation.AllSockets.ContainsKey("duplicate"),
                "Reclaim left a stream socket brokered");
            Assert(SocketActivityInformation.AllSockets.ContainsKey("datagram"),
                "Reclaim touched a non-stream broker entry");
            valid.Dispose();

            var disabled = await GoalECreateBrokeredSocketAsync("disabled", new ScriptedStream(""),
                Account.Key);
            MailUpdateSettings.Current.LiveConnectionEnabled = false;
            var none = SocketBrokerService.ReclaimForActiveAccount();
            Assert(none.Socket == null, "Disabled live connection reclaimed a socket");
            Assert(disabled.IsDisposed, "Disabled live connection did not discard the brokered socket");
            MailUpdateSettings.Current.LiveConnectionEnabled = true;
        }
        finally { await GoalEResetAsync(); }
    }

    private static async Task StalledHandoffCases()
    {
        await GoalEAccountAsync(Account.Address);
        var stalled = new TaskCompletionSource<bool>();
        try
        {
            MailNotificationService.EnsureSubscribed();
            MailNotificationService.SetAppForeground(false);
            MailUpdateSettings.Current.NotificationsEnabled = true;
            GoalEScript(GoalEIdleOpen() + "+ idling\r\n");
            await InboxLiveService.StartAsync();
            await WaitUntil(() => InboxLiveService.CurrentSession?.IsInIdle == true, "confirmed idle before minimize");
            var original = StreamSocket.Connections.Last();
            original.CancelIoCompletion = stalled.Task;
            var incoming = GoalEScript(GoalEIdleOpen() + "+ idling\r\n");
            await InboxLiveService.SuspendAsync(early: true);
            await InboxLiveService.SuspendAsync();
            Assert(original.IsDisposed && original.TransferCount == 0, "Transferred a reader with stalled cancellation");
            Equal("OK", SocketBrokerService.LastHandoffStatus, "Stalled reader consumed the full handoff budget");
            Equal(1, SocketBrokerService.TransferCount, "Minimize plus suspend duplicated the handoff");
            int before = ToastNotifier.Shown.Count;
            incoming.Append("* 2 EXISTS\r\n");
            Reply(Open(1) + StatusLine(1, 51) + "* SEARCH 50\r\nA4 OK search\r\n" +
                HeaderFetch(SyncHeader("Sender", "Minimized"), 50) + "A5 OK fetch\r\n");
            await SocketBrokerService.RunActivationAsync(new FakeBackgroundTask(), null,
                GoalEDetails(SocketBrokerService.BrokeredSocketId, SocketActivityTriggerReason.SocketActivity));
            Equal(before + 1, ToastNotifier.Shown.Count, "Minimized replacement lost the notification");
            Assert(!ToastNotifier.Shown.Last().SuppressPopup, "Minimized notification was silent");
        }
        finally
        {
            stalled.TrySetResult(true);
            await GoalEResetAsync();
        }
    }

    private static async Task ClosedBrokerCases()
    {
        await GoalEAccountAsync(Account.Address);
        try
        {
            MailNotificationService.EnsureSubscribed();
            MailNotificationService.SetAppForeground(false);
            MailUpdateSettings.Current.NotificationsEnabled = true;
            GoalEScript(GoalEIdleOpen() + "+ idling\r\n");
            await InboxLiveService.StartAsync();
            await WaitUntil(() => InboxLiveService.CurrentSession?.IsInIdle == true, "confirmed IDLE");
            var registration = SocketBrokerService.TaskId;
            var first = StreamSocket.Connections.Last();
            first.ClosedOnTransfer = true;
            var incoming = GoalEScript(GoalEIdleOpen() + "+ idling\r\n");
            await InboxLiveService.SuspendAsync();
            Assert(first.IsDisposed && SocketBrokerService.IsBrokerReady, "Closed suspension disabled the broker");
            var second = StreamSocket.Connections.Last();
            Assert(second.IsOwnedByBroker && second != first, "No replacement on suspension");
            second.ClosedOnTransfer = true;
            int before = ToastNotifier.Shown.Count;
            for (int i = 0; i < 2; i++)
            {
                var id = SocketBrokerService.BrokeredSocketId;
                int uid = 50 + i;
                int reads = incoming.ReadCallCount;
                incoming.Append("* " + (i + 2) + " EXISTS\r\n");
                GoalEScript(Open(1) + StatusLine(1, uid + 1) + "* SEARCH " + uid + "\r\nA4 OK search\r\n" +
                    HeaderFetch(SyncHeader("Sender", "Arrival " + uid), uid) + "A5 OK fetch\r\n");
                var replacement = i == 0 ? GoalEScript(GoalEIdleOpen() + "+ idling\r\n") : null;
                await SocketBrokerService.RunActivationAsync(new FakeBackgroundTask(), null,
                    GoalEDetails(id, SocketActivityTriggerReason.SocketActivity));
                Equal(reads + 1, incoming.ReadCallCount, "Wake started an unnecessary pending read");
                Equal(before + i + 1, ToastNotifier.Shown.Count, "Lost or duplicate background notification");
                Equal(registration, SocketBrokerService.TaskId, "Socket failure removed task registration");
                Equal(i == 0 ? SocketBrokerActivationOutcome.Reconnected : SocketBrokerActivationOutcome.Processed,
                    SocketBrokerService.LastActivationOutcome, "Incorrect wake outcome");
                Equal("SocketActivity / " + SocketBrokerService.LastActivationOutcome,
                    SocketBrokerService.LastWakeStatus, "Wake result missing from Settings");
                Equal(1, SocketActivityInformation.AllSockets.Count, "Expected one brokered connection");
                incoming = replacement;
            }
        }
        finally { await GoalEResetAsync(); }
    }

    private static async Task SuspensionReconnectCases()
    {
        await GoalEAccountAsync(Account.Address);
        try
        {
            MailNotificationService.EnsureSubscribed();
            MailNotificationService.SetAppForeground(false);
            MailUpdateSettings.Current.NotificationsEnabled = true;
            GoalEScript("* BYE server disconnected\r\n");
            await InboxLiveService.StartAsync();
            await WaitUntil(() => InboxLiveService.State == InboxLiveConnectionState.Backoff,
                "disconnected before suspension");
            var replacement = GoalEScript(GoalEIdleOpen() + "+ idling\r\n");
            await InboxLiveService.SuspendAsync();
            Equal("OK", SocketBrokerService.LastHandoffStatus, "Suspension recovery handoff");
            var id = SocketBrokerService.BrokeredSocketId;
            Assert(id != null && SocketActivityInformation.AllSockets.ContainsKey(id),
                "No socket after suspension during reconnect");
            int before = ToastNotifier.Shown.Count;
            var arrival = DateTime.UtcNow;
            replacement.Append("* 2 EXISTS\r\n");
            Reply(Open(1) + StatusLine(1, 51) + "* SEARCH 50\r\nA4 OK search\r\n" +
                HeaderFetch(SyncHeader("Sender", "Mail after suspension"), 50) + "A5 OK fetch\r\n");
            await SocketBrokerService.RunActivationAsync(new FakeBackgroundTask(), null,
                GoalEDetails(id, SocketActivityTriggerReason.SocketActivity));
            Equal(before + 1, ToastNotifier.Shown.Count, "Suspended arrival lost its toast");
            Assert(!ToastNotifier.Shown.Last().SuppressPopup, "Suspended arrival was silent");
            Assert(MailNotificationService.LastMailToastUtc >= arrival, "Missing real mail toast diagnostic");
            Assert(SocketActivityInformation.AllSockets.ContainsKey(id), "Wake lost the recovered socket");
        }
        finally { await GoalEResetAsync(); }
    }

    private static string ArrivalReply(int uid) =>
        Open(1) + StatusLine(1, uid + 1) + "* SEARCH " + uid + "\r\nA4 OK search\r\n" +
        HeaderFetch(SyncHeader("Sender", "Arrival " + uid), uid) + "A5 OK fetch\r\n";

    private static async Task InterruptedHandoffCases()
    {
        await GoalEAccountAsync(Account.Address);
        try
        {
            MailUpdateSettings.Current.NotificationsEnabled = true;
            MailNotificationService.EnsureSubscribed();
            MailNotificationService.SetAppForeground(false);
            int before = ToastNotifier.Shown.Count;
            var input = GoalEScript(GoalEIdleOpen() + "+ idling\r\n* 2 EX");
            await InboxLiveService.StartAsync();
            await WaitUntil(() => input.ReadCallCount >= 2, "partial EXISTS read");
            var first = StreamSocket.Connections.Last();
            GoalEScript(GoalEIdleOpen() + "+ idling\r\n");
            Reply(ArrivalReply(50));
            await InboxLiveService.SuspendAsync();
            Assert(first.IsDisposed && first.TransferCount == 0, "Split response transferred to Windows");
            Equal("OK", SocketBrokerService.LastHandoffStatus, "Interrupted reader was not replaced");
            Equal(before + 1, ToastNotifier.Shown.Count, "Split EXISTS lost an arrival");
            await InboxLiveService.ResumeAsync();
            await WaitUntil(() => InboxLiveService.CurrentSession?.IsInIdle == true, "resumed listener");
            int connections = StreamSocket.Connections.Count;
            Windows.Networking.Connectivity.NetworkInformation.HasConnectionProfile = false;
            await InboxLiveService.SuspendAsync();
            Assert(GoalEBrokerRegistration() != null, "Network loss removed the socket task");
            Equal(connections, StreamSocket.Connections.Count, "Reconnected while offline");
            Windows.Networking.Connectivity.NetworkInformation.ResetForTests();
            GoalEScript(GoalEIdleOpen() + "+ idling\r\n");
            await InboxLiveService.RepairBackgroundConnectionAsync(TimeSpan.FromSeconds(2), CancellationToken.None);
            Equal("OK", SocketBrokerService.LastHandoffStatus, "Failed recovery after network change");
            Equal(1, SocketActivityInformation.AllSockets.Count, "Recovery did not leave exactly one listener");
        }
        finally { await GoalEResetAsync(); }
    }

    private static async Task TimerRepairCases()
    {
        await GoalEAccountAsync(Account.Address);
        bool original = MailUpdateSettings.Current.BackgroundChecksEnabled;
        try
        {
            MailUpdateSettings.Current.BackgroundChecksEnabled = true;
            MailUpdateSettings.Current.NotificationsEnabled = true;
            MailNotificationService.EnsureSubscribed();
            MailNotificationService.SetAppForeground(false);
            InboxLiveService.Options = new IdleLiveOptions { BackoffSeconds = new[] { 30 } };
            GoalEScript("* BYE server disconnected\r\n");
            await InboxLiveService.StartAsync();
            await WaitUntil(() => InboxLiveService.State == InboxLiveConnectionState.Backoff, "server disconnect");
            GoalEScript("");
            await InboxLiveService.SuspendAsync(budget: TimeSpan.FromMilliseconds(150));
            Equal("Timeout.Reconnecting.Greeting", SocketBrokerService.LastHandoffStatus,
                "A stalled reconnect must identify the failed stage");
            Equal(0, SocketActivityInformation.AllSockets.Count, "Transferred incomplete connection");
            SocketBrokerService.ResetForTests(true);
            int requests = BackgroundExecutionManager.RequestCount;
            GoalEScript(Open(1) + StatusLine(1, 50) + "* SEARCH\r\nA4 OK search\r\n");
            var reader = GoalEScript(GoalEIdleOpen() + "+ idling\r\n");
            var timer = new FakeBackgroundTask();
            await BackgroundSyncService.RunActivationAsync(timer, null);
            Assert(timer.Deferral.IsCompleted, "Repair left the timer deferral open");
            Equal("OK", SocketBrokerService.LastHandoffStatus, "Timer failed to restore IDLE");
            var id = SocketBrokerService.BrokeredSocketId;
            Assert(id != null && SocketActivityInformation.AllSockets.ContainsKey(id), "No repaired socket");
            Equal(requests, BackgroundExecutionManager.RequestCount, "Background repair requested permission");
            Reply(Open(1) + StatusLine(1, 50) + "* SEARCH\r\nA4 OK search\r\n");
            await BackgroundSyncService.RunActivationAsync(new FakeBackgroundTask(), null);
            Equal(1, SocketBrokerService.TransferCount, "Timer replaced a healthy listener");
            int before = ToastNotifier.Shown.Count;
            reader.Append("* 2 EXISTS\r\n");
            Reply(ArrivalReply(50));
            await SocketBrokerService.RunActivationAsync(new FakeBackgroundTask(), null,
                GoalEDetails(id, SocketActivityTriggerReason.SocketActivity));
            Equal(before + 1, ToastNotifier.Shown.Count, "Recovered listener missed arrival");
        }
        finally
        {
            MailUpdateSettings.Current.BackgroundChecksEnabled = original;
            await GoalEResetAsync();
        }
    }

    private static async Task OverlappingMailWakeCases()
    {
        await GoalEAccountAsync(Account.Address);
        var slow = new ScriptedStream("");
        try
        {
            MailNotificationService.EnsureSubscribed();
            MailNotificationService.SetAppForeground(false);
            MailUpdateSettings.Current.NotificationsEnabled = true;
            await SocketBrokerService.EnsureRegisteredAsync();
            var reader = new ScriptedStream("* 2 EXISTS\r\n");
            var socket = await GoalECreateBrokeredSocketAsync("overlap", reader, Account.Key);
            int before = ToastNotifier.Shown.Count;
            StreamSocket.ScriptedInputs.Enqueue(slow);
            Task first = SocketBrokerService.RunActivationAsync(new FakeBackgroundTask(), null,
                GoalEDetails("overlap", SocketActivityTriggerReason.SocketActivity));
            await WaitUntil(() => slow.ReadCallCount > 0, "delayed mail check");
            Assert(!first.IsCompleted && socket.IsOwnedByBroker && socket.TransferCount == 2,
                "Slow mail check retained the only listener");
            reader.Append("* 3 EXISTS\r\n");
            Reply(ArrivalReply(51));
            Task second = SocketBrokerService.RunActivationAsync(new FakeBackgroundTask(), null,
                GoalEDetails("overlap", SocketActivityTriggerReason.SocketActivity));
            await WaitUntil(() => socket.TransferCount == 3, "second wake during first sync");
            slow.Append(ArrivalReply(50));
            await Task.WhenAll(first, second);
            Equal(before + 2, ToastNotifier.Shown.Count, "Overlapping wakes lost or duplicated a toast");
            Equal(51L, SyncStateStore.Load(Account.Key).HighWaterUid, "Overlapping wake UID");
            Assert(socket.IsOwnedByBroker && !socket.IsDisposed, "Second wake lost the listener");
        }
        finally
        {
            slow.Dispose();
            await GoalEResetAsync();
        }
    }

    private static async Task InternetRecoveryCases()
    {
        await GoalEAccountAsync(Account.Address);
        bool original = MailUpdateSettings.Current.BackgroundChecksEnabled;
        try
        {
            MailUpdateSettings.Current.BackgroundChecksEnabled = true;
            MailUpdateSettings.Current.NotificationsEnabled = true;
            MailNotificationService.EnsureSubscribed();
            Windows.Networking.Connectivity.NetworkInformation.HasConnectionProfile = false;
            BackgroundTaskBuilder.RejectInternetTrigger = true;
            try
            {
                var timerStatus = await BackgroundSyncService.EnsureRegisteredAsync();
                Assert(timerStatus.IsRegistered && MailTaskCount() == 1,
                    "Unsupported internet trigger broke the independent periodic check");
            }
            finally { BackgroundTaskBuilder.RejectInternetTrigger = false; }
            await BackgroundSyncService.EnsureRegisteredAsync();
            await SocketBrokerService.EnsureRegisteredAsync();
            Assert(GoalEBrokerRegistration() != null, "Offline startup lost the socket task");
            var task = (BackgroundTaskRegistration)BackgroundTaskRegistration.AllTasks.Values
                .Single(t => t.Name == BackgroundSyncService.RecoveryTaskName);
            var trigger = task.Trigger as SystemTrigger;
            Assert(trigger != null && !trigger.OneShot && trigger.TriggerType == SystemTriggerType.InternetAvailable &&
                task.IsNetworkRequested, "Internet recovery needs a recurring network trigger");
            Windows.Networking.Connectivity.NetworkInformation.ResetForTests();
            var timer = BackgroundSyncService.LastTimerCheckUtc;
            int access = BackgroundExecutionManager.RequestCount;
            int before = ToastNotifier.Shown.Count;
            GoalEScript(ArrivalReply(50));
            GoalEScript(GoalEIdleOpen() + "+ idling\r\n");
            var recovery = new FakeBackgroundTask { Task = task };
            await BackgroundSyncService.RunActivationAsync(recovery, null);
            Equal(1, recovery.Deferral.CompleteCount, "Recovery deferral");
            Equal(timer, BackgroundSyncService.LastTimerCheckUtc, "Recovery masqueraded as a periodic check");
            Assert(BackgroundSyncService.LastRecoveryCheckUtc.HasValue, "Recovery timestamp missing");
            Equal(access, BackgroundExecutionManager.RequestCount, "Recovery requested permission in background");
            Equal(before + 1, ToastNotifier.Shown.Count, "Internet recovery missed the arrival");
            Equal(1, SocketActivityInformation.AllSockets.Count, "Internet recovery did not restore the listener");
            MailUpdateSettings.Current.BackgroundChecksEnabled = false;
            await BackgroundSyncService.EnsureRegisteredAsync();
            Assert(task.IsUnregistered && MailTaskCount() == 0, "Disabled checks left a recovery trigger");
            int connections = StreamSocket.Connections.Count;
            await BackgroundSyncService.RunActivationAsync(new FakeBackgroundTask { Task = task }, null);
            Equal(connections, StreamSocket.Connections.Count, "Obsolete recovery bypassed preferences");
        }
        finally
        {
            MailUpdateSettings.Current.BackgroundChecksEnabled = original;
            await GoalEResetAsync();
        }
    }

    private static async Task EarlyAccountDeliveryCases()
    {
        await GoalEAccountAsync(Account.Address, "other@example.com");
        try
        {
            MailUpdateSettings.Current.NotificationsEnabled = true;
            MailNotificationService.EnsureSubscribed();
            int before = ToastNotifier.Shown.Count;
            int atSecondLogin = -1;
            int connected = 0;
            StreamSocket.ConnectedAsync = socket =>
            {
                if (++connected == 2) atSecondLogin = ToastNotifier.Shown.Count;
                return Task.CompletedTask;
            };
            Reply(ArrivalReply(50));
            Reply("* BYE server busy\r\n");
            var run = await MailSyncService.RequestAsync(MailSyncTrigger.Background, CancellationToken.None);
            Equal(2, run.Results.Count, "Missing account results");
            Equal(before + 1, atSecondLogin, "A later login delayed the first account's toast");
            Equal(atSecondLogin, ToastNotifier.Shown.Count, "Pass completion duplicated a toast");
            Equal(0L, SyncStateStore.Load(Account.Key).NotificationRetryUid, "Early delivery not committed");
        }
        finally { await GoalEResetAsync(); }
    }

    private static async Task TemporaryLoginCases()
    {
        await GoalEAccountAsync(Account.Address);
        try
        {
            const string busy = "* OK ready\r\nA1 NO [UNAVAILABLE] Too many simultaneous connections\r\n";
            Reply(busy);
            var run = await MailSyncService.RequestAsync(MailSyncTrigger.Background, CancellationToken.None);
            Assert(run.ResultFor(Account.Key)?.IsRecoverable == true && AuthService.IsAuthenticated,
                "A temporary server refusal removed the saved account");
            Reply(busy);
            using (var idle = new GmailIdleSession(AuthService.Current, CancellationToken.None))
                await Throws<IOException>(() => idle.ConnectAsync());
            Reply(ArrivalReply(50));
            MailNotificationService.EnsureSubscribed();
            int before = ToastNotifier.Shown.Count;
            await MailSyncService.RequestAsync(MailSyncTrigger.Background, CancellationToken.None);
            Equal(before + 1, ToastNotifier.Shown.Count, "Throttling erased the mailbox baseline");
        }
        finally { await GoalEResetAsync(); }
    }

    private static async Task ForegroundInterruptionCases()
    {
        await GoalEAccountAsync(Account.Address);
        try
        {
            MailUpdateSettings.Current.NotificationsEnabled = true;
            MailNotificationService.ResetForTests();
            Reply(ArrivalReply(50));
            await MailSyncService.RequestAsync(MailSyncTrigger.Foreground, CancellationToken.None);
            Equal(50L, SyncStateStore.Load(Account.Key).NotificationRetryUid, "Suspension lost a foreground arrival");
            MailNotificationService.EnsureSubscribed();
            int before = ToastNotifier.Shown.Count;
            Reply(ArrivalReply(50));
            await MailSyncService.RequestAsync(MailSyncTrigger.Background, CancellationToken.None);
            Equal(before + 1, ToastNotifier.Shown.Count, "Background could not replay a foreground toast");
            Equal(0L, SyncStateStore.Load(Account.Key).NotificationRetryUid, "Replay not acknowledged");
            Equal("abc", MailNotificationService.LimitText("abc\U0001F600", 4), "Toast cut a surrogate pair");
            Equal("a b c", MailNotificationService.LimitText("a\0b\ud800c", 30), "Malformed header reached XML");
        }
        finally { await GoalEResetAsync(); }
    }

    private static async Task EarlyWakeCases()
    {
        await GoalEAccountAsync(Account.Address);
        try
        {
            MailNotificationService.EnsureSubscribed();
            MailUpdateSettings.Current.NotificationsEnabled = true;
            await SocketBrokerService.EnsureRegisteredAsync();
            var reader = new ScriptedStream("* 2 EXISTS\r\n");
            var socket = await GoalECreateBrokeredSocketAsync("early", reader, Account.Key);
            int before = ToastNotifier.Shown.Count;
            Reply(Open(1) + StatusLine(1, 50) + "* SEARCH\r\nA4 OK search\r\n");
            await SocketBrokerService.RunActivationAsync(new FakeBackgroundTask(), null,
                GoalEDetails("early", SocketActivityTriggerReason.SocketActivity));
            Equal(before, ToastNotifier.Shown.Count, "Empty wake invented an arrival");
            Equal(TimeSpan.FromMinutes(1), socket.LastTransferKeepAlive, "Empty wake had no follow-up");
            reader.Append("A4 OK idle done\r\n+ idling\r\n");
            Reply(ArrivalReply(50));
            await SocketBrokerService.RunActivationAsync(new FakeBackgroundTask(), null,
                GoalEDetails("early", SocketActivityTriggerReason.KeepAliveTimerExpired));
            Equal(before + 1, ToastNotifier.Shown.Count, "EXISTS followed by empty SEARCH lost a message");
            Equal(InboxLiveService.Options.BrokerKeepAlive, socket.LastTransferKeepAlive, "Unbounded short retry");
            reader.Append("A5 OK idle done\r\n+ idling\r\n* 3 EXISTS\r\n");
            Reply(ArrivalReply(51));
            await SocketBrokerService.RunActivationAsync(new FakeBackgroundTask(), null,
                GoalEDetails("early", SocketActivityTriggerReason.KeepAliveTimerExpired));
            Equal(before + 2, ToastNotifier.Shown.Count, "Buffered EXISTS after the IDLE prompt was lost");
            Assert(socket.IsOwnedByBroker && !socket.IsDisposed, "Buffered EXISTS killed the listener");
        }
        finally { await GoalEResetAsync(); }
    }

    private static async Task BrokerDeadlineCases()
    {
        await GoalEAccountAsync(Account.Address);
        try
        {
            var now = DateTime.UtcNow;
            InboxLiveService.Options = new IdleLiveOptions
            {
                BrokerRenewTimeout = TimeSpan.FromMilliseconds(100),
                ActivationTimeout = TimeSpan.FromSeconds(3),
                UtcNow = () => now
            };
            MailNotificationService.EnsureSubscribed();
            MailUpdateSettings.Current.NotificationsEnabled = true;
            await SocketBrokerService.EnsureRegisteredAsync();
            var reader = new ScriptedStream("A4 OK idle done\r\n+ idling\r\n");
            var stale = await GoalECreateBrokeredSocketAsync("silent", reader, Account.Key);
            int before = ToastNotifier.Shown.Count;
            now = now.Add(InboxLiveService.Options.BrokerKeepAlive).AddSeconds(1);
            Reply(ArrivalReply(50));
            await SocketBrokerService.RunActivationAsync(new FakeBackgroundTask(), null,
                GoalEDetails("silent", SocketActivityTriggerReason.KeepAliveTimerExpired));
            Equal(before + 1, ToastNotifier.Shown.Count, "Silent IDLE was never checked");
            // No reply to DONE on the next renewal. A replacement must fit
            // inside the same activation and preserve an immediate EXISTS.
            GoalEScript(GoalEIdleOpen() + "+ idling\r\n* 3 EXISTS\r\n");
            Reply(ArrivalReply(51));
            var activation = new FakeBackgroundTask();
            await SocketBrokerService.RunActivationAsync(activation, null,
                GoalEDetails("silent", SocketActivityTriggerReason.KeepAliveTimerExpired));
            Assert(stale.IsDisposed && activation.Deferral.IsCompleted, "Dead listener survived its renewal");
            Equal(SocketBrokerActivationOutcome.Reconnected, SocketBrokerService.LastActivationOutcome,
                "A stalled renewal consumed the entire wake deadline");
            Equal(1, SocketActivityInformation.AllSockets.Count, "No replacement after a stalled renewal");
            Equal(before + 2, ToastNotifier.Shown.Count, "Replacement missed buffered arrival");
        }
        finally { await GoalEResetAsync(); }
    }

    private static async Task FastWakeRetryCases()
    {
        await GoalEAccountAsync(Account.Address);
        try
        {
            MailNotificationService.EnsureSubscribed();
            MailUpdateSettings.Current.NotificationsEnabled = true;
            await SocketBrokerService.EnsureRegisteredAsync();
            var reader = new ScriptedStream("* 2 EXISTS\r\n");
            var socket = await GoalECreateBrokeredSocketAsync("fast", reader, Account.Key);
            int before = ToastNotifier.Shown.Count;
            int opened = StreamSocket.Connections.Count;
            Reply("* BYE server busy\r\n");
            Reply(ArrivalReply(50));
            var activation = new FakeBackgroundTask();
            await SocketBrokerService.RunActivationAsync(activation, null,
                GoalEDetails("fast", SocketActivityTriggerReason.SocketActivity));
            Equal(opened + 2, StreamSocket.Connections.Count, "Expected one bounded retry");
            Equal(before + 1, ToastNotifier.Shown.Count, "Transient failure needed another mail arrival");
            Equal(1, activation.Deferral.CompleteCount, "Retry deferral lifetime");
            Assert(socket.IsOwnedByBroker, "A retry displaced the listener");
            // A short-lived offline profile must not orphan a working socket.
            Windows.Networking.Connectivity.NetworkInformation.HasConnectionProfile = false;
            reader.Append("* OK Still here\r\n");
            await SocketBrokerService.RunActivationAsync(new FakeBackgroundTask(), null,
                GoalEDetails("fast", SocketActivityTriggerReason.SocketActivity));
            Assert(socket.IsOwnedByBroker && !socket.IsDisposed, "Offline profile threw away a live connection");
        }
        finally { await GoalEResetAsync(); }
    }

    private static async Task WakeRetryCases()
    {
        await GoalEAccountAsync(Account.Address);
        try
        {
            var now = DateTime.UtcNow;
            InboxLiveService.Options = new IdleLiveOptions { UtcNow = () => now, BrokerKeepAlive = TimeSpan.FromMinutes(25) };
            MailNotificationService.EnsureSubscribed();
            MailNotificationService.SetAppForeground(false);
            MailUpdateSettings.Current.NotificationsEnabled = true;
            await SocketBrokerService.EnsureRegisteredAsync();
            var reader = new ScriptedStream("* 2 EXISTS\r\n");
            var socket = await GoalECreateBrokeredSocketAsync("retry", reader, Account.Key);
            int before = ToastNotifier.Shown.Count;
            Reply("* BYE temporarily unavailable\r\n");
            Reply("* BYE still unavailable\r\n");
            await SocketBrokerService.RunActivationAsync(new FakeBackgroundTask(), null,
                GoalEDetails("retry", SocketActivityTriggerReason.SocketActivity));
            Equal(SocketBrokerActivationOutcome.SyncFailed, SocketBrokerService.LastActivationOutcome,
                "A failed mail fetch was reported as processed");
            Equal(TimeSpan.FromMinutes(1), socket.LastTransferKeepAlive, "Missing early retry");
            now = now.AddMinutes(1);
            reader.Append("A4 OK IDLE terminated\r\n+ idling\r\n");
            Reply(ArrivalReply(50));
            await SocketBrokerService.RunActivationAsync(new FakeBackgroundTask(), null,
                GoalEDetails("retry", SocketActivityTriggerReason.KeepAliveTimerExpired));
            Equal(before + 1, ToastNotifier.Shown.Count, "Retry missed a message without another EXISTS");
            Equal(TimeSpan.FromMinutes(25), socket.LastTransferKeepAlive, "Retry caused a short wake loop");
            for (int i = 1; i <= 2; i++)
            {
                now = now.AddMinutes(10);
                reader.Append("* OK Still here\r\n");
                await SocketBrokerService.RunActivationAsync(new FakeBackgroundTask(), null,
                    GoalEDetails("retry", SocketActivityTriggerReason.SocketActivity));
                Equal(TimeSpan.FromMinutes(25 - 10 * i), socket.LastTransferKeepAlive,
                    "Unrelated traffic postponed IDLE renewal");
            }
        }
        finally { await GoalEResetAsync(); }
    }

    private static async Task GoalEBrokerSuspendResumeCases()
    {
        await GoalEAccountAsync(Account.Address);
        InboxLiveService.Options = new IdleLiveOptions
        {
            ReIdleInterval = TimeSpan.FromMinutes(10),
            DebounceInterval = TimeSpan.FromMinutes(5),
            StableConnectionDuration = TimeSpan.Zero,
            BrokerKeepAlive = TimeSpan.FromMinutes(25),
            SuspensionTimeout = TimeSpan.FromSeconds(2),
            PendingTrafficSyncTimeout = TimeSpan.FromSeconds(2)
        };
        int backgroundSyncs = 0;
        MailSyncTrigger lastTrigger = MailSyncTrigger.Foreground;
        EventHandler<MailSyncCompletedEventArgs> handler = (sender, args) =>
        {
            backgroundSyncs++;
            lastTrigger = args.Run.Trigger;
        };
        MailSyncService.SyncCompleted += handler;
        try
        {
            var script = GoalEScript(GoalEIdleOpen());
            script.Append("+ idling\r\n");
            await InboxLiveService.StartAsync();
            await GoalEWaitForIdle();
            var socket = StreamSocket.Connections.Last();
            Assert(socket.OwnershipEnabled &&
                socket.OwnershipAction == SocketActivityConnectedStandbyAction.Wake,
                "Foreground socket did not enable broker ownership before connecting");

            // A freshly entered IDLE must transfer even if Gmail sends no
            // further bytes before the suspension deadline.
            await InboxLiveService.SuspendAsync();
            Assert(!GoalEWritten(socket).Contains("\r\nDONE"), "Fresh suspension waited for a server reply");
            Equal(1, socket.TransferCount, "Suspension transfer count");
            Assert(SocketBrokerService.LastTransferUtc.HasValue, "Missing handoff timestamp");
            Assert(socket.IsOwnedByBroker && !socket.IsDisposed,
                "Suspended socket is not owned by the broker");
            Equal(1, socket.CancelIOCount, "Minimize must cancel socket I/O exactly once");
            Assert(!socket.TransferredWithoutCancel, "Transfer happened without CancelIOAsync");
            Equal(InboxLiveService.Options.BrokerKeepAlive, socket.LastTransferKeepAlive,
                "Broker keepalive must match the re-IDLE interval");
            Equal(Account.Key, SocketBrokerService.ReadContext(socket.LastTransferContext),
                "Broker context must be the account key");
            Assert(!SocketBrokerService.ReadContext(socket.LastTransferContext).Contains(Account.Password),
                "Broker context leaked the password");
            Equal(1, SocketBrokerService.TransferCount, "Broker transfer diagnostics");
            Equal(0, backgroundSyncs, "A suspension without pending traffic must not sync");

            int accesses = socket.PostTransferAccesses;
            await Task.Delay(100);
            Equal(accesses, socket.PostTransferAccesses,
                "Socket was accessed after ownership transfer");

            int connections = StreamSocket.Connections.Count;
            await InboxLiveService.ResumeAsync();
            await GoalEWaitForIdle();
            Equal("A4", InboxLiveService.CurrentSession.IdleTag,
                "Fresh IDLE tag and sequence survived transfer/reclaim");
            Equal(connections, StreamSocket.Connections.Count,
                "Resume reconnected instead of reclaiming the brokered socket");
            Assert(SocketBrokerService.ReclaimCount >= 1, "Brokered socket was not reclaimed");
            Assert(!socket.IsDisposed && !socket.IsOwnedByBroker,
                "Reclaimed socket state is invalid");
            Equal(1, socket.OwnershipActions.Count,
                "A reclaimed socket must not enable transfer ownership again");

            script.Append("* 4 EXISTS\r\n");
            await WaitUntil(() => InboxLiveService.CurrentSession != null &&
                InboxLiveService.CurrentSession.ActivityCount >= 1, "pending IDLE activity");
            Reply(Open(1) + StatusLine(1, 51));
            // No Gmail renewal replies are available when minimizing again.
            await InboxLiveService.SuspendAsync(early: true);
            Assert(!GoalEWritten(socket).Contains("\r\nDONE"), "Restored socket waited for Gmail on minimize");
            Equal(TimeSpan.FromMinutes(1), socket.LastTransferKeepAlive, "Unknown IDLE age needs early renewal");
            Equal(2, socket.CancelIOCount, "Second handoff cancelled I/O more than once");
            await WaitUntil(() => backgroundSyncs >= 1, "pending traffic sync before transfer");
            Equal(MailSyncTrigger.Background, lastTrigger,
                "Pending suspension traffic must use the background gate");
            Equal(2, socket.TransferCount, "Second suspension transfer count");
            Assert(socket.IsOwnedByBroker, "Second suspension did not transfer ownership");
        }
        finally
        {
            MailSyncService.SyncCompleted -= handler;
            await GoalEResetAsync();
        }
    }

    private static async Task GoalEBrokerActivationCases()
    {
        await GoalEAccountAsync(Account.Address);
        int syncs = 0;
        MailSyncTrigger lastTrigger = MailSyncTrigger.Foreground;
        EventHandler<MailSyncCompletedEventArgs> handler = (sender, args) =>
        {
            syncs++;
            lastTrigger = args.Run.Trigger;
        };
        MailSyncService.SyncCompleted += handler;
        try
        {
            await SocketBrokerService.EnsureRegisteredAsync();
            var script = new ScriptedStream("* 1 EXISTS\r\n");
            var socket = await GoalECreateBrokeredSocketAsync("act-1", script, Account.Key);
            Reply(ArrivalReply(50));
            var activation = new FakeBackgroundTask();
            var wake = GoalEDetails("act-1", SocketActivityTriggerReason.SocketActivity);
            SocketActivityInformation.RemoveSocket(socket);
            await SocketBrokerService.RunActivationAsync(activation, activation.GetDeferral(), wake);
            Assert(activation.Deferral.IsCompleted, "SocketActivity deferral was not completed");
            Assert(SocketBrokerService.LastActivityUtc.HasValue, "Missing network wake timestamp");
            Equal(SocketBrokerActivationOutcome.Processed, SocketBrokerService.LastActivationOutcome,
                "SocketActivity outcome");
            Equal(1, syncs, "SocketActivity must use the shared sync gate once");
            Equal(MailSyncTrigger.Background, lastTrigger, "Socket activity uses the background trigger");
            Equal(2, socket.TransferCount, "SocketActivity did not return the socket to the broker");
            Assert(socket.CancelIOCount >= 2, "SocketActivity return did not cancel pending IO");
            Assert(!socket.IsDisposed && SocketActivityInformation.AllSockets.ContainsKey("act-1"),
                "SocketActivity did not replace the brokered socket");

            script.Append("A4 OK IDLE terminated\r\n+ idling\r\n");
            var keepAlive = new FakeBackgroundTask();
            await SocketBrokerService.RunActivationAsync(keepAlive, null,
                GoalEDetails("act-1", SocketActivityTriggerReason.KeepAliveTimerExpired));
            Assert(keepAlive.Deferral.IsCompleted, "KeepAlive deferral was not completed");
            Equal(SocketBrokerActivationOutcome.KeepAliveRenewed,
                SocketBrokerService.LastActivationOutcome, "KeepAlive outcome");
            Equal(3, socket.TransferCount, "KeepAlive did not return the socket");
            Equal(1, syncs, "KeepAlive without activity must not sync");

            // The second renewal must match A5 (never a loose A\\d+ fallback)
            // and continue with A6, preserving unique tags across every return.
            script.Append("A5 OK IDLE terminated\r\n+ idling\r\n");
            var secondKeepAlive = new FakeBackgroundTask();
            await SocketBrokerService.RunActivationAsync(secondKeepAlive, null,
                GoalEDetails("act-1", SocketActivityTriggerReason.KeepAliveTimerExpired));
            Equal(SocketBrokerActivationOutcome.KeepAliveRenewed,
                SocketBrokerService.LastActivationOutcome, "Second exact-tag KeepAlive outcome");
            Assert(GoalEWritten(socket).Contains("A5 IDLE") && GoalEWritten(socket).Contains("A6 IDLE"),
                "Broker transfer did not continue unique IDLE numbering");
            Equal(4, socket.TransferCount, "Second exact-tag KeepAlive did not return");

            var info = SocketActivityInformation.AllSockets["act-1"];
            MailNotificationService.EnsureSubscribed();
            MailNotificationService.SetAppForeground(false);
            MailUpdateSettings.Current.NotificationsEnabled = true;
            int toastCount = ToastNotifier.Shown.Count;
            var reconnect = GoalEScript(GoalEIdleOpen().Replace("A3 OK selected", "* OK [UIDNEXT 52]\r\nA3 OK selected"));
            reconnect.Append("+ idling\r\n");
            Reply(Open(1) + StatusLine(1, 52) + "* SEARCH 51\r\nA4 OK search\r\n" +
                HeaderFetch(SyncHeader("Sender", "Arrived while disconnected"), 51) + "A5 OK fetch\r\n");
            var closed = new FakeBackgroundTask();
            await SocketBrokerService.RunActivationAsync(closed, null,
                new SocketActivityTriggerDetails(SocketActivityTriggerReason.SocketClosed, info));
            Assert(closed.Deferral.IsCompleted, "SocketClosed deferral was not completed");
            Equal(SocketBrokerActivationOutcome.Reconnected, SocketBrokerService.LastActivationOutcome,
                "SocketClosed outcome");
            Assert(socket.IsDisposed, "Closed socket was not discarded");
            Equal(51L, SyncStateStore.Load(Account.Key).HighWaterUid, "Background reconnect missed arrival");
            Equal(toastCount + 1, ToastNotifier.Shown.Count, "Reconnect missed background toast");
            Assert(!ToastNotifier.Shown.Last().SuppressPopup, "Background toast was silent");
            var replacement = StreamSocket.Connections.Last(c => c.TransferCount == 1 && !c.IsDisposed);
            Assert(!ReferenceEquals(socket, replacement) && replacement.TransferCount == 1 &&
                replacement.OwnershipEnabled, "Bounded reconnect did not transfer a new socket");
            Equal(1, SocketActivityInformation.AllSockets.Count, "Reconnect did not replace the broker socket");

            var replacementId = SocketBrokerService.BrokeredSocketId;
            await SocketBrokerService.RunActivationAsync(new FakeBackgroundTask(), null, wake);
            Assert(!replacement.IsDisposed && SocketActivityInformation.AllSockets.ContainsKey(replacementId) &&
                SocketBrokerService.BrokeredSocketId == replacementId,
                "Delayed wake destroyed the replacement socket");

            var staleScript = new ScriptedStream("* 1 EXISTS\r\n");
            var stale = await GoalECreateBrokeredSocketAsync("stale-act", staleScript,
                "old@example.com");
            int connections = StreamSocket.Connections.Count;
            var staleActivation = new FakeBackgroundTask();
            await SocketBrokerService.RunActivationAsync(staleActivation, null,
                GoalEDetails("stale-act", SocketActivityTriggerReason.SocketActivity));
            Equal(SocketBrokerActivationOutcome.StaleDiscarded,
                SocketBrokerService.LastActivationOutcome, "Stale activation outcome");
            Assert(stale.IsDisposed, "Stale account socket was not closed");
            Equal(connections, StreamSocket.Connections.Count,
                "Stale activation started a new network connection");
            Assert(staleActivation.Deferral.IsCompleted, "Stale deferral was not completed");

            var ignored = new FakeBackgroundTask();
            await SocketBrokerService.RunActivationAsync(ignored, null,
                new SocketActivityTriggerDetails(SocketActivityTriggerReason.ConnectionAccepted, null));
            Equal(SocketBrokerActivationOutcome.Ignored, SocketBrokerService.LastActivationOutcome,
                "ConnectionAccepted must be ignored");

            var cancelScript = new ScriptedStream("");
            var cancelSocket = await GoalECreateBrokeredSocketAsync("cancel-act", cancelScript,
                Account.Key);
            var cancelInstance = new FakeBackgroundTask();
            Task cancelTask = SocketBrokerService.RunActivationAsync(cancelInstance, null,
                GoalEDetails("cancel-act", SocketActivityTriggerReason.SocketActivity));
            await Task.Delay(50);
            cancelInstance.RaiseCanceled();
            await cancelTask;
            Equal(SocketBrokerActivationOutcome.Cancelled, SocketBrokerService.LastActivationOutcome,
                "Cancelled activation outcome");
            Assert(cancelInstance.Deferral.IsCompleted, "Cancelled deferral was not completed");
            Assert(cancelSocket.IsDisposed, "Cancelled activation left the socket open");

            StreamSocket.Replies.Clear();
            var closedScript = new ScriptedStream("");
            var closedSocket = await GoalECreateBrokeredSocketAsync("fail-act", closedScript,
                Account.Key);
            int beforeFailure = StreamSocket.Connections.Count;
            var failed = new FakeBackgroundTask();
            await SocketBrokerService.RunActivationAsync(failed, null,
                GoalEDetails("fail-act", SocketActivityTriggerReason.SocketClosed));
            Equal(SocketBrokerActivationOutcome.ReconnectFailed,
                SocketBrokerService.LastActivationOutcome, "Failed reconnect outcome");
            Equal(beforeFailure, StreamSocket.Connections.Count,
                "Failed reconnect retried more than once or connected");
            Assert(closedSocket.IsDisposed, "Failed reconnect left the old socket open");
        }
        finally
        {
            MailSyncService.SyncCompleted -= handler;
            await GoalEResetAsync();
        }
    }

    private static async Task GoalEBrokerHandbackCases()
    {
        await GoalEAccountAsync(Account.Address);
        InboxLiveService.Options = new IdleLiveOptions
        {
            ReIdleInterval = TimeSpan.FromMinutes(10),
            DebounceInterval = TimeSpan.FromMilliseconds(50),
            StableConnectionDuration = TimeSpan.Zero
        };
        try
        {
            await SocketBrokerService.EnsureRegisteredAsync();
            var live = GoalEScript(GoalEIdleOpen());
            live.Append("+ idling\r\n");
            await InboxLiveService.StartAsync();
            await GoalEWaitForIdle();
            var old = InboxLiveService.CurrentSession;

            var wakeScript = new ScriptedStream("* 1 EXISTS\r\n");
            var wake = await GoalECreateBrokeredSocketAsync("handback", wakeScript, Account.Key);
            Reply(ArrivalReply(50));
            int connections = StreamSocket.Connections.Count;
            var instance = new FakeBackgroundTask();
            await SocketBrokerService.RunActivationAsync(instance, null,
                GoalEDetails("handback", SocketActivityTriggerReason.SocketActivity));
            Equal(SocketBrokerActivationOutcome.HandedBack,
                SocketBrokerService.LastActivationOutcome, "Foreground handback outcome");
            Equal(1, InboxLiveService.HandBackCount, "Foreground handback count");
            await WaitUntil(() => InboxLiveService.CurrentSession != null &&
                InboxLiveService.CurrentSession.IsInIdle, "handed-back live session");
            Equal(connections + 1, StreamSocket.Connections.Count,
                "Foreground handback reconnected instead of reusing the socket; "
                + "only the one shared background sync connection is allowed");
            Assert(!wake.IsDisposed && !wake.IsOwnedByBroker,
                "Handed-back socket was closed or left brokered");
            Assert(!ReferenceEquals(old, InboxLiveService.CurrentSession),
                "Handback did not replace the old foreground session");
            Equal(1, InboxLiveService.CurrentSession.Account.Key == Account.Key ? 1 : 0,
                "Handed-back session account");
        }
        finally { await GoalEResetAsync(); }
    }

    private static async Task GoalEDisableSignOutBrokerCases()
    {
        await GoalEAccountAsync("suspended-a@example.com", "suspended-b@example.com");
        InboxLiveService.Initialize();
        var settings = MailUpdateSettings.Current;
        bool background = settings.BackgroundChecksEnabled;
        try
        {
            settings.BackgroundChecksEnabled = true;
            await BackgroundSyncService.EnsureRegisteredAsync();
            await SocketBrokerService.EnsureRegisteredAsync();
            var disableSocket = await GoalECreateBrokeredSocketAsync("disable-socket",
                new ScriptedStream(""), AuthService.Current.Key);
            settings.LiveConnectionEnabled = false;
            Assert(!SocketBrokerService.IsRegistered, "Disabling live connection kept the broker");
            Assert(disableSocket.IsDisposed, "Disabling live connection left a brokered socket");
            Assert(BackgroundTaskRegistration.AllTasks.Values.Any(registration =>
                registration.Name == BackgroundSyncService.TaskName), "Disabling the broker removed the TimeTrigger");
            settings.LiveConnectionEnabled = true;

            await SocketBrokerService.EnsureRegisteredAsync();
            var signOutSocket = await GoalECreateBrokeredSocketAsync("signout-socket",
                new ScriptedStream(""), AuthService.Current.Key);
            await AuthService.SignOutAsync();
            Assert(!SocketBrokerService.IsRegistered, "Sign-out kept the socket broker");
            Assert(signOutSocket.IsDisposed, "Sign-out left a brokered socket");
            Assert(BackgroundTaskRegistration.AllTasks.Values.Any(registration =>
                registration.Name == BackgroundSyncService.TaskName), "Sign-out removed the TimeTrigger");

            await GoalEAccountAsync("suspended-a@example.com", "suspended-b@example.com");
            await BackgroundSyncService.EnsureRegisteredAsync();
            InboxLiveService.Options = new IdleLiveOptions
            {
                ReIdleInterval = TimeSpan.FromMinutes(10),
                DebounceInterval = TimeSpan.FromMilliseconds(50),
                StableConnectionDuration = TimeSpan.Zero
            };
            var first = GoalEScript(GoalEIdleOpen());
            first.Append("+ idling\r\n");
            await InboxLiveService.StartAsync();
            await GoalEWaitForIdle();
            await InboxLiveService.SuspendAsync();
            var oldSocket = StreamSocket.Connections.Last();
            Assert(oldSocket.IsOwnedByBroker, "Suspended account socket was not brokered");

            var second = GoalEScript(GoalEIdleOpen());
            second.Append("+ idling\r\n");
            await AuthService.SwitchAccountAsync("suspended-b@example.com");
            Assert(InboxLiveService.CurrentAccountKey == null,
                "Suspended account switch did not invalidate the old account");
            Assert(!SocketBrokerService.IsRegistered,
                "Suspended account switch kept the old broker binding");
            Assert(oldSocket.IsDisposed,
                "Suspended account switch left the old brokered socket open");

            await InboxLiveService.ResumeAsync();
            string key = AccountStore.NormalizeKey("suspended-b@example.com");
            await WaitUntil(() => InboxLiveService.CurrentAccountKey == key &&
                InboxLiveService.State == InboxLiveConnectionState.Idle &&
                InboxLiveService.CurrentSession != null, "resumed switched account");
            Assert(BackgroundTaskRegistration.AllTasks.Values.Any(registration =>
                registration.Name == BackgroundSyncService.TaskName),
                "Suspended account switch removed the TimeTrigger");
        }
        finally
        {
            settings.BackgroundChecksEnabled = background;
            await GoalEResetAsync();
        }
    }

    private static async Task BrokerEnvironmentDowngradeCases()
    {
        await GoalEAccountAsync(Account.Address);
        var settings = MailUpdateSettings.Current;
        bool background = settings.BackgroundChecksEnabled;
        int statusEvents = 0;
        EventHandler<SocketBrokerStatusChangedEventArgs> onStatus = (sender, args) =>
        {
            statusEvents++;
            Equal(args.UsesFallback, !args.IsAvailable, "Single broker availability/fallback status");
        };
        SocketBrokerService.StatusChanged += onStatus;
        var raised = new List<string>();
        PropertyChangedEventHandler onLocalized = (sender, args) => raised.Add(args.PropertyName);
        try
        {
            settings.BackgroundChecksEnabled = true;
            await BackgroundSyncService.EnsureRegisteredAsync();
            SocketActivityTrigger.WakeFromLowPowerDefault = false;
            int requests = BackgroundExecutionManager.RequestCount;
            var awakeOnly = await SocketBrokerService.EnsureRegisteredAsync();
            Equal(SocketBrokerRegistrationStatus.Registered, awakeOnly, "Awake-only socket registration");
            Assert(GoalEBrokerRegistration() != null && !SocketBrokerService.WakeFromLowPowerSupported,
                "No-wake device lost its awake socket broker");
            using (var probe = new StreamSocket())
            {
                Assert(SocketBrokerService.TryEnableTransferOwnership(probe), "DoNotWake ownership failed");
                Equal(SocketActivityConnectedStandbyAction.DoNotWake, probe.OwnershipAction, "Wrong standby action");
            }
            Assert(BackgroundTaskRegistration.AllTasks.Values.Any(r => r.Name == BackgroundSyncService.TaskName),
                "Awake-only mode removed the timer");

            AppStrings.Current.SetLanguage("en");
            Assert(AppStrings.Current.MailUpdatesBrokerFallback.Contains("fallback"),
                "English broker fallback line");
            AppStrings.Current.PropertyChanged += onLocalized;
            AppStrings.Current.SetLanguage("ru");
            Assert(AppStrings.Current.MailUpdatesBrokerFallback.Contains("резерв") &&
                !string.IsNullOrEmpty(AppStrings.Current.MailUpdatesBrokerAvailable),
                "Russian broker availability/fallback lines");
            Assert(raised.Contains(nameof(AppStrings.MailUpdatesBrokerAvailable)) &&
                raised.Contains(nameof(AppStrings.MailUpdatesBrokerFallback)),
                "RaiseAll omitted broker status strings");
            AppStrings.Current.PropertyChanged -= onLocalized;
            AppStrings.Current.SetLanguage("en");

            SocketActivityTrigger.WakeFromLowPowerDefault = true;
            var retry = await SocketBrokerService.EnsureRegisteredAsync(force: true);
            Equal(SocketBrokerRegistrationStatus.Registered, retry, "Explicit retry did not clear latch");

            Windows.System.Power.PowerManager.EnergySaverStatus = Windows.System.Power.EnergySaverStatus.On;
            var taskId = SocketBrokerService.TaskId;
            var battery = await SocketBrokerService.EnsureRegisteredAsync();
            Equal(SocketBrokerRegistrationStatus.AlreadyRegistered, battery, "Battery saver lost registration");
            Assert(!SocketBrokerService.CanConnectNow(), "Battery saver allowed a new background connection");
            Windows.System.Power.PowerManager.EnergySaverStatus = Windows.System.Power.EnergySaverStatus.Off;
            Windows.Networking.Connectivity.NetworkInformation.ConnectivityLevel =
                Windows.Networking.Connectivity.NetworkConnectivityLevel.None;
            await SocketBrokerService.EnsureRegisteredAsync();
            Assert(!SocketBrokerService.CanConnectNow(), "Started a new connection offline");
            Windows.Networking.Connectivity.NetworkInformation.HasConnectionProfile = false;
            await SocketBrokerService.EnsureRegisteredAsync();
            Assert(!SocketBrokerService.CanConnectNow(), "Missing network profile ignored");
            Equal(taskId, GoalEBrokerRegistration().TaskId, "Temporary outage removed the broker");
            Assert(MailTaskCount() == 1, "Temporary outage removed the timer");
            Windows.Networking.Connectivity.NetworkInformation.ResetForTests();
            var recovered = await SocketBrokerService.EnsureRegisteredAsync();
            Equal(SocketBrokerRegistrationStatus.AlreadyRegistered, recovered, "Recovery recreated the socket task");
            Assert(SocketBrokerService.CanRepairConnection(), "Restored network did not allow background repair");
            Assert(statusEvents >= 6, "Broker availability changes were not published");

            string xaml = File.ReadAllText(Path.Combine(Root(), "src/UwpApp/Views/SettingsPage.xaml"));
            Equal(1, Regex.Matches(xaml, "x:Name=\"MailUpdatesBrokerStatusText\"").Count,
                "Settings must define one diagnostic readout");
            var page = File.ReadAllText(Path.Combine(Root(), "src/UwpApp/Views/SettingsPage.xaml.cs"));
            var refresh = MethodBody(page, "private void RefreshBrokerStatus(");
            Assert(refresh.Contains("strings.LastSocketTransfer") && refresh.Contains("strings.LastSocketActivity") &&
                refresh.Contains("strings.SocketHandoffStatus") && refresh.Contains("strings.SocketNever") &&
                !refresh.Contains("if (handoff.HasValue)") && !refresh.Contains("if (wake.HasValue)"),
                "Debug handoff and wake diagnostics must handle missing events");
        }
        finally
        {
            SocketBrokerService.StatusChanged -= onStatus;
            AppStrings.Current.PropertyChanged -= onLocalized;
            AppStrings.Current.SetLanguage("en");
            settings.BackgroundChecksEnabled = background;
            await GoalEResetAsync();
        }
    }

    private static async Task BrokerColdOwnershipCases()
    {
        await GoalEAccountAsync(Account.Address);
        try
        {
            await SocketBrokerService.EnsureRegisteredAsync();
            var valid = await GoalECreateBrokeredSocketAsync("cold-valid", new ScriptedStream(""),
                Account.Key, idleTag: "A7", sequence: 7);
            var stale = await GoalECreateBrokeredSocketAsync("cold-stale", new ScriptedStream(""),
                "old@example.com", persistOwnership: false, idleTag: "A7", sequence: 7);
            var duplicate = await GoalECreateBrokeredSocketAsync("cold-duplicate", new ScriptedStream(""),
                Account.Key, persistOwnership: false, idleTag: "A7", sequence: 7);

            // Static task/ownership fields vanish, while OS registrations,
            // AllSockets and password-free LocalSettings ownership survive.
            SocketBrokerService.ResetForTests(preservePersistedOwnership: true);
            await SocketBrokerService.EnsureRegisteredAsync();
            var reclaimed = SocketBrokerService.ReclaimForActiveAccount();
            Assert(ReferenceEquals(valid, reclaimed.Socket), "Cold process did not reclaim persisted socket");
            Equal("A7", reclaimed.IdleTag, "Cold reclaim lost exact IDLE tag");
            Equal(7, reclaimed.Sequence, "Cold reclaim lost IDLE sequence");
            Equal(1, reclaimed.DiscardedStale, "Cold wrong-account socket survived");
            Equal(1, reclaimed.DiscardedDuplicates, "Cold duplicate socket survived");
            Assert(stale.IsDisposed && duplicate.IsDisposed && !valid.IsDisposed,
                "Cold ownership validation closed the wrong sockets");
            Assert(!ApplicationData.Current.LocalSettings.Values.ContainsKey(
                SocketBrokerService.OwnershipSocketIdKey), "Reclaim did not clear persisted ownership");
            SocketBrokerService.ReleaseClaim(reclaimed.SocketId);
            valid.Dispose();

            var wrong = await GoalECreateBrokeredSocketAsync("wrong-persisted", new ScriptedStream(""),
                Account.Key, idleTag: "A8", sequence: 8);
            ApplicationData.Current.LocalSettings.Values[SocketBrokerService.OwnershipAccountKeyKey] =
                "old@example.com";
            var rejected = SocketBrokerService.ReclaimForActiveAccount();
            Assert(rejected.Socket == null && wrong.IsDisposed,
                "Persisted account/context mismatch was trusted in a cold process");
        }
        finally { await GoalEResetAsync(); }
    }

    private static async Task BrokerConcurrentOwnerCases()
    {
        await GoalEAccountAsync(Account.Address);
        InboxLiveService.Options = new IdleLiveOptions
        {
            StableConnectionDuration = TimeSpan.Zero,
            BrokerDrainTimeout = TimeSpan.FromMilliseconds(30),
            SuspensionTimeout = TimeSpan.FromMilliseconds(50)
        };
        try
        {
            await SocketBrokerService.EnsureRegisteredAsync();
            var liveScript = GoalEScript(GoalEIdleOpen());
            liveScript.Append("+ idling\r\n");
            await InboxLiveService.StartAsync();
            await GoalEWaitForIdle();
            var oldSocket = StreamSocket.Connections.Last();
            int connections = StreamSocket.Connections.Count;
            var wake = await GoalECreateBrokeredSocketAsync("concurrent-wake", new ScriptedStream(""), Account.Key);

            var instance = new FakeBackgroundTask();
            Task activation = SocketBrokerService.RunActivationAsync(instance, null,
                GoalEDetails("concurrent-wake", SocketActivityTriggerReason.SocketActivity));
            Task resume = InboxLiveService.ResumeAsync();
            await Task.WhenAll(activation, resume);
            await GoalEWaitForIdle();

            Assert(InboxLiveService.HandBackCount <= 1, "Concurrent wake installed multiple replacements");
            Assert(InboxLiveService.StartCount <= 2, "Concurrent resume/wake started multiple live owners");
            Equal(connections + 1, StreamSocket.Connections.Count,
                "Concurrent ownership created an unexpected connection");
            if (InboxLiveService.HandBackCount == 1)
            {
                await WaitUntil(() => oldSocket.IsDisposed, "replaced listener cleanup", 1000);
                Assert(!wake.IsDisposed, "Handback disposed the replacement socket");
            }
            else
            {
                Assert(wake.IsDisposed && !oldSocket.IsDisposed,
                    "Reclaim/wake race left duplicate sockets alive");
            }
        }
        finally { await GoalEResetAsync(); }
    }

    private static async Task LastAccountAndHandoffResourceCases()
    {
        await GoalEAccountAsync("last-a@example.com", "last-b@example.com");
        var settings = MailUpdateSettings.Current;
        bool background = settings.BackgroundChecksEnabled;
        int interval = settings.BackgroundIntervalMinutes;
        try
        {
            settings.BackgroundChecksEnabled = true;
            settings.BackgroundIntervalMinutes = 30;
            await BackgroundSyncService.EnsureRegisteredAsync();
            await SocketBrokerService.EnsureRegisteredAsync();
            Assert(BackgroundTaskRegistration.AllTasks.Values.Any(r => r.Name == BackgroundSyncService.TaskName),
                "Timer fixture was not registered");

            Assert(await AuthService.RemoveSavedAccountAsync("last-b@example.com"),
                "Inactive account removal failed");
            Assert(BackgroundTaskRegistration.AllTasks.Values.Any(r => r.Name == BackgroundSyncService.TaskName),
                "Removing an inactive account unregistered the remaining account timer");
            Assert(await AuthService.RemoveSavedAccountAsync("last-a@example.com"),
                "Last account removal failed");
            Assert(!BackgroundTaskRegistration.AllTasks.Values.Any(r => r.Name == BackgroundSyncService.TaskName),
                "Last account left a zero-account TimeTrigger");
            Assert(!SocketBrokerService.IsRegistered, "Last account left the socket broker registered");
            Assert(settings.BackgroundChecksEnabled && settings.BackgroundIntervalMinutes == 30,
                "Last-account cleanup changed timer preferences");

            int readers = Windows.Storage.Streams.DataReader.DisposeCount;
            int writers = Windows.Storage.Streams.DataWriter.DisposeCount;

            var context = SocketBrokerService.CreateContext(Account.Key, "A9", 9);
            Assert(context != null && Windows.Storage.Streams.DataWriter.DisposeCount == writers + 1,
                "SocketActivityContext DataWriter leaked");

            var socket = new StreamSocket();
            StreamSocket.ScriptedInputs.Enqueue(new ScriptedStream(""));
            await socket.ConnectAsync(new Windows.Networking.HostName("imap.gmail.com"), "993",
                SocketProtectionLevel.Tls12);
            var connection = new MailConnection(socket, CancellationToken.None);
            var detached = connection.ReleaseSocket();
            connection.Dispose();
            connection.Dispose();
            Assert(ReferenceEquals(socket, detached) && !socket.IsDisposed,
                "ReleaseSocket disposed the transferred socket");
            Assert(socket.InputStream.CanRead,
                "ReleaseSocket DataReader disposal closed the detached input stream");
            Equal(readers + 1, Windows.Storage.Streams.DataReader.DisposeCount,
                "Released DataReader leaked");
            Assert(socket.OutputStream.CanWrite, "ReleaseSocket closed the detached output stream");
            Equal(writers + 2, Windows.Storage.Streams.DataWriter.DisposeCount,
                "Released output wrapper leaked or was disposed twice");
            socket.Dispose();
        }
        finally
        {
            settings.BackgroundChecksEnabled = background;
            settings.BackgroundIntervalMinutes = interval;
            await GoalEResetAsync();
        }
    }

    private static Task GoalESourceCases()
    {
        string root = Path.Combine(Root(), "src/UwpApp");
        string project = File.ReadAllText(Path.Combine(root, "GmailMobile.csproj"));
        foreach (string file in new[]
        {
            "Services\\GmailIdleSession.cs", "Services\\InboxLiveService.cs",
            "Services\\SocketBrokerService.cs"
        })
            Assert(project.Contains("<Compile Include=\"" + file + "\""), "Missing Goal E Compile entry: " + file);

        string app = File.ReadAllText(Path.Combine(root, "App.xaml.cs"));
        Assert(app.Contains("InboxLiveService.Initialize") &&
            app.Contains("InboxLiveService.StartAsync") &&
            app.Contains("InboxLiveService.ResumeAsync") &&
            app.Contains("InboxLiveService.SuspendAsync") &&
            app.Contains("SocketActivityTriggerDetails") &&
            app.Contains("SocketBrokerService.RunActivationAsync"),
            "App Goal E lifecycle/socket activation wiring missing");

        string idle = File.ReadAllText(Path.Combine(root, "Services/GmailIdleSession.cs"));
        Assert(idle.Contains("IDLE") && idle.Contains("DONE") && idle.Contains("ReIdleInterval") &&
            idle.Contains("ProcessUntaggedLine") && idle.Contains("LineUntimedAsync") &&
            idle.Contains("ConsumePendingActivity"),
            "IDLE protocol implementation markers missing");
        Assert(!idle.Contains("MailNotificationService") && !idle.Contains("LiveTileService") &&
            !idle.Contains("ToastNotificationManager") && !idle.Contains("TileUpdateManager"),
            "IDLE session must not notify directly");

        string live = File.ReadAllText(Path.Combine(root, "Services/InboxLiveService.cs"));
        Assert(live.Contains("MailSyncService.RequestAsync") &&
            live.Contains("MailUpdateSettings.Current.LiveConnectionEnabled") &&
            live.Contains("NoIdleFallbackInterval") &&
            live.Contains("BackoffSeconds") &&
            live.Contains("SocketBrokerService.InvalidateForLifecycle"),
            "Live service gate/fallback/lifecycle markers missing");
        Assert(!live.Contains("MailNotificationService") && !live.Contains("LiveTileService") &&
            !live.Contains("ToastNotificationManager") && !live.Contains("TileUpdateManager"),
            "Live service must use the shared sync gate, not notifications");

        string broker = File.ReadAllText(Path.Combine(root, "Services/SocketBrokerService.cs"));
        Assert(broker.Contains("SocketActivityTrigger") &&
            broker.Contains("IsNetworkRequested = true") &&
            broker.Contains("EnableTransferOwnership") &&
            broker.Contains("SocketActivityConnectedStandbyAction.Wake") &&
            broker.Contains("SocketActivityConnectedStandbyAction.DoNotWake") &&
            broker.Contains("CancelIOAsync") &&
            broker.Contains("TransferOwnership") &&
            broker.Contains("SocketActivityInformation.AllSockets") &&
            broker.Contains("CreateContext") &&
            !broker.Contains("TaskEntryPoint =") &&
            !broker.Contains("ControlChannelTrigger") &&
            !broker.Contains("GmailMobile.MailCheck"),
            "Socket broker implementation/source constraints missing");
        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            "None", "SocketActivity", "ConnectionAccepted", "KeepAliveTimerExpired", "SocketClosed"
        };
        foreach (Match match in Regex.Matches(broker, @"SocketActivityTriggerReason\.(\w+)"))
            Assert(allowed.Contains(match.Groups[1].Value),
                "Unexpected SocketActivityTriggerReason member: " + match.Groups[1].Value);

        string connection = File.ReadAllText(Path.Combine(root, "Services/MailConnection.cs"));
        int prepare = connection.IndexOf("beforeConnect?.Invoke(socket);", StringComparison.Ordinal);
        int connect = connection.IndexOf("socket.ConnectAsync", StringComparison.Ordinal);
        Assert(prepare >= 0 && connect > prepare,
            "EnableTransferOwnership must run before ConnectAsync");
        return Task.CompletedTask;
    }

    private static async Task InboxDispatchCases()
    {
        await ResetAccounts();
        var active = new MailAccount("dispatch-a@example.com", "aaaaaaaaaaaaaaaa");
        var other = new MailAccount("dispatch-b@example.com", "bbbbbbbbbbbbbbbb");
        PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", active.Address, active.Password));
        PasswordVault.Entries.Add(new PasswordCredential("GmailMobile.IMAP", other.Address, other.Password));
        AccountStore.SetActiveAddress(active.Address);
        await AuthService.InitializeAsync();
        Windows.UI.Core.CoreWindow.ResetForTests();
        EventHandler<AuthChangedEventArgs> invalidate = null;
        try
        {
            var window = Windows.UI.Core.CoreWindow.GetForCurrentThread();
            Assert(window != null, "Foreground CoreWindow substitute missing");
            var dispatcher = window.Dispatcher;
            // Model the event arriving on a background sync thread: the UI
            // dispatcher has no thread access and queues the callback.
            dispatcher.HasThreadAccess = false;
            dispatcher.DeferRunAsync = true;

            var delivered = new List<string>();
            var failures = new List<string>();
            var changes = new InboxChangeDispatcher(key => delivered.Add(key),
                (area, error) => failures.Add(area));
            changes.CaptureDispatcher(dispatcher);
            invalidate = (sender, args) => changes.InvalidateAccount();
            AuthService.AuthChanged += invalidate;

            changes.Notify(active.Key);
            changes.Notify(active.Key);
            changes.Notify(active.Key);
            Equal(0, delivered.Count, "Background event bypassed the UI dispatcher");
            Equal(1, dispatcher.RunAsyncCount, "Repeated background events queued duplicate UI callbacks");
            Equal(1, dispatcher.PendingCount, "Coalesced callback count mismatch");
            dispatcher.Drain();
            Equal(1, delivered.Count, "Coalesced events delivered more than once");
            Equal(active.Key, delivered[0], "Wrong account delivered");

            // Queue an old-account callback, switch accounts, then deliver:
            // the stale callback must not repopulate the previous mailbox.
            changes.Notify(active.Key);
            Equal(2, dispatcher.RunAsyncCount, "Second background event was not marshalled");
            Assert(await AuthService.SwitchAccountAsync(other.Address), "Account switch failed");
            changes.Notify(active.Key);
            dispatcher.Drain();
            Equal(1, delivered.Count, "Late old-account callback repopulated the mailbox");

            changes.Notify(other.Key);
            changes.Notify(other.Key);
            Equal(3, dispatcher.RunAsyncCount, "New-account background event was not marshalled once");
            dispatcher.Drain();
            Equal(2, delivered.Count, "New-account coalesced event count mismatch");
            Equal(other.Key, delivered[1], "New active account event was not delivered");
            Equal(0, failures.Count, "Expected background dispatch reported a failure");

            // Expected cancellation/disposal during teardown is silent, while
            // a genuine reconciliation error is reported once.
            int attempts = 0;
            var containedFailures = new List<string>();
            var contained = new InboxChangeDispatcher(key =>
            {
                attempts++;
                if (attempts == 1) throw new TaskCanceledException();
                if (attempts == 2) throw new ObjectDisposedException("page");
                throw new InvalidOperationException("reconcile failed");
            }, (area, error) => containedFailures.Add(area));
            contained.CaptureDispatcher(dispatcher);
            contained.Notify(other.Key); dispatcher.Drain();
            contained.Notify(other.Key); dispatcher.Drain();
            contained.Notify(other.Key); dispatcher.Drain();
            Equal(3, attempts, "Expected failure attempts mismatch");
            Equal(1, containedFailures.Count, "Cancellation/disposal was reported or real error was lost");
            Equal("visible inbox reconciliation", containedFailures[0], "Failure area mismatch");

            // A background worker thread has no CoreWindow; the dispatcher
            // captured on the UI thread must still be the delivery target.
            Windows.UI.Core.CoreWindow.ReturnNullForCurrentThread = true;
            Assert(Windows.UI.Core.CoreWindow.GetForCurrentThread() == null,
                "Background CoreWindow substitute must be null");
            changes.Notify(other.Key);
            dispatcher.Drain();
            Equal(3, delivered.Count, "Captured foreground dispatcher was not reused from background");

            string root = Path.Combine(Root(), "src/UwpApp");
            string app = File.ReadAllText(Path.Combine(root, "App.xaml.cs"));
            string capture = MethodBody(app, "private static void CaptureInboxDispatcher(");
            Assert(capture.Contains("CoreWindow.GetForCurrentThread") &&
                capture.Contains("InboxChanges.CaptureDispatcher"),
                "App must capture the UI dispatcher on the UI thread");
            string onInbox = MethodBody(app, "private static void OnInboxChanged(");
            Assert(onInbox.Contains("InboxChanges.Notify") &&
                !onInbox.Contains("CoreWindow.GetForCurrentThread"),
                "Inbox event handler must use the captured dispatcher, not worker CoreWindow");
            Assert(MethodBody(app, "private static void OnAuthChangedForInbox(")
                .Contains("InboxChanges.InvalidateAccount"),
                "AuthChanged must invalidate queued inbox work");
            Assert(MethodBody(app, "protected override async void OnLaunched(")
                .Contains("CaptureInboxDispatcher()") &&
                MethodBody(app, "protected override void OnActivated(")
                    .Contains("CaptureInboxDispatcher()") &&
                MethodBody(app, "private async Task ResumeVisibleMailAsync(")
                    .Contains("CaptureInboxDispatcher()"),
                "Lifecycle entries must capture the foreground dispatcher");
            Assert(MethodBody(app, "private static void NotifyVisibleInbox(")
                .Contains("mainPage.NotifyInboxChanged()"),
                "Visible inbox reconciliation must call MainPageViewModel.NotifyInboxChanged");
            string broker = File.ReadAllText(Path.Combine(root, "Services/SocketBrokerService.cs"));
            string background = File.ReadAllText(Path.Combine(root, "Services/BackgroundSyncService.cs"));
            Assert(!broker.Contains("MainPage") && !broker.Contains("Window.Current") &&
                !broker.Contains("InboxChanges") && !background.Contains("MainPage") &&
                !background.Contains("Window.Current") && !background.Contains("InboxChanges"),
                "Background socket/timer paths must never touch UI");
            string sync = File.ReadAllText(Path.Combine(root, "Services/MailSyncService.cs"));
            Assert(sync.Contains("event EventHandler<MailSyncCompletedEventArgs> InboxChanged") &&
                sync.Contains("InboxChangeDispatcher"),
                "MailSyncService inbox event/dispatcher wiring missing");
        }
        finally
        {
            if (invalidate != null) AuthService.AuthChanged -= invalidate;
            Windows.UI.Core.CoreWindow.ResetForTests();
            await ResetAccounts();
        }
    }

    // The App constructor is a platform user callback that runs before any
    // frame or window exists. The 1.1.0 update performed the optional Goal D/E
    // wiring (live IDLE, toasts, tile, settings) inside it; an exception
    // escaping that callback has no managed observer and — in DesktopDiagnostic,
    // which intentionally lacks DEBUG — no diagnostic record either, so the
    // process died as a stowed exception (0xC000027C) before any XAML UI. These
    // checks pin the containment: the constructor stays minimal, optional
    // wiring moved to the idempotent delivery-start path (and background
    // activation) with per-step isolation, every discarded startup task is
    // observed, and DesktopDiagnostic keeps its diagnostics enabled.
    private static Task StartupContainmentSourceCases()
    {
        string root = Path.Combine(Root(), "src/UwpApp");
        string app = File.ReadAllText(Path.Combine(root, "App.xaml.cs"));
        string project = File.ReadAllText(Path.Combine(root, "GmailMobile.csproj"));

        // Required startup is preserved exactly: encoding registration, XAML
        // load, lifecycle wiring and always-on managed failure logging.
        string ctor = MethodBody(app, "public App(");
        Assert(ctor.Contains("Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)"),
            "App constructor must keep the code-page encoding registration");
        Assert(ctor.Contains("this.InitializeComponent()"),
            "App constructor must load application XAML");
        Assert(ctor.Contains("Suspending += OnSuspending") && ctor.Contains("LeavingBackground += OnLeavingBackground") && !ctor.Contains("Resuming +="),
            "App constructor must keep suspend/resume wiring");
        Assert(ctor.Contains("UnhandledException += OnUnhandledExceptionForDiagnostics"),
            "Managed UnhandledException diagnostics must be installed in every configuration");
        Assert(!ctor.Contains("#if DEBUG"),
            "UnhandledException diagnostics must not be DEBUG-only again");

        // No optional shell/notification/live/socket wiring in the constructor
        // user callback; it must only run after safe XAML/frame setup.
        Assert(!ctor.Contains("MailSyncService") && !ctor.Contains("MailUpdateSettings") &&
            !ctor.Contains("InboxLiveService") && !ctor.Contains("MailNotificationService") &&
            !ctor.Contains("LiveTileService") && !ctor.Contains("SocketBrokerService"),
            "App constructor must not perform optional service wiring directly");

        // The moved wiring stays complete, idempotent and per-step contained.
        string wire = MethodBody(app, "private static void EnsureOptionalServicesInitialized(");
        Assert(wire.Contains("MailSyncService.SyncCompleted += InboxChanges.OnBackgroundSyncCompleted") &&
            MethodBody(app, "private async void OnEnteredBackground(").Contains("InboxChanges.Pause()") &&
            MethodBody(app, "private async void OnSuspending(").Contains("InboxChanges.Pause()") &&
            MethodBody(app, "private void OnLeavingBackground(").Contains("ResumeInbox()") &&
            MethodBody(app, "private void OnNotificationVisibilityChanged(").Contains("ResumeInbox()") &&
            MethodBody(app, "private async Task<Frame> EnsureStartupReadyAsync(").Contains("ResumeInbox()") &&
            MethodBody(app, "private static void ResumeInbox(").Contains("InboxChanges.Resume(") &&
            MethodBody(app, "private static void ResumeInbox(").Contains("RefreshOnReturn(receivedMail)"),
            "Background arrivals must survive both short minimizes and suspension");
        Assert(wire.Contains("MailSyncService.InboxChanged += OnInboxChanged") &&
            wire.Contains("MailUpdateSettings.Current.SettingsChanged += OnSettingsChangedForBackground") &&
            wire.Contains("InboxLiveService.Initialize()") &&
            wire.Contains("MailNotificationService.EnsureSubscribed()") &&
            wire.Contains("LiveTileService.EnsureSubscribed()"),
            "Optional service wiring must stay complete after leaving the constructor");
        Assert(wire.Contains("if (optionalServicesInitialized) return;") &&
            wire.Contains("optionalServicesInitialized = true"),
            "Optional service wiring must remain idempotent");
        Assert(Regex.Matches(wire, "SafeSubscribe\\(").Count >= 5,
            "Every optional wiring step must be individually contained");
        string safeSubscribe = MethodBody(app, "private static void SafeSubscribe(");
        Assert(safeSubscribe.Contains("catch (Exception") && safeSubscribe.Contains("StartupTrace.Failure"),
            "A failed optional subscription must be logged and must not stop startup");

        // Optional wiring is installed by the delivery-start path and by
        // background activation (a background-started process never runs
        // OnLaunched), so no activation path can skip or duplicate it.
        string deliveryStart = MethodBody(app, "private static async Task StartDeliveryAsync(");
        Assert(deliveryStart.Contains("EnsureOptionalServicesInitialized()"),
            "Delivery startup must install the optional service wiring");
        Assert(deliveryStart.Contains("BackgroundSyncService.EnsureRegisteredAsync") &&
            deliveryStart.Contains("InboxLiveService.StartAsync"),
            "Delivery startup must keep the timer re-ensure and the live layer");
        string backgroundActivated = MethodBody(app, "protected override void OnBackgroundActivated(");
        Assert(backgroundActivated.Contains("EnsureOptionalServicesInitialized()"),
            "Background activation must install the optional service wiring");
        Assert(backgroundActivated.Contains("SocketBrokerService.RunActivationAsync") &&
            backgroundActivated.Contains("BackgroundSyncService.RunActivationAsync"),
            "Background activation must keep routing socket and timer activations");

        // Discarded startup tasks get an observer so an escaped fault is
        // recorded and observed instead of becoming an unobserved stowed
        // exception; core failures stay fatal through UnhandledException.
        string observe = MethodBody(app, "private static void Observe(");
        Assert(observe.Contains("OnlyOnFaulted") && observe.Contains("StartupTrace.Failure"),
            "Discarded startup tasks must record escaped exceptions");
        string onLaunched = MethodBody(app, "protected override async void OnLaunched(");
        string onActivated = MethodBody(app, "protected override void OnActivated(");
        Assert(onLaunched.Contains("Observe(EnsureDeliveryStartedAsync()"),
            "OnLaunched must observe the discarded delivery startup");
        Assert(onActivated.Contains("Observe(EnsureStartupReadyAsync()") &&
            onActivated.Contains("Observe(EnsureDeliveryStartedAsync()") &&
            onActivated.Contains("ActivationRouter.HandleAsync"),
            "Toast activation must keep shared startup, delivery and routing under observation");
        Assert(ctor.Contains("EnteredBackground += OnEnteredBackground") &&
            MethodBody(app, "private async void OnEnteredBackground(").Contains("await BeginMailHandoff(true)") &&
            MethodBody(app, "private async void OnSuspending(").Contains("BeginMailHandoff(false, budget)") &&
            app.Contains("e.SuspendingOperation.Deadline") &&
            MethodBody(app, "private void OnLeavingBackground(").Contains("ResumeVisibleMailAsync(mailHandoff)"),
            "Minimize and suspension must share the same handoff before foreground reclaim");
        string onLeavingBackground = MethodBody(app, "private async Task ResumeVisibleMailAsync(");
        Assert(onLeavingBackground.Contains("Observe(Services.InboxLiveService.ResumeAsync()") &&
            onLeavingBackground.Contains("InboxLiveService.ResumeAsync"),
            "OnLeavingBackground must keep live resume wiring and observe it");

        // The UnhandledException handler records full detail and never marks
        // anything handled: no blanket Handled=true may hide core failures.
        string unhandled = MethodBody(app, "private void OnUnhandledExceptionForDiagnostics(");
        Assert(unhandled.Contains("HResult") && unhandled.Contains("InnerException") &&
            unhandled.Contains("ToString()") && unhandled.Contains("catch (Exception"),
            "UnhandledException diagnostics must record HRESULT, inner exceptions and stack");
        Assert(!Regex.IsMatch(unhandled, @"\.Handled\s*="),
            "UnhandledException diagnostics must never set Handled");

        // DesktopDiagnostic diagnostics: the compile constant exists only in
        // that configuration and the breadcrumbs cover the constructor, XAML
        // load and delivery start.
        XNamespace ms = "http://schemas.microsoft.com/developer/msbuild/2003";
        var projectXml = XDocument.Load(Path.Combine(root, "GmailMobile.csproj"));
        var diagnosticConstants = projectXml.Descendants(ms + "DefineConstants")
            .Where(e => ((string)e.Parent.Attribute("Condition") ?? "").Contains("DesktopDiagnostic"))
            .ToList();
        Assert(diagnosticConstants.Count == 1 &&
            ((string)diagnosticConstants[0]).Split(';').Contains("DESKTOP_DIAGNOSTIC"),
            "DesktopDiagnostic configuration must define the DESKTOP_DIAGNOSTIC constant");
        Assert(app.Contains("#if DEBUG || DESKTOP_DIAGNOSTIC"),
            "Startup diagnostics must be gated on DEBUG or DESKTOP_DIAGNOSTIC");
        Assert(ctor.Contains("StartupTrace.Step(") &&
            ctor.Contains("StartupTrace.InstallTaskObserver()"),
            "Constructor must emit startup breadcrumbs and install the unobserved-task logger");
        Assert(deliveryStart.Contains("StartupTrace.Step("),
            "Delivery startup must emit a breadcrumb");
        string trace = File.ReadAllText(Path.Combine(root, "Services/PlatformDiagnostics.cs"));
        Assert(trace.Contains("Debug.WriteLine") &&
            trace.Contains("AppendAllText") && trace.Contains("TaskScheduler.UnobservedTaskException"),
            "StartupTrace must keep the Output channel and the persistent startup log");
        string appCode = Regex.Replace(app, @"//[^\r\n]*", "");
        Assert(!Regex.IsMatch(appCode, @"\bTrace\.(WriteLine|Write|WriteIf|Indent)\b") &&
            !appCode.Contains("Debugger.Log"),
            "Trace/Debugger.Log must not be used: they are outside the UWP surface");
        return Task.CompletedTask;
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
