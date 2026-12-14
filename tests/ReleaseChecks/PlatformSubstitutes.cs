// Local substitutes only. This file is never included in the UWP application.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace System
{
    internal static class AsyncSubstitutes
    {
        public static Task AsTask(this Task task, CancellationToken token) => task.WaitAsync(token);
        public static Task<T> AsTask<T>(this Task<T> task, CancellationToken token) => task.WaitAsync(token);
    }
}
namespace System.IO
{
    internal static class StreamSubstitutes
    {
        public static Stream AsStreamForWrite(this Stream stream) => stream;
    }
}
namespace Windows.Networking
{
    public sealed class HostName { public HostName(string value) { } }
}
namespace Windows.Networking.Sockets
{
    public enum SocketProtectionLevel { Tls12 }
    public sealed class StreamSocket : IDisposable
    {
        public static readonly Queue<byte[]> Replies = new Queue<byte[]>();
        public static readonly List<StreamSocket> Connections = new List<StreamSocket>();
        public static int DelayMilliseconds;
        public Stream InputStream { get; private set; }
        public Stream OutputStream { get; } = new MemoryStream();
        public string Written { get; private set; }
        private bool disposed;
        public async Task ConnectAsync(Windows.Networking.HostName name, string port, SocketProtectionLevel protection)
        {
            if (DelayMilliseconds > 0) await Task.Delay(DelayMilliseconds);
            if (disposed) throw new ObjectDisposedException(nameof(StreamSocket));
            InputStream = new MemoryStream(Replies.Dequeue());
            Connections.Add(this);
        }
        public void Dispose()
        {
            disposed = true;
            Written = global::System.Text.Encoding.UTF8.GetString(((MemoryStream)OutputStream).ToArray());
            InputStream?.Dispose(); OutputStream.Dispose();
        }
    }
}
namespace Windows.Storage.Streams
{
    public enum InputStreamOptions { Partial }
    public sealed class DataReader : IDisposable
    {
        private readonly Stream source;
        private byte[] pending;
        public DataReader(Stream source) { this.source = source; }
        public InputStreamOptions InputStreamOptions { get; set; }
        public async Task<uint> LoadAsync(uint count)
        {
            pending = new byte[count];
            return (uint)await source.ReadAsync(pending, 0, pending.Length);
        }
        public void ReadBytes(byte[] bytes) => Buffer.BlockCopy(pending, 0, bytes, 0, bytes.Length);
        public void Dispose() { }
    }
}
namespace Windows.Security.Credentials
{
    public sealed class PasswordCredential
    {
        public string Resource, UserName, Password;
        public PasswordCredential(string resource, string userName, string password)
        { Resource = resource; UserName = userName; Password = password; }
        public void RetrievePassword() { }
    }
    public sealed class PasswordVault
    {
        public static readonly List<PasswordCredential> Entries = new List<PasswordCredential>();
        public IReadOnlyList<PasswordCredential> RetrieveAll()
        {
            if (Entries.Count == 0) throw new global::System.Runtime.InteropServices.COMException("Empty vault", unchecked((int)0x80070490));
            return Entries.ToArray();
        }
        public void Add(PasswordCredential value) => Entries.Add(value);
        public void Remove(PasswordCredential value) => Entries.Remove(value);
    }
}
namespace Windows.UI.Xaml.Controls
{
    public enum ContentDialogResult { None, Primary }
    public enum ContentDialogButton { None, Primary, Secondary, Close }
    public sealed class ContentDialog
    {
        public static ContentDialogResult NextResult = ContentDialogResult.None;
        public static ContentDialog LastShown;
        public object Title { get; set; }
        public object Content { get; set; }
        public string PrimaryButtonText { get; set; }
        public string CloseButtonText { get; set; }
        public ContentDialogButton DefaultButton { get; set; }
        public Task<ContentDialogResult> ShowAsync() { LastShown = this; return Task.FromResult(NextResult); }
    }
    public enum Symbol { Mail, Send, Edit, Delete, People, Tag, Important, Message }
}
namespace GmailMobile.Views
{
    public sealed class SignInDialog
    {
        public static string NextAddress = "me@example.com", NextSecret = "abcdefghijklmnop";
        public static Windows.UI.Xaml.Controls.ContentDialogResult NextResult = Windows.UI.Xaml.Controls.ContentDialogResult.Primary;
        public string Address => NextAddress;
        public string Secret => NextSecret;
        public void ClearSecret() { }
        public Task<Windows.UI.Xaml.Controls.ContentDialogResult> ShowAsync() => Task.FromResult(NextResult);
    }
}
namespace Windows.UI
{
    public struct Color { public static Color FromArgb(byte a, byte r, byte g, byte b) => new Color(); }
}
namespace Windows.UI.Xaml.Media
{
    public class Brush { }
    public class SolidColorBrush : Brush { public SolidColorBrush(Windows.UI.Color color) { } }
}
namespace Windows.System.UserProfile
{
    public static class GlobalizationPreferences { public static IReadOnlyList<string> Languages => new[] { "en-US" }; }
}
namespace Windows.Storage
{
    public enum NameCollisionOption { ReplaceExisting, GenerateUniqueName }
    public enum CreationCollisionOption { ReplaceExisting }
    public interface IStorageItem { string Path { get; } Task DeleteAsync(); }
    public sealed class ApplicationData
    {
        public static ApplicationData Current { get; } = new ApplicationData();
        public StorageFolder TemporaryFolder { get; } = new StorageFolder(global::System.IO.Path.Combine(global::System.IO.Path.GetTempPath(), "gmail-release-checks-" + Guid.NewGuid().ToString("N")));
        public StorageFolder LocalFolder => TemporaryFolder;
        public ApplicationDataContainer LocalSettings { get; } = new ApplicationDataContainer();
    }
    public sealed class ApplicationDataContainer { public Dictionary<string, object> Values { get; } = new Dictionary<string, object>(); }
    public sealed class BasicProperties { public DateTimeOffset DateModified { get; set; } }
    public sealed class StorageFolder : IStorageItem
    {
        public string Path { get; }
        public string Name => global::System.IO.Path.GetFileName(Path);
        public StorageFolder(string path) { Path = path; Directory.CreateDirectory(path); }
        public Task<StorageFolder> CreateFolderAsync(string name) => Task.FromResult(new StorageFolder(global::System.IO.Path.Combine(Path, name)));
        public Task<IReadOnlyList<StorageFolder>> GetFoldersAsync() => Task.FromResult<IReadOnlyList<StorageFolder>>(Directory.GetDirectories(Path).Select(p => new StorageFolder(p)).ToArray());
        public Task<BasicProperties> GetBasicPropertiesAsync() => Task.FromResult(new BasicProperties { DateModified = Directory.GetLastWriteTimeUtc(Path) });
        public Task DeleteAsync() { Directory.Delete(Path, true); return Task.CompletedTask; }
    }
    public sealed class StorageFile : IStorageItem
    {
        public string Path { get; }
        public StorageFile(string path) { Path = path; }
        public static Task<StorageFile> GetFileFromPathAsync(string path) => Task.FromResult(new StorageFile(path));
        public Task CopyAndReplaceAsync(StorageFile target) { File.Copy(Path, target.Path, true); return Task.CompletedTask; }
        public Task<StorageFile> CopyAsync(StorageFolder folder, string name, NameCollisionOption option)
        {
            string target = global::System.IO.Path.Combine(folder.Path, name); File.Copy(Path, target); return Task.FromResult(new StorageFile(target));
        }
        public Task DeleteAsync() { File.Delete(Path); return Task.CompletedTask; }
    }
}
namespace Windows.Storage.Pickers
{
    public sealed class FileSavePicker
    {
        public string SuggestedFileName { get; set; }
        public Dictionary<string, IEnumerable<string>> FileTypeChoices { get; } = new Dictionary<string, IEnumerable<string>>();
        public Task<Windows.Storage.StorageFile> PickSaveFileAsync() => Task.FromResult<Windows.Storage.StorageFile>(null);
    }
}
namespace Windows.System
{
    public sealed class LauncherOptions { public bool TreatAsUntrusted { get; set; } }
    public static class Launcher
    {
        public static Task<bool> LaunchFileAsync(Windows.Storage.StorageFile file, LauncherOptions options) => Task.FromResult(false);
        public static Task<bool> LaunchUriAsync(Uri uri) => Task.FromResult(true);
    }
}
namespace Windows.UI
{
    // Only the parts of XAML that the body presenter touches are modelled, so
    // the presenter is compiled for real instead of being syntax-parsed only.
    public static class Colors { public static Color Gray => new Color(); }
}
namespace Windows.UI.Text
{
    public enum FontStyle { Normal, Oblique, Italic }
    public enum TextDecorations { None, Underline, Strikethrough }
    public struct FontWeight { }
    public static class FontWeights
    {
        public static FontWeight Normal => new FontWeight();
        public static FontWeight SemiBold => new FontWeight();
    }
}
namespace Windows.UI.Xaml
{
    public delegate void RoutedEventHandler(object sender, RoutedEventArgs e);
    public class RoutedEventArgs : EventArgs { }
    public class DependencyObject { }
    public class UIElement : DependencyObject { }
    public enum Visibility { Visible, Collapsed }
    public enum HorizontalAlignment { Left, Center, Right, Stretch }
    public class FrameworkElement : UIElement
    {
        public Visibility Visibility { get; set; }
        public HorizontalAlignment HorizontalAlignment { get; set; }
        public double MaxHeight { get; set; }
#pragma warning disable 67
        public event RoutedEventHandler Unloaded;
        public event RoutedEventHandler Loaded;
        internal void RaiseLoaded() { Loaded?.Invoke(this, new RoutedEventArgs()); }
#pragma warning restore 67
        public Thickness Margin { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
    }
    public struct Thickness
    {
        public Thickness(double uniform) { }
        public Thickness(double left, double top, double right, double bottom) { }
    }
    public enum LineStackingStrategy { BlockLineHeight, MaxHeight }
    public enum TextWrapping { NoWrap, Wrap, WrapWholeWords }
    public class ResourceDictionary
    {
        private readonly Dictionary<object, object> values = new Dictionary<object, object>();
        public object this[object key] { get => values.TryGetValue(key, out object value) ? value : null; set => values[key] = value; }
    }
    public class Application
    {
        public static Application Current { get; } = new Application();
        public ResourceDictionary Resources { get; } = new ResourceDictionary();
    }
}
namespace Windows.UI.Xaml.Media
{
    public class FontFamily { public FontFamily(string familyName) { } }
}
namespace Windows.UI.Xaml.Controls
{
    public class UIElementCollection : global::System.Collections.Generic.IEnumerable<Windows.UI.Xaml.UIElement>
    {
        private readonly global::System.Collections.Generic.List<Windows.UI.Xaml.UIElement> items = new global::System.Collections.Generic.List<Windows.UI.Xaml.UIElement>();
        public void Add(Windows.UI.Xaml.UIElement element) => items.Add(element);
        public int Count => items.Count;
        public Windows.UI.Xaml.UIElement this[int index] => items[index];
        public global::System.Collections.Generic.IEnumerator<Windows.UI.Xaml.UIElement> GetEnumerator() => items.GetEnumerator();
        global::System.Collections.IEnumerator global::System.Collections.IEnumerable.GetEnumerator() => items.GetEnumerator();
    }
    public class StackPanel : Windows.UI.Xaml.FrameworkElement
    {
        public UIElementCollection Children { get; } = new UIElementCollection();
    }
    public class Border : Windows.UI.Xaml.FrameworkElement
    {
        public Windows.UI.Xaml.Media.Brush Background { get; set; }
        public Windows.UI.Xaml.Media.Brush BorderBrush { get; set; }
        public Thickness BorderThickness { get; set; }
        public Thickness Padding { get; set; }
        public Windows.UI.Xaml.UIElement Child { get; set; }
    }
    public class TextBlock : Windows.UI.Xaml.FrameworkElement
    {
        public string Text { get; set; }
        public double FontSize { get; set; }
        public double LineHeight { get; set; }
        public Windows.UI.Xaml.LineStackingStrategy LineStackingStrategy { get; set; }
        public Windows.UI.Xaml.TextWrapping TextWrapping { get; set; }
        public bool IsTextSelectionEnabled { get; set; }
        public Windows.UI.Xaml.Media.Brush Foreground { get; set; }
        public Windows.UI.Xaml.Documents.InlineCollection Inlines { get; } = new Windows.UI.Xaml.Documents.InlineCollection();
    }
}
namespace Windows.UI.Xaml.Documents
{
    public class Inline : Windows.UI.Xaml.DependencyObject { }
    public class InlineCollection : global::System.Collections.Generic.IEnumerable<Inline>
    {
        private readonly global::System.Collections.Generic.List<Inline> items = new global::System.Collections.Generic.List<Inline>();
        public void Add(Inline inline) => items.Add(inline);
        public int Count => items.Count;
        public Inline this[int index] => items[index];
        public global::System.Collections.Generic.IEnumerator<Inline> GetEnumerator() => items.GetEnumerator();
        global::System.Collections.IEnumerator global::System.Collections.IEnumerable.GetEnumerator() => items.GetEnumerator();
    }
    public class Run : Inline
    {
        public string Text { get; set; }
        public Windows.UI.Xaml.Media.Brush Foreground { get; set; }
        public Windows.UI.Text.FontWeight FontWeight { get; set; }
        public Windows.UI.Text.FontStyle FontStyle { get; set; }
        public Windows.UI.Text.TextDecorations TextDecorations { get; set; }
        public double FontSize { get; set; }
        public Windows.UI.Xaml.Media.FontFamily FontFamily { get; set; }
    }
    public class Hyperlink : Inline
    {
        public Windows.UI.Xaml.Media.Brush Foreground { get; set; }
        public Windows.UI.Text.TextDecorations TextDecorations { get; set; }
        public InlineCollection Inlines { get; } = new InlineCollection();
        // Modelled as a real event; the check program never raises it.
#pragma warning disable 67
        public event Windows.UI.Xaml.RoutedEventHandler Click;
#pragma warning restore 67
    }
}

namespace Windows.UI.Xaml.Media { public enum Stretch { Uniform } }
namespace Windows.UI.Xaml.Media.Imaging
{
    public class BitmapImage
    {
        public int DecodePixelWidth { get; set; }
        public int DecodePixelHeight { get; set; }
        public global::System.Uri UriSource { get; set; }
    }
}
namespace Windows.UI.Xaml.Controls
{
    public class Image : Windows.UI.Xaml.FrameworkElement
    {
        public Windows.UI.Xaml.Media.Stretch Stretch { get; set; }
        public Windows.UI.Xaml.Media.Imaging.BitmapImage Source { get; set; }
#pragma warning disable 67
        public event Windows.UI.Xaml.RoutedEventHandler ImageOpened;
        public event Windows.UI.Xaml.RoutedEventHandler ImageFailed;
#pragma warning restore 67
    }
}

namespace Windows.Foundation
{
    public interface IAsyncOperation<T> { global::System.Threading.Tasks.Task<T> Task { get; } }
    internal sealed class AsyncOperation<T> : IAsyncOperation<T>
    {
        public global::System.Threading.Tasks.Task<T> Task { get; }
        internal AsyncOperation(global::System.Threading.Tasks.Task<T> task) { Task = task; }
    }
}
namespace Windows.Storage.Streams
{
    public interface IInputStream { global::System.IO.Stream Stream { get; } }
    internal sealed class InputStream : IInputStream
    {
        public global::System.IO.Stream Stream { get; }
        internal InputStream(global::System.IO.Stream stream) { Stream = stream; }
    }
}
namespace System
{
    public static class ReaderAsyncExtensions
    {
        public static global::Windows.Foundation.IAsyncOperation<T> AsAsyncOperation<T>(this global::System.Threading.Tasks.Task<T> task) =>
            new global::Windows.Foundation.AsyncOperation<T>(task);
    }
}
namespace System.IO
{
    public static class ReaderStreamExtensions
    {
        public static global::Windows.Storage.Streams.IInputStream AsInputStream(this Stream stream) => new global::Windows.Storage.Streams.InputStream(stream);
    }
}
namespace Windows.Web
{
    public interface IUriToStreamResolver
    {
        Windows.Foundation.IAsyncOperation<Windows.Storage.Streams.IInputStream> UriToStreamAsync(global::System.Uri uri);
    }
}
namespace Windows.UI.Xaml.Controls
{
    public sealed class WebViewSettings { public bool IsJavaScriptEnabled { get; set; } = true; }
    public sealed class WebViewNavigationStartingEventArgs : EventArgs
    {
        public global::System.Uri Uri { get; set; }
        public bool Cancel { get; set; }
    }
    public sealed class WebViewDOMContentLoadedEventArgs : EventArgs { public global::System.Uri Uri { get; set; } }
    public sealed class WebViewNavigationCompletedEventArgs : EventArgs { public bool IsSuccess { get; set; } public global::System.Uri Uri { get; set; } }
    public sealed class WebViewNewWindowRequestedEventArgs : EventArgs
    {
        public global::System.Uri Uri { get; set; }
        public bool Handled { get; set; }
    }
    public sealed class WebViewUnsupportedUriSchemeIdentifiedEventArgs : EventArgs
    {
        public global::System.Uri Uri { get; set; }
        public bool Handled { get; set; }
    }
    public sealed class WebViewPermissionRequest { public void Deny() { } }
    public sealed class WebViewPermissionRequestedEventArgs : EventArgs
    {
        public WebViewPermissionRequest PermissionRequest { get; } = new WebViewPermissionRequest();
    }
    public sealed class WebView : Windows.UI.Xaml.FrameworkElement
    {
        public WebViewSettings Settings { get; } = new WebViewSettings();
        public global::System.Uri DocumentUri { get; private set; }
        public bool Stopped { get; private set; }
        public event Action<WebView, WebViewNavigationStartingEventArgs> NavigationStarting;
#pragma warning disable 67
        public event Action<WebView, WebViewNavigationCompletedEventArgs> NavigationCompleted;
        public event Action<WebView, WebViewDOMContentLoadedEventArgs> DOMContentLoaded;
        internal void RaiseDomLoaded(global::System.Uri uri = null) => DOMContentLoaded?.Invoke(this, new WebViewDOMContentLoadedEventArgs { Uri = uri ?? DocumentUri });
        public event Action<WebView, WebViewNavigationStartingEventArgs> FrameNavigationStarting;
        public event Action<WebView, WebViewNewWindowRequestedEventArgs> NewWindowRequested;
        public event Action<WebView, WebViewUnsupportedUriSchemeIdentifiedEventArgs> UnsupportedUriSchemeIdentified;
        public event Action<WebView, WebViewPermissionRequestedEventArgs> PermissionRequested;
#pragma warning restore 67
        public global::System.Uri BuildLocalStreamUri(string key, string path) => new global::System.Uri("ms-local-stream://reader_" + key + path);
        public void NavigateToLocalStreamUri(global::System.Uri uri, Windows.Web.IUriToStreamResolver resolver) { DocumentUri = uri; }
        public void NavigateToString(string content) { }
        public void Stop() { Stopped = true; }
        internal bool AllowsNavigation(global::System.Uri uri)
        {
            var args = new WebViewNavigationStartingEventArgs { Uri = uri };
            NavigationStarting?.Invoke(this, args);
            return !args.Cancel;
        }
    }
}

namespace Windows.UI.Xaml
{
    public sealed class DispatcherTimer
    {
        public global::System.TimeSpan Interval { get; set; }
#pragma warning disable 67
        public event global::System.EventHandler<object> Tick;
#pragma warning restore 67
        public void Start() { }
        public void Stop() { }
    }
}
