using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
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
    internal sealed class EmailHtmlPresenter : IUriToStreamResolver, IDisposable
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
            catch (Exception) { loadTimeout.Stop(); Failed?.Invoke(); }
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
            if (!disposed && !ready) Failed?.Invoke();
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
                Task<string> read;
                lock (htmlGate) read = html ?? (html = Task.Run(() => HtmlEmailDocument.Read(sourcePath)));
                string content = await read;
                token.ThrowIfCancellationRequested();
                return new MemoryStream(Encoding.UTF8.GetBytes(content), false).AsInputStream();
            }
            bool cid = uri.AbsolutePath.StartsWith("/cid/", StringComparison.Ordinal);
            if (!cid && !uri.AbsolutePath.StartsWith("/part/", StringComparison.Ordinal))
                throw new FileNotFoundException();
            string reference = Uri.UnescapeDataString(uri.AbsolutePath.Substring(cid ? 5 : 6));
            string path = await findImage(reference, cid, token);
            token.ThrowIfCancellationRequested();
            if (path == null) throw new FileNotFoundException();
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 16384).AsInputStream();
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
            if (!args.IsSuccess) Failed?.Invoke();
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
            catch (Exception) { }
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
