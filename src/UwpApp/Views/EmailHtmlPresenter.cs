using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.Web;
using GmailMobile.Services;

namespace GmailMobile.Views
{
    // A single WebView owns scrolling, CSS layout and cached remote images.
    // It is never rebuilt for download progress, language changes or reflow.
    // Public because the WebView receives this instance as a native WinRT
    // IUriToStreamResolver; only the interface member is public.
    public sealed class EmailHtmlPresenter : IUriToStreamResolver, IDisposable
    {
        internal WebView View { get; }
        internal event Action Failed;
        internal event Action Ready;
        private readonly Uri documentUri;
        private Task<string> html;
        private readonly string sourcePath;
        private readonly object htmlGate = new object();
        private readonly Func<string, bool, CancellationToken, Task<string>> findImage;
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private bool disposed, requested, started, ready, viewLoaded;
        private readonly DispatcherTimer loadTimeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };

        internal EmailHtmlPresenter(string path, Func<string, bool, CancellationToken, Task<string>> findImage)
        {
            this.findImage = findImage;
            sourcePath = path;
            View = new WebView();
            View.Settings.IsJavaScriptEnabled = false;
            View.Loaded += OnLoaded;
            View.DOMContentLoaded += OnDomLoaded;
            loadTimeout.Tick += OnLoadTimeout;
            View.NavigationStarting += OnNavigationStarting;
            View.NavigationCompleted += OnNavigationCompleted;
            View.FrameNavigationStarting += OnFrameNavigationStarting;
            View.NewWindowRequested += OnNewWindowRequested;
            View.UnsupportedUriSchemeIdentified += OnUnsupportedScheme;
            View.PermissionRequested += OnPermissionRequested;
            documentUri = View.BuildLocalStreamUri(Guid.NewGuid().ToString("N"), "/index.html");
        }
        internal void Load()
        {
            requested = true;
            if (viewLoaded) StartNavigation();
        }
        private void OnLoaded(object sender, RoutedEventArgs args)
        {
            viewLoaded = true;
            if (requested) StartNavigation();
        }
        private void StartNavigation()
        {
            if (started || disposed) return;
            started = true;
            loadTimeout.Start();
            try { View.NavigateToLocalStreamUri(documentUri, this); }
            catch (Exception ex)
            {
                PlatformDiagnostics.Failure("EmailHtmlPresenter navigation start", ex);
                loadTimeout.Stop(); Failed?.Invoke();
            }
        }
        internal void ReturnToTop()
        {
            if (disposed || !ready) return;
            // Reload the already-cached sanitized document through its original
            // local resolver. This resets WebView scrolling without enabling JS
            // or handing an email-controlled script to InvokeScriptAsync.
            ready = false;
            loadTimeout.Start();
            try { View.NavigateToLocalStreamUri(documentUri, this); }
            catch (Exception ex)
            {
                loadTimeout.Stop();
                PlatformDiagnostics.Failure("EmailHtmlPresenter return to top", ex);
                Failed?.Invoke();
            }
        }

        private bool IsDocumentUri(Uri uri) => uri != null && uri.Scheme == documentUri.Scheme &&
            uri.Host == documentUri.Host && uri.AbsolutePath == "/index.html";
        private void OnDomLoaded(WebView sender, WebViewDOMContentLoadedEventArgs args)
        {
            if (IsDocumentUri(args.Uri)) MarkReady();
        }
        private void MarkReady()
        {
            if (disposed || ready || !started) return;
            ready = true; loadTimeout.Stop(); Ready?.Invoke();
        }
        private void OnLoadTimeout(object sender, object args)
        {
            loadTimeout.Stop();
            if (!disposed && !ready)
            {
                // Stop sanitizer/file work as well as changing presentation; the
                // readable fallback must not leave a dense HTML task running.
                lifetime.Cancel();
                PlatformDiagnostics.Failure("EmailHtmlPresenter navigation timeout",
                    new TimeoutException("The HTML reader WebView navigation timed out."));
                Failed?.Invoke();
            }
        }

