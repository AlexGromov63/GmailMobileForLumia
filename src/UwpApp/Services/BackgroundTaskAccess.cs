using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Background;
using Windows.Storage;

namespace GmailMobile.Services
{
    // Timer and socket registration start in parallel. Background access belongs
    // to the package, while each task can be enabled and refreshed independently.
    internal static class BackgroundTaskAccess
    {
        private const string AccessKey = "mail_background_access_package";
        private const string TaskPrefix = "mail_background_package_";
        private static readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);
        private static string requestedPackage;

        internal static async Task<BackgroundAccessStatus> RequestAsync()
        {
            await Gate.WaitAsync().ConfigureAwait(false);
            try
            {
                string package = null;
                bool refresh = false;
                try
                {
                    // FullName includes all four version components.
                    package = Package.Current.Id.FullName;
                    if (package != requestedPackage)
                    {
                        object previous;
                        var values = ApplicationData.Current.LocalSettings.Values;
                        if (values.TryGetValue(AccessKey, out previous))
                            refresh = !Equals(previous, package);
                        else
                        {
                            // Upgrade from a build predating package tracking.
                            foreach (var task in BackgroundTaskRegistration.AllTasks.Values)
                                if (task.Name == BackgroundSyncService.TaskName ||
                                    task.Name == BackgroundSyncService.RecoveryTaskName || task.Name == SocketBrokerService.TaskName)
                                    refresh = true;
                        }
                    }
                }
                catch (Exception ex)
                {
                    PlatformDiagnostics.Failure("Background access package lookup", ex);
                    package = null;
                }

                if (refresh)
                {
                    try { BackgroundExecutionManager.RemoveAccess(); }
                    catch (Exception ex) { PlatformDiagnostics.Failure("Background access refresh", ex); }
                }
                var access = await BackgroundExecutionManager.RequestAccessAsync().AsTask().ConfigureAwait(false);
                if (package != null && requestedPackage != package)
                {
                    requestedPackage = package;
                    WriteMarker(AccessKey, package);
                }
                return access;
            }
            finally { Gate.Release(); }
        }

        internal static bool NeedsRefresh(string taskName)
        {
            try
            {
                object previous;
                return !ApplicationData.Current.LocalSettings.Values.TryGetValue(TaskPrefix + taskName, out previous)
                    || !Equals(previous, Package.Current.Id.FullName);
            }
            catch (Exception) { return false; } // Preserve usable registrations during storage outages.
        }

        internal static void Registered(string taskName)
        {
            if (requestedPackage != null) WriteMarker(TaskPrefix + taskName, requestedPackage);
        }

        private static void WriteMarker(string key, string value)
        {
            try { ApplicationData.Current.LocalSettings.Values[key] = value; }
            catch (Exception ex) { PlatformDiagnostics.Failure("Background registration marker", ex); }
        }
    }
}
