using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace GmailMobile.Services
{
    /// <summary>
    /// Managed diagnostics shared by App and the optional delivery services.
    /// Release has no logging overhead beyond the Enabled check. Debug writes
    /// to the Visual Studio Output window. DesktopDiagnostic also defines DEBUG
    /// (so Conditional Debug.WriteLine calls are retained) and writes a small
    /// persistent log because a constructor-time stowed exception can terminate
    /// the process before the debugger displays a managed exception.
    /// </summary>
    internal static class PlatformDiagnostics
    {
        private const string StartupLogFileName = "startup-diag.log";
        private const long MaxStartupLogBytes = 256 * 1024;
        private static readonly object LogGate = new object();
        private static int taskObserverInstalled;

        internal static readonly bool Enabled =
#if DEBUG || DESKTOP_DIAGNOSTIC
            true;
#else
            false;
#endif

        internal static void Step(string message)
        {
            if (!Enabled) return;
            WriteLine("GmailMobile startup: " + message);
        }

        /// <summary>
        /// Records the complete exception (including stack and nested errors),
        /// plus an explicit HRESULT for every inner exception. Logging failure
        /// is always contained and can never become the startup failure.
        /// </summary>
        internal static void Failure(string area, Exception error)
        {
            if (!Enabled || error == null) return;
            try
            {
                WriteLine("GmailMobile failure [" + area + "]: " +
                    error.GetType().FullName + ": " + error.Message +
                    " (HRESULT 0x" + error.HResult.ToString("X8") + ")");
                // A refused connection has a known endpoint and HRESULT. Avoid
                // synchronous file writes for each repeated async stack frame.
                if (error is ImapConnectionException) return;
                WriteLine(error.ToString());
                for (Exception inner = error.InnerException; inner != null; inner = inner.InnerException)
                {
                    WriteLine("GmailMobile failure [" + area + "] inner: " +
                        inner.GetType().FullName + ": " + inner.Message +
                        " (HRESULT 0x" + inner.HResult.ToString("X8") + ")");
                    WriteLine(inner.StackTrace ?? "<no stack>");
                }
            }
            catch (Exception)
            {
                // Diagnostics must never replace the original failure.
            }
        }

        internal static void WriteLine(string message)
        {
#if DEBUG
            try { Debug.WriteLine(message); }
            catch (Exception) { }
#endif
#if DESKTOP_DIAGNOSTIC
            try
            {
                lock (LogGate)
                {
                    string logPath = Path.Combine(
                        Windows.Storage.ApplicationData.Current.TemporaryFolder.Path,
                        StartupLogFileName);
                    if (File.Exists(logPath) && new FileInfo(logPath).Length > MaxStartupLogBytes)
                        File.Delete(logPath);
                    File.AppendAllText(logPath, message + Environment.NewLine);
                }
            }
            catch (Exception)
            {
                // The log sink must never fail startup or mask the original error.
            }
#endif
        }

        internal static void InstallTaskObserver()
        {
            if (!Enabled || Interlocked.Exchange(ref taskObserverInstalled, 1) != 0) return;
            try
            {
                TaskScheduler.UnobservedTaskException += (sender, args) =>
                {
                    Failure("unobserved task", args.Exception);
                    args.SetObserved();
                };
            }
            catch (Exception)
            {
                // Failure to install a diagnostic observer is not an app failure.
            }
        }
    }
}