        public IAsyncOperation<IInputStream> UriToStreamAsync(Uri uri) => OpenAsync(uri).AsAsyncOperation();
        private async Task<IInputStream> OpenAsync(Uri uri)
        {
            var token = lifetime.Token;
            token.ThrowIfCancellationRequested();
            if (uri.Scheme != documentUri.Scheme || uri.Host != documentUri.Host)
                throw new UnauthorizedAccessException();
            if (uri.AbsolutePath == "/index.html")
            {
                try
                {
                    Task<string> read;
                    lock (htmlGate) read = html ?? (html = Task.Run(
                        () => HtmlEmailDocument.Read(sourcePath, token), token));
                    string content = await read;
                    token.ThrowIfCancellationRequested();
                    return await Utf8Stream(Encoding.UTF8.GetBytes(content), token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (FileNotFoundException) { throw; }
                catch (Exception ex)
                {
                    PlatformDiagnostics.Failure("EmailHtmlPresenter document resource", ex);
                    throw;
                }
            }
            bool cid = uri.AbsolutePath.StartsWith("/cid/", StringComparison.Ordinal);
            if (!cid && !uri.AbsolutePath.StartsWith("/part/", StringComparison.Ordinal))
                throw new FileNotFoundException();
            string reference = Uri.UnescapeDataString(uri.AbsolutePath.Substring(cid ? 5 : 6));
            string path;
            try
            {
                path = await findImage(reference, cid, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (FileNotFoundException) { throw; }
            catch (Exception ex)
            {
                PlatformDiagnostics.Failure("EmailHtmlPresenter image lookup " + (cid ? "cid" : "relative"), ex);
                throw;
            }
            token.ThrowIfCancellationRequested();
            if (path == null) throw new FileNotFoundException();
            try
            {
                // The WebView resolves this resource in native code, so the
                // stream must be a real WinRT object. A managed FileStream
                // wrapped with AsInputStream fails interface marshalling with
                // InvalidCastException in InterfaceMarshaler.ConvertToNative.
                StorageFile file = await StorageFile.GetFileFromPathAsync(path).AsTask(token);
                IRandomAccessStream stream = await file.OpenAsync(FileAccessMode.Read).AsTask(token);
                if (token.IsCancellationRequested)
                {
                    stream.Dispose();
                    token.ThrowIfCancellationRequested();
                }
                return stream.GetInputStreamAt(0);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (FileNotFoundException) { throw; }
            catch (Exception ex)
            {
                PlatformDiagnostics.Failure("EmailHtmlPresenter image open " + (cid ? "cid" : "relative"), ex);
                throw;
            }
        }

        // Native WinRT in-memory stream holding the sanitized HTML document.
        // The writer closes its target when disposed, so the stream is detached
        // before the writer goes out of scope and rewound for the reader.
        private static async Task<IInputStream> Utf8Stream(byte[] bytes, CancellationToken token)
        {
            var stream = new InMemoryRandomAccessStream();
            try
            {
                using (var writer = new DataWriter(stream))
                {
                    writer.WriteBytes(bytes);
                    await writer.StoreAsync().AsTask(token);
                    writer.DetachStream();
                }
                stream.Seek(0);
                return stream.GetInputStreamAt(0);
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }
        private void OnNavigationStarting(WebView sender, WebViewNavigationStartingEventArgs args)
        {
            if (!disposed && IsDocumentUri(args.Uri)) return;
            args.Cancel = true;
            if (!disposed) _ = OpenLink(args.Uri);
        }
        private void OnNavigationCompleted(WebView sender, WebViewNavigationCompletedEventArgs args)
        {
            if (disposed || !IsDocumentUri(args.Uri)) return;
            loadTimeout.Stop();
            if (!args.IsSuccess)
            {
                PlatformDiagnostics.Failure("EmailHtmlPresenter navigation completed",
                    new IOException("The HTML reader WebView navigation failed."));
                Failed?.Invoke();
            }
            else MarkReady();
        }
        private void OnFrameNavigationStarting(WebView sender, WebViewNavigationStartingEventArgs args) => args.Cancel = true;
        private void OnNewWindowRequested(WebView sender, WebViewNewWindowRequestedEventArgs args)
        {
            args.Handled = true;
            if (!disposed) _ = OpenLink(args.Uri);
        }
        private void OnUnsupportedScheme(WebView sender, WebViewUnsupportedUriSchemeIdentifiedEventArgs args)
        {
            args.Handled = true;
            if (!disposed) _ = OpenLink(args.Uri);
        }
        private void OnPermissionRequested(WebView sender, WebViewPermissionRequestedEventArgs args) => args.PermissionRequest.Deny();
        private static async Task OpenLink(Uri uri)
        {
            if (uri == null || (uri.Scheme != "http" && uri.Scheme != "https" && uri.Scheme != "mailto")) return;
            try { await Launcher.LaunchUriAsync(uri); }
            catch (Exception ex) { PlatformDiagnostics.Failure("EmailHtmlPresenter external link", ex); }
        }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            lifetime.Cancel();
            loadTimeout.Stop();
            loadTimeout.Tick -= OnLoadTimeout;
            View.Loaded -= OnLoaded;
            View.DOMContentLoaded -= OnDomLoaded;
            View.Stop();
            View.NavigationStarting -= OnNavigationStarting;
            View.NavigationCompleted -= OnNavigationCompleted;
            View.FrameNavigationStarting -= OnFrameNavigationStarting;
            View.NewWindowRequested -= OnNewWindowRequested;
            View.UnsupportedUriSchemeIdentified -= OnUnsupportedScheme;
            View.PermissionRequested -= OnPermissionRequested;
            // Release document pixels and image requests before reader files are removed.
            View.NavigateToString("");
        }
    }
}
