using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.UI;
using Windows.UI.Xaml.Controls;
using GmailMobile.Helpers;
using GmailMobile.Localization;
using GmailMobile.Models;
using GmailMobile.Services;

namespace GmailMobile.ViewModels
{
    public class MainPageViewModel : INotifyPropertyChanged
    {
        private readonly Windows.UI.Core.CoreDispatcher _dispatcher =
            Windows.UI.Core.CoreWindow.GetForCurrentThread()?.Dispatcher;
        private readonly ObservableCollection<Email> _folderEmails = new ObservableCollection<Email>();
        private ObservableCollection<Email> _emails = new ObservableCollection<Email>();
        public ObservableCollection<Email> Emails
        {
            get => _emails;
            set
            {
                if (value == null || ReferenceEquals(_emails, value)) return;
                _emails = value;
                if (ShowCategories) SelectedCategory?.SetEmails(value);
                OnPropertyChanged();
                NotifyEmptyState();
            }
        }

        private void SetActiveEmails(ObservableCollection<Email> value)
        {
            if (ReferenceEquals(_emails, value)) return;
            _emails = value;
            OnPropertyChanged(nameof(Emails));
            NotifyEmptyState();
        }

        private static void ReplaceEmailRows(ObservableCollection<Email> target,
            IList<Email> rows)
        {
            // Collection identity is part of the ListView's scroll state. Merge
            // by stable ID so KeepItemsInView sees actual inserts/deletes rather
            // than a different message replacing every realized index.
            var wanted = new HashSet<string>(rows.Select(row => row.Id));
            for (int i = target.Count - 1; i >= 0; i--)
                if (!wanted.Contains(target[i].Id)) target.RemoveAt(i);
            for (int i = 0; i < rows.Count; i++)
            {
                int current = i;
                while (current < target.Count && target[current].Id != rows[i].Id) current++;
                if (current == target.Count) target.Insert(i, rows[i]);
                else
                {
                    if (current != i) target.Move(current, i);
                    if (!ReferenceEquals(target[i], rows[i])) target[i] = rows[i];
                }
            }
            while (target.Count > rows.Count) target.RemoveAt(target.Count - 1);
        }

        private string _lastError;
        public string LastError
        {
            get => _lastError;
            private set
            {
                _lastError = value;
                OnPropertyChanged();
                NotifyEmptyState();
            }
        }

        private bool _isLoading;
        public bool IsLoading
        {
            get => _isLoading;
            private set
            {
                _isLoading = value;
                OnPropertyChanged();
                RefreshCommand.RaiseCanExecuteChanged();
                LoadMoreCommand.RaiseCanExecuteChanged();
                SignInOutCommand.RaiseCanExecuteChanged();
                AddAccountCommand?.RaiseCanExecuteChanged();
                NotifyEmptyState();
            }
        }

        public bool ShowEmptyState => !IsLoading && Emails.Count == 0;

        public string EmptyStateTitle
        {
            get
            {
                var strings = AppStrings.Current;
                // A cold authoritative vault failure is not an ordinary
                // signed-out mailbox: keep the retryable credential-store
                // error ahead of the normal sign-in prompt.
                if (AuthService.CredentialStoreUnavailable)
                    return strings.CredentialStoreUnavailable;
                if (!AuthService.IsAuthenticated) return strings.SignInToGmail;
                var folder = SelectedFolder?.Name ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(LastError))
                    return (strings.CouldNotLoad + " " + folder).Trim();
                if (ShowCategories && SelectedCategory != null)
                    return strings.NoMessagesCategory;
                return (strings.NoMessagesIn + " " + folder).Trim();
            }
        }

        public string EmptyStateMessage
        {
            get
            {
                var strings = AppStrings.Current;
                if (AuthService.CredentialStoreUnavailable) return strings.ErrorHint;
                if (!AuthService.IsAuthenticated) return strings.SignInPrompt;
                if (!string.IsNullOrWhiteSpace(LastError)) return strings.ErrorHint;
                if (ShowCategories && SelectedCategory != null)
                    return strings.CategoryEmptyHint;
                return strings.NewMessagesHere;
            }
        }

        private void NotifyEmptyState()
        {
            OnPropertyChanged(nameof(ShowEmptyState));
            OnPropertyChanged(nameof(EmptyStateTitle));
            OnPropertyChanged(nameof(EmptyStateMessage));
        }

        // Folder and category objects keep their identity when the language
        // changes, so the selected item survives without reloading the page.
        public ObservableCollection<MailFolder> Folders { get; } =
            new ObservableCollection<MailFolder>();

        public ObservableCollection<MailCategory> Categories { get; } =
            new ObservableCollection<MailCategory>();

        private MailCategory _selectedCategory;
        public MailCategory SelectedCategory
        {
            get => _selectedCategory;
            set
            {
                if (value == null || _selectedCategory == value) return;
                if (_isPrefetchLoading || _dirtyMailboxes.Count > 0) _queueAfterLoad = true;
                _prefetchCancelled = true;
                SaveCurrentMailbox();
                QueuePersistCurrentMailbox();
                _selectedCategory = value;
                OnPropertyChanged();
                SwitchMailbox();
            }
        }

        public bool ShowCategories => SelectedFolder?.Id == "INBOX";
        public bool ShowFolder => !ShowCategories;

        private MailFolder _selectedFolder;
        public MailFolder SelectedFolder
        {
            get => _selectedFolder;
            set
            {
                if (value == null || _selectedFolder == value) return;
                if (_isPrefetchLoading || _dirtyMailboxes.Count > 0) _queueAfterLoad = true;
                _prefetchCancelled = true;
                SaveCurrentMailbox();
                QueuePersistCurrentMailbox();
                _selectedFolder = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ShowCategories));
                OnPropertyChanged(nameof(ShowFolder));
                SwitchMailbox();
            }
        }

        public string AccountSubtitle => AuthService.Current?.Address ?? AppStrings.Current.SignInToGmail;
        public bool CanCompose => AuthService.IsAuthenticated;
        public string SignInOutText => AuthService.IsAuthenticated
            ? AppStrings.Current.SignOut
            : AppStrings.Current.SignIn;
        public bool ShowAccountPicker => AuthService.IsAuthenticated;
        public bool ShowSignInSubtitle => !AuthService.IsAuthenticated;
        // A mailbox load must not block the picker: selecting another account
        // is how an obsolete load gets cancelled. Only an in-flight switch or
        // add-account sign-in disables it, and the finally blocks re-enable it.
        public bool CanChangeAccount => AuthService.IsAuthenticated &&
            !_isSwitchingAccount && !_isAddingAccount;

        public ObservableCollection<SavedAccountSummary> SavedAccounts { get; } =
            new ObservableCollection<SavedAccountSummary>();

        private SavedAccountSummary _selectedAccount;
        private bool _updatingAccountSelection;
        private bool _isSwitchingAccount;
        private bool _isAddingAccount;

        public SavedAccountSummary SelectedAccount
        {
            get => _selectedAccount;
            set
            {
                if (ReferenceEquals(_selectedAccount, value)) return;
                if (_updatingAccountSelection)
                {
                    // Programmatic refresh (including the transient null
                    // selection while the list is rebuilt) never switches.
                    _selectedAccount = value;
                    OnPropertyChanged();
                    return;
                }
                if (value == null || string.IsNullOrEmpty(value.Key) ||
                    _isSwitchingAccount || _isAddingAccount)
                {
                    RefreshSavedAccounts();
                    return;
                }
                SavedAccountSummary canonical = null;
                foreach (var account in AuthService.SavedAccounts)
                {
                    if (account.Key == value.Key)
                    {
                        canonical = account;
                        break;
                    }
                }
                var current = AuthService.Current;
                if (canonical == null || current == null || canonical.Key == current.Key)
                {
                    // Unknown, signed-out, or same-account selection: align
                    // to the canonical saved summary without switching.
                    RefreshSavedAccounts();
                    return;
                }
                RefreshSavedAccounts();
                SavedAccountSummary local = null;
                foreach (var account in SavedAccounts)
                {
                    if (account.Key == canonical.Key)
                    {
                        local = account;
                        break;
                    }
                }
                if (local == null)
                {
                    RefreshSavedAccounts();
                    return;
                }
                _selectedAccount = local;
                OnPropertyChanged();
                PersistCurrentAccountForSwitch();
                _ = SwitchToAccountAsync(canonical.Address);
            }
        }

        private void PersistCurrentAccountForSwitch()
        {
            if (!ReferenceEquals(_cacheAccount, AuthService.Current)) return;
            SaveCurrentMailbox(false);
            QueuePersistAllMailboxes();
        }

        private void RefreshSavedAccounts()
        {
            var fresh = AuthService.SavedAccounts;
            bool unchanged = fresh.Count == SavedAccounts.Count;
            if (unchanged)
            {
                for (int i = 0; i < fresh.Count; i++)
                {
                    if (fresh[i].Key != SavedAccounts[i].Key ||
                        fresh[i].Address != SavedAccounts[i].Address ||
                        fresh[i].IsCurrent != SavedAccounts[i].IsCurrent)
                    {
                        unchanged = false;
                        break;
                    }
                }
            }
            if (unchanged)
            {
                SavedAccountSummary currentLocal = null;
                foreach (var account in SavedAccounts)
                {
                    if (account.IsCurrent)
                    {
                        currentLocal = account;
                        break;
                    }
                }
                if (!ReferenceEquals(_selectedAccount, currentLocal))
                {
                    _selectedAccount = currentLocal;
                    OnPropertyChanged(nameof(SelectedAccount));
                }
                OnPropertyChanged(nameof(ShowAccountPicker));
                OnPropertyChanged(nameof(ShowSignInSubtitle));
                OnPropertyChanged(nameof(CanChangeAccount));
                return;
            }
            _updatingAccountSelection = true;
            try
            {
                SavedAccounts.Clear();
                SavedAccountSummary currentLocal = null;
                foreach (var account in fresh)
                {
                    SavedAccounts.Add(account);
                    if (account.IsCurrent) currentLocal = account;
                }
                _selectedAccount = currentLocal;
                OnPropertyChanged(nameof(SavedAccounts));
                OnPropertyChanged(nameof(SelectedAccount));
            }
            finally
            {
                _updatingAccountSelection = false;
            }
            OnPropertyChanged(nameof(ShowAccountPicker));
            OnPropertyChanged(nameof(ShowSignInSubtitle));
            OnPropertyChanged(nameof(CanChangeAccount));
        }

        public RelayCommand RefreshCommand { get; }
        public RelayCommand LoadMoreCommand { get; }
        private bool _hasMore;
        public bool HasMore
        {
            get => _hasMore;
            private set
            {
                _hasMore = value;
                if (ShowCategories && SelectedCategory != null) SelectedCategory.HasMore = value;
                OnPropertyChanged();
                LoadMoreCommand.RaiseCanExecuteChanged();
            }
        }

        private string _cursor;
        private Email[] _firstPageEmails = new Email[0];
        private string _firstPageCursor;
        private bool _firstPageHasMore;
        private string _uidValidity;
        private bool _dirty;
        // A live inbox event may arrive while Reader/Settings owns the frame.
        // Keep an explicit selected-mailbox marker so Activate/RefreshIfStale
        // refreshes immediately instead of waiting for the five-minute age.
        private bool _pendingInboxDirty;
        private string[] _purgedIds = new string[0];
        private MailAccount _cacheAccount;

        private sealed class RestoreScrollState
        {
            internal string AnchorId;
            internal double Top;
            internal double Offset;
        }

        private sealed class CachedMailbox
        {
            internal Email[] Emails = new Email[0];
            internal Email[] FirstPageEmails = new Email[0];
            internal string Cursor;
            internal bool HasMore;
            internal string FirstPageCursor;
            internal bool FirstPageHasMore;
            internal string UidValidity;
            internal string[] PurgedIds = new string[0];
            internal DateTime Loaded;
            internal long Revision;
            internal bool Dirty;
        }

        private readonly Dictionary<string, CachedMailbox> _cache =
            new Dictionary<string, CachedMailbox>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _folderValidity =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly HashSet<string> _dirtyMailboxes = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _restoredMailboxes = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, RestoreEntry> _restoreEntries =
            new Dictionary<string, RestoreEntry>(StringComparer.Ordinal);
        private readonly Dictionary<string, long> _cacheGenerations =
            new Dictionary<string, long>(StringComparer.Ordinal);
        private readonly Dictionary<string, Task> _cacheWrites =
            new Dictionary<string, Task>(StringComparer.Ordinal);
        private Task _otherCategoriesRestore;
        private long _generationCounter;
        private long _activeLoadGeneration;

        // Result of one mailbox restore attempt. Mailbox is non-null only
        // when a cached snapshot was read and applied; TransientFailure marks
        // a disk read that failed transiently and must stay retryable for the
        // session instead of becoming a permanent miss.
        private sealed class RestoreOutcome
        {
            internal CachedMailbox Mailbox;
            internal bool TransientFailure;
        }

        // Identity for the registered restore of one mailbox key. A newer
        // restore or an account switch may replace it; finalization never
        // clobbers a newer registration.
        private sealed class RestoreEntry
        {
            internal readonly object Identity = new object();
            internal Task<RestoreOutcome> Task;
        }

        private string CurrentCategoryId => ShowCategories ? SelectedCategory?.Id : null;
        private string MailboxKey => KeyFor(SelectedFolder?.Id, CurrentCategoryId);
        private static string KeyFor(string folder, string category) => folder + "/" + category;

        private static bool IsStale(DateTime loaded) => DateTime.UtcNow - loaded > StaleAfter;
        private bool NeedsRefresh(string key, CachedMailbox cached) => cached == null || cached.Dirty ||
            _dirtyMailboxes.Contains(key) || cached.Revision != EmailService.Revision || IsStale(cached.Loaded);

        private long NextCacheGeneration(string key)
        {
            long generation = ++_generationCounter;
            _cacheGenerations[key] = generation;
            return generation;
        }

        private bool IsCurrentCacheGeneration(string key, long generation, MailAccount account) =>
            ReferenceEquals(account, AuthService.Current) && ReferenceEquals(account, _cacheAccount) &&
            _cacheGenerations.TryGetValue(key, out long current) && current == generation;

        private void CheckCacheAccount()
        {
            if (ReferenceEquals(_cacheAccount, AuthService.Current)) return;
            _cacheAccount = AuthService.Current;
            _activeLoadGeneration = ++_generationCounter;
            _prefetchStarted = false;
            _prefetchCancelled = false;
            _queueAfterLoad = false;
            _reloadWhenIdle = false;
            OnPropertyChanged(nameof(AccountSubtitle));
            _cache.Clear();
            _folderValidity.Clear();
            _dirtyMailboxes.Clear();
            _restoredMailboxes.Clear();
            _restoreEntries.Clear();
            _cacheGenerations.Clear();
            _otherCategoriesRestore = null;
            foreach (var category in Categories)
            {
                category.Emails.Clear();
                category.HasMore = false;
                category.ResetScrollPosition();
            }
            _folderEmails.Clear();
            Emails.Clear();
            ResetActiveMetadata();
            RefreshSavedAccounts();
        }

        private void ResetActiveMetadata()
        {
            _cursor = null;
            _firstPageEmails = new Email[0];
            _firstPageCursor = null;
            _firstPageHasMore = false;
            _uidValidity = null;
            _dirty = false;
            _purgedIds = new string[0];
            HasMore = false;
            _lastLoadedUtc = null;
        }

        private void SaveCurrentMailbox(bool leaving = true)
        {
            if (!_lastLoadedUtc.HasValue || !ReferenceEquals(_cacheAccount, AuthService.Current)) return;
            // Older pages are session-only. Inactive mailboxes retain at most
            // 100 rows, while disk always receives FirstPageEmails (25 maximum).
            var rows = Emails.Take(100).ToArray();
            bool trimmed = Emails.Count > rows.Length;
            string key = MailboxKey;
            bool dirty = _dirty || _dirtyMailboxes.Contains(key);
            _cache[key] = new CachedMailbox
            {
                Emails = rows,
                FirstPageEmails = (_firstPageEmails ?? new Email[0]).Take(PreviewCacheService.PreviewLimit).ToArray(),
                Cursor = trimmed && rows.Length > 0 ? rows[rows.Length - 1].Id : _cursor,
                HasMore = trimmed || HasMore,
                FirstPageCursor = _firstPageCursor,
                FirstPageHasMore = _firstPageHasMore,
                UidValidity = _uidValidity,
                PurgedIds = _purgedIds ?? new string[0],
                Loaded = _lastLoadedUtc.Value,
                Revision = _revision,
                Dirty = dirty
            };
            NextCacheGeneration(key);
            if (dirty) _dirtyMailboxes.Add(key);
            if (leaving && trimmed)
            {
                // The active continuation must match the retained session rows,
                // not the deeper cursor that was valid before deactivation.
                _cursor = rows[rows.Length - 1].Id;
                HasMore = true;
            }
            if (ShowCategories && SelectedCategory != null)
            {
                if (leaving)
                {
                    bool anchorRetained = string.IsNullOrEmpty(SelectedCategory.ScrollAnchorId) ||
                        rows.Any(row => row.Id == SelectedCategory.ScrollAnchorId);
                    while (SelectedCategory.Emails.Count > 100)
                        SelectedCategory.Emails.RemoveAt(SelectedCategory.Emails.Count - 1);
                    if (!anchorRetained) SelectedCategory.ResetScrollPosition();
                }
                SelectedCategory.HasMore = leaving ? trimmed || HasMore : HasMore;
            }
            else if (leaving)
            {
                // Non-INBOX folders use one stable collection too. Apply the
                // same session bound on folder switches and deactivation.
                while (_folderEmails.Count > 100) _folderEmails.RemoveAt(_folderEmails.Count - 1);
            }
        }

        private void ApplyCachedMailbox(CachedMailbox cached, ObservableCollection<Email> target)
        {
            foreach (var row in cached.Emails) row.RefreshLanguage();
            ReplaceEmailRows(target, cached.Emails);
            _cursor = cached.Cursor;
            HasMore = cached.HasMore;
            _firstPageEmails = cached.FirstPageEmails ?? new Email[0];
            _firstPageCursor = cached.FirstPageCursor;
            _firstPageHasMore = cached.FirstPageHasMore;
            _uidValidity = cached.UidValidity;
            _purgedIds = cached.PurgedIds ?? new string[0];
            _lastLoadedUtc = cached.Loaded;
            _revision = cached.Revision;
            _dirty = cached.Dirty || _dirtyMailboxes.Contains(MailboxKey);
        }

        private void SwitchMailbox()
        {
            _switchingMailbox = true;
            try
            {
                CheckCacheAccount();
                CancelLoad();
                _activeLoadGeneration = ++_generationCounter;
                LastError = null;
                ResetActiveMetadata();
                var target = ShowCategories && SelectedCategory != null
                    ? SelectedCategory.Emails : _folderEmails;
                SetActiveEmails(target);
                if (_cache.TryGetValue(MailboxKey, out CachedMailbox cached))
                {
                    ApplyCachedMailbox(cached, target);
                    _reloadWhenIdle = false;
                    if (_isActive && NeedsRefresh(MailboxKey, cached)) _ = LoadMailboxAsync(false);
                }
                else
                {
                    // Do not clear visible rows here. A disk snapshot or the last
                    // successful in-memory result remains useful during an offline
                    // refresh; only a successful server response reconciles it.
                    if (_isActive) _ = LoadMailboxAsync(false);
                }
            }
            finally
            {
                _switchingMailbox = false;
            }
            // Cancellation callbacks can complete inline on portable runtimes.
            // Never let such a callback start the background queue in the middle
            // of the selection transition; the selected mailbox goes first.
            StartPendingMailboxWork();
            NotifyEmptyState();
        }

        public void SwitchCategory(int direction)
        {
            if (!ShowCategories || Categories.Count == 0 || direction == 0) return;
            int index = Categories.IndexOf(SelectedCategory);
            SelectedCategory = Categories[(index + (direction > 0 ? 1 : -1) + Categories.Count) % Categories.Count];
        }
        public RelayCommand SignInOutCommand { get; }
        public RelayCommand AddAccountCommand { get; }

        private static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(5);
        private bool _subscribed;
        private bool _isActive;
        private string _appliedLanguage;
        private DateTime? _lastLoadedUtc;
        private long _revision;
        private CancellationTokenSource _loadCancellation;
        private bool _reloadWhenIdle;
        private bool _queueAfterLoad;
        private bool _prefetchStarted;
        private bool _prefetchCancelled;
        private bool _isPrefetchLoading;
        private bool _switchingMailbox;

        public MainPageViewModel()
        {
            Folders.Add(new MailFolder("INBOX", Symbol.Mail));
            Folders.Add(new MailFolder("SENT", Symbol.Send));
            Folders.Add(new MailFolder("DRAFTS", Symbol.Edit));
            Folders.Add(new MailFolder("TRASH", Symbol.Delete));
            _selectedFolder = Folders[0];

            Categories.Add(new MailCategory("primary", Symbol.Mail, Color.FromArgb(255, 234, 67, 53)));
            Categories.Add(new MailCategory("social", Symbol.People, Color.FromArgb(255, 66, 133, 244)));
            Categories.Add(new MailCategory("promotions", Symbol.Tag, Color.FromArgb(255, 52, 168, 83)));
            Categories.Add(new MailCategory("updates", Symbol.Important, Color.FromArgb(255, 249, 171, 0)));
            Categories.Add(new MailCategory("forums", Symbol.Message, Color.FromArgb(255, 161, 66, 244)));
            _selectedCategory = Categories[0];
            _emails = Categories[0].Emails;

            LoadMoreCommand = new RelayCommand(async () => await LoadMoreAsync(),
                () => _isActive && !IsLoading && HasMore && AuthService.IsAuthenticated);
            foreach (var category in Categories) category.LoadMoreCommand = LoadMoreCommand;
            RefreshCommand = new RelayCommand(async () => await LoadEmailsAsync(), () => !IsLoading);
            SignInOutCommand = new RelayCommand(async () => await SignInOrOutAsync(),
                () => !IsLoading && !_isSwitchingAccount && !_isAddingAccount);
            AddAccountCommand = new RelayCommand(async () => await AddAccountAsync(),
                () => AuthService.IsAuthenticated && !IsLoading &&
                    !_isSwitchingAccount && !_isAddingAccount);
            RefreshSavedAccounts();
        }

        /// <summary>Called from MainPage.OnNavigatedTo.</summary>
        public void Activate()
        {
            _isActive = true;
            CheckCacheAccount();
            ApplyLanguageIfNeeded();
            if (!_subscribed)
            {
                AppStrings.Current.LanguageChanged += OnLanguageChanged;
                AuthService.AuthChanged += OnAuthChanged;
                EmailService.EmailChanged += OnEmailChanged;
                _subscribed = true;
            }
            // Accounts may have been added, removed, or rejected while this
            // page was inactive (AuthChanged was not subscribed then).
            RefreshSavedAccounts();

            // Language changes update cached rows locally, including offline.
            // Returning from a page refreshes only stale or changed mailboxes.
            RefreshIfStale();
        }

        /// <summary>Called from MainPage.OnNavigatedFrom: unhooks events (no leaks).</summary>
        public void Deactivate()
        {
            SaveCurrentMailbox(true);
            QueuePersistAllMailboxes();
            _isActive = false;
            _activeLoadGeneration = ++_generationCounter;
            CancelLoad();
            if (_subscribed)
            {
                AppStrings.Current.LanguageChanged -= OnLanguageChanged;
                AuthService.AuthChanged -= OnAuthChanged;
                EmailService.EmailChanged -= OnEmailChanged;
                _subscribed = false;
            }
        }

        private void RunOnUi(Action action)
        {
            if (_dispatcher == null || _dispatcher.HasThreadAccess) { action(); return; }
            _ = _dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal,
                () => { if (_isActive) action(); });
        }

        private void OnAuthChanged(object sender, AuthChangedEventArgs args) => RunOnUi(() =>
        {
            if (!_isActive) return;
            RefreshSavedAccounts();
            if (ReferenceEquals(_cacheAccount, AuthService.Current)) return;
            // Rejection/fallback and external account switches may arrive on an
            // IMAP worker. Cancel old-account work before clearing its rows.
            CancelLoad();
            CheckCacheAccount();
            LastError = null;
            OnPropertyChanged(nameof(SignInOutText));
            OnPropertyChanged(nameof(CanCompose));
            if (AuthService.Current != null)
            {
                if (IsLoading) _reloadWhenIdle = true;
                else _ = LoadMailboxAsync(false);
            }
        });

        private void CancelLoad()
        {
            // Keep the canceled source in place until its finally block runs.
            // If a replacement load owns _loadCancellation, the obsolete finally
            // must not clear the replacement's busy state or start another load.
            _loadCancellation?.Cancel();
        }

        private MailCategory CategoryFor(string folder, string category) =>
            folder == "INBOX" && category != null
                ? Categories.FirstOrDefault(item => item.Id == category) : null;

        private Task<RestoreOutcome> EnsureMailboxRestoredAsync(MailAccount account,
            string folder, string category, ObservableCollection<Email> target)
        {
            string key = KeyFor(folder, category);
            if (_cache.TryGetValue(key, out CachedMailbox existing))
                return Task.FromResult(new RestoreOutcome { Mailbox = existing });
            if (_restoreEntries.TryGetValue(key, out RestoreEntry pending)) return pending.Task;
            if (_restoredMailboxes.Contains(key))
                return Task.FromResult(new RestoreOutcome());

            long generation = NextCacheGeneration(key);
            _restoredMailboxes.Add(key);
            var categoryObject = CategoryFor(folder, category);
            var scroll = categoryObject == null ? null : new RestoreScrollState
            {
                AnchorId = categoryObject.ScrollAnchorId,
                Top = categoryObject.ScrollAnchorTop,
                Offset = categoryObject.ScrollVerticalOffset
            };
            var entry = new RestoreEntry();
            _restoreEntries[key] = entry;
            entry.Task = FinalizeRestoreAsync(key, entry.Identity,
                RestoreMailboxAsync(account, folder, category, target,
                    generation, _activeLoadGeneration, scroll));
            return entry.Task;
        }

        // Completes one registered restore and finalizes its bookkeeping as
        // part of the returned task, so the next selection/switch
        // deterministically sees whether the mailbox may be restored again. A
        // transient disk failure releases the restore marker (the mailbox
        // becomes retryable); a clean miss keeps it for the session.
        private async Task<RestoreOutcome> FinalizeRestoreAsync(string key, object identity,
            Task<RestoreOutcome> restore)
        {
            RestoreOutcome outcome;
            try { outcome = await restore; }
            catch (Exception) { outcome = new RestoreOutcome { TransientFailure = true }; }
            if (_restoreEntries.TryGetValue(key, out RestoreEntry current) &&
                ReferenceEquals(current.Identity, identity))
            {
                if (outcome.TransientFailure) _restoredMailboxes.Remove(key);
                _restoreEntries.Remove(key);
            }
            return outcome;
        }

        private async Task<RestoreOutcome> RestoreMailboxAsync(MailAccount account,
            string folder, string category, ObservableCollection<Email> target,
            long generation, long selectionGeneration, RestoreScrollState scroll)
        {
            string key = KeyFor(folder, category);
            try
            {
                _folderValidity.TryGetValue(folder, out string expectedValidity);
                PreviewCacheRead read = await PreviewCacheService.LoadWithStatusAsync(
                    account.Key, folder, category, expectedValidity);
                if (read.Status == PreviewCacheLoadStatus.Error)
                {
                    // One transient storage failure must never become a
                    // permanent miss: finalization releases the restore marker
                    // so the next selection/switch retries the disk read.
                    return new RestoreOutcome { TransientFailure = true };
                }
                if (read.Status != PreviewCacheLoadStatus.Loaded || read.Snapshot == null)
                    return new RestoreOutcome();
                PreviewCacheSnapshot snapshot = read.Snapshot;
                // Account/folder/selection changes reject both payload and scroll.
                if (selectionGeneration != _activeLoadGeneration ||
                    !ReferenceEquals(account, AuthService.Current) ||
                    !ReferenceEquals(account, _cacheAccount)) return new RestoreOutcome();
                _folderValidity.TryGetValue(folder, out string currentValidity);
                string requiredValidity = currentValidity ?? expectedValidity;
                if (!string.IsNullOrEmpty(requiredValidity) &&
                    !string.IsNullOrEmpty(snapshot.UidValidity) &&
                    requiredValidity != snapshot.UidValidity) return new RestoreOutcome();

                var categoryObject = CategoryFor(folder, category);
                bool userPositionUnchanged = categoryObject == null || scroll == null ||
                    (categoryObject.ScrollAnchorId == scroll.AnchorId &&
                     categoryObject.ScrollAnchorTop.Equals(scroll.Top) &&
                     categoryObject.ScrollVerticalOffset.Equals(scroll.Offset));
                bool applyPayload = IsCurrentCacheGeneration(key, generation, account);
                if (!applyPayload)
                {
                    // A faster network commit made the row payload obsolete, but
                    // the independent scroll metadata is still useful when its
                    // anchor exists in the current server rows and the user has
                    // not manually scrolled or switched mailbox in the meantime.
                    if (userPositionUnchanged && categoryObject != null &&
                        !string.IsNullOrEmpty(snapshot.ScrollAnchorId) &&
                        target.Any(row => row.Id == snapshot.ScrollAnchorId))
                    {
                        categoryObject.ScrollAnchorId = snapshot.ScrollAnchorId;
                        categoryObject.ScrollAnchorTop = snapshot.ScrollAnchorTop;
                        categoryObject.ScrollVerticalOffset = snapshot.ScrollVerticalOffset;
                    }
                    return new RestoreOutcome();
                }

                var serverRows = (snapshot.Emails ?? new Email[0])
                    .Take(PreviewCacheService.PreviewLimit).ToArray();
                var purgedIds = (snapshot.PurgedIds ?? new string[0])
                    .Distinct(StringComparer.Ordinal).ToArray();
                var purged = new HashSet<string>(purgedIds, StringComparer.Ordinal);
                var rows = serverRows.Where(row => !purged.Contains(row.Id)).ToArray();
                if (!string.IsNullOrEmpty(snapshot.UidValidity))
                    _folderValidity[folder] = snapshot.UidValidity;
                var cached = new CachedMailbox
                {
                    Emails = rows,
                    FirstPageEmails = serverRows,
                    PurgedIds = purgedIds,
                    Cursor = snapshot.FirstPageCursor,
                    HasMore = snapshot.HasMore,
                    FirstPageCursor = snapshot.FirstPageCursor,
                    FirstPageHasMore = snapshot.HasMore,
                    UidValidity = snapshot.UidValidity,
                    Loaded = snapshot.LastSuccessfulSyncUtc,
                    Revision = EmailService.Revision,
                    Dirty = snapshot.NeedsReconciliation || _dirtyMailboxes.Contains(key)
                };
                _cache[key] = cached;
                ReplaceEmailRows(target, rows);
                if (categoryObject != null)
                {
                    categoryObject.HasMore = cached.HasMore;
                    if (userPositionUnchanged)
                    {
                        if (!string.IsNullOrEmpty(snapshot.ScrollAnchorId) &&
                            rows.Any(row => row.Id == snapshot.ScrollAnchorId))
                        {
                            categoryObject.ScrollAnchorId = snapshot.ScrollAnchorId;
                            categoryObject.ScrollAnchorTop = snapshot.ScrollAnchorTop;
                            categoryObject.ScrollVerticalOffset = snapshot.ScrollVerticalOffset;
                        }
                        else categoryObject.ResetScrollPosition();
                    }
                }
                if (folder == SelectedFolder?.Id && category == CurrentCategoryId)
                    ApplyCachedMailbox(cached, target);
                return new RestoreOutcome { Mailbox = cached };
            }
            catch (Exception ex)
            {
                // Cache I/O and malformed data are always best-effort; record
                // the failure for attribution and keep the mailbox retryable.
                PlatformDiagnostics.Failure("preview restore", ex);
                return new RestoreOutcome { TransientFailure = true };
            }
        }

        private void StartOtherCategoryRestore(MailAccount account,
            Task<RestoreOutcome> selectedRestore)
        {
            if (_otherCategoriesRestore == null || _otherCategoriesRestore.IsCompleted)
                _otherCategoriesRestore = RestoreOtherCategoriesAsync(account, selectedRestore);
        }

        private async Task RestoreOtherCategoriesAsync(MailAccount account,
            Task<RestoreOutcome> selectedRestore)
        {
            // The active read always precedes every speculative read. Network
            // refresh runs independently, so stuck cache I/O cannot block IMAP.
            try { await selectedRestore; }
            catch (Exception) { }
            while (true)
            {
                if (!ReferenceEquals(account, AuthService.Current) ||
                    !ReferenceEquals(account, _cacheAccount)) return;
                if (ShowCategories && SelectedCategory != null &&
                    _restoreEntries.TryGetValue(KeyFor("INBOX", SelectedCategory.Id),
                        out RestoreEntry selectedPending))
                {
                    // A Pivot change may install a new selected read while this
                    // loop is running. Finish it before any other category read.
                    try { await selectedPending.Task; }
                    catch (Exception) { }
                    continue;
                }
                MailCategory target = null;
                if (ShowCategories && SelectedCategory != null)
                {
                    string selectedKey = KeyFor("INBOX", SelectedCategory.Id);
                    if (!_cache.ContainsKey(selectedKey) && !_restoredMailboxes.Contains(selectedKey))
                        target = SelectedCategory;
                }
                if (target == null)
                    target = Categories.FirstOrDefault(category =>
                    {
                        string key = KeyFor("INBOX", category.Id);
                        return !_cache.ContainsKey(key) && !_restoredMailboxes.Contains(key);
                    });
                if (target == null) return;
                RestoreOutcome outcome = await EnsureMailboxRestoredAsync(
                    account, "INBOX", target.Id, target.Emails);
                if (outcome != null && outcome.TransientFailure)
                {
                    // Stop instead of hot-looping on a failing disk; the next
                    // selection/switch restarts the speculative restores.
                    return;
                }
            }
        }

        /// <summary>
        /// Called by the view after its first selected category has completed a
        /// layout pass. Loading alone is not enough: speculative work must not
        /// delay the first usable list on a low-memory phone.
        /// </summary>
        public void NotifyMailboxRendered()
        {
            if (_prefetchStarted || _prefetchCancelled || !_isActive || IsLoading ||
                !AuthService.IsAuthenticated || SelectedFolder?.Id != "INBOX" ||
                !ShowCategories || SelectedCategory == null || !_lastLoadedUtc.HasValue ||
                LastError != null || _revision != EmailService.Revision) return;
            _prefetchStarted = true;
            _ = PrefetchCategoriesAsync(SelectedCategory, _cacheAccount);
        }

        private bool CanContinuePrefetch(MailCategory initial, MailAccount account) =>
            _isActive && !_prefetchCancelled && ReferenceEquals(SelectedCategory, initial) &&
            ShowCategories && SelectedFolder?.Id == "INBOX" &&
            ReferenceEquals(account, AuthService.Current) && ReferenceEquals(account, _cacheAccount);

        private async Task PrefetchCategoriesAsync(MailCategory initial, MailAccount account)
        {
            var queue = Categories.Where(category => !ReferenceEquals(category, initial)).ToArray();
            var cancellation = new CancellationTokenSource();
            _loadCancellation = cancellation;
            _isPrefetchLoading = true;
            IsLoading = true;
            MailCategory current = null;
            try
            {
                foreach (var target in queue)
                {
                    current = target;
                    cancellation.Token.ThrowIfCancellationRequested();
                    if (!CanContinuePrefetch(initial, account)) return;
                    string key = KeyFor("INBOX", target.Id);
                    RestoreOutcome restored = await EnsureMailboxRestoredAsync(
                        account, "INBOX", target.Id, target.Emails);
                    CachedMailbox cached = restored == null ? null : restored.Mailbox;
                    cancellation.Token.ThrowIfCancellationRequested();
                    if (!CanContinuePrefetch(initial, account)) return;
                    if (!NeedsRefresh(key, cached)) continue;

                    long revision = EmailService.Revision;
                    // GetMailboxPageAsync has a 25-row ceiling and fetches only
                    // preview snippets. Await each request before opening the next.
                    var result = await EmailService.GetMailboxPageAsync(
                        "INBOX", target.Id, null, cancellation.Token);
                    cancellation.Token.ThrowIfCancellationRequested();
                    if (!CanContinuePrefetch(initial, account) || revision != EmailService.Revision) return;
                    await CommitFirstPageAsync(account, "INBOX", target.Id, target.Emails,
                        result, revision, false, () => CanContinuePrefetch(initial, account) &&
                            revision == EmailService.Revision);
                }
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (Exception)
            {
                // Keep the previous cache and retry this category on the next
                // stale/dirty pass. Speculative failures never replace the
                // selected mailbox's rows or error state.
                if (current != null)
                {
                    string key = KeyFor("INBOX", current.Id);
                    _dirtyMailboxes.Add(key);
                    if (_cache.TryGetValue(key, out CachedMailbox cached)) cached.Dirty = true;
                }
            }
            finally
            {
                _isPrefetchLoading = false;
                FinishMailboxLoad(cancellation);
            }
        }

        private void FinishMailboxLoad(CancellationTokenSource cancellation)
        {
            bool ownsLoad = ReferenceEquals(_loadCancellation, cancellation);
            if (!ownsLoad)
            {
                cancellation.Dispose();
                return;
            }
            _loadCancellation = null;
            cancellation.Dispose();
            if (!ReferenceEquals(_cacheAccount, AuthService.Current))
            {
                // AuthChanged is the primary path; this is the final guard when
                // a completion races its notification or an external switch.
                CheckCacheAccount();
                LastError = null;
                if (_isActive && AuthService.Current != null) _reloadWhenIdle = true;
            }
            OnPropertyChanged(nameof(SignInOutText));
            OnPropertyChanged(nameof(AccountSubtitle));
            OnPropertyChanged(nameof(CanCompose));
            RefreshSavedAccounts();
            IsLoading = false;
            StartPendingMailboxWork();
        }

        private void StartPendingMailboxWork()
        {
            if (_switchingMailbox || IsLoading || !_isActive) return;
            if (_reloadWhenIdle)
            {
                _reloadWhenIdle = false;
                _ = LoadMailboxAsync(false);
            }
            else if (_queueAfterLoad && ShowCategories && SelectedCategory != null &&
                AuthService.IsAuthenticated)
            {
                _queueAfterLoad = false;
                _prefetchCancelled = false;
                _ = PrefetchCategoriesAsync(SelectedCategory, _cacheAccount);
            }
        }

        /// <summary>Refreshes after resume or navigation only when the data is stale.</summary>
        public void RefreshIfStale()
        {
            if (!_isActive) return;
            if (IsLoading)
            {
                // A refresh cancelled while navigating away may still be unwinding.
                // The queued reload already represents the pending live event.
                _pendingInboxDirty = false;
                _reloadWhenIdle = true;
                return;
            }
            if (!AuthService.IsAuthenticated || _revision != EmailService.Revision ||
                !_lastLoadedUtc.HasValue || _dirty || _pendingInboxDirty ||
                !string.IsNullOrEmpty(LastError) || IsStale(_lastLoadedUtc.Value))
            {
                _pendingInboxDirty = false;
                _ = LoadEmailsAsync();
            }
        }

        /// <summary>
        /// Notification/IDLE entry point. It is safe to call from any UI callback:
        /// all Inbox categories become dirty, the selected category is refreshed
        /// first, and one coalesced follow-up is queued while a load is running.
        /// A background socket agent should marshal onto the UI thread first.
        /// </summary>
        public void MarkInboxCategoriesDirty()
        {
            foreach (var category in Categories)
            {
                string key = KeyFor("INBOX", category.Id);
                _dirtyMailboxes.Add(key);
                if (_cache.TryGetValue(key, out CachedMailbox cached)) cached.Dirty = true;
            }
            if (ShowCategories && SelectedCategory != null) _dirty = true;
            if (!ShowCategories || SelectedCategory == null || !AuthService.IsAuthenticated) return;

            // Record the live change even when this cached page is hidden.
            // CheckCacheAccount may clear row-level dirty markers on a later
            // account switch, but this selected-mailbox marker stays pending
            // until the next refresh is actually queued.
            _pendingInboxDirty = true;
            if (!_isActive) return;

            _queueAfterLoad = true;
            if (IsLoading)
            {
                _pendingInboxDirty = false;
                _reloadWhenIdle = true;
                if (_isPrefetchLoading)
                {
                    _prefetchCancelled = true;
                    CancelLoad();
                }
                return;
            }
            _pendingInboxDirty = false;
            _ = LoadEmailsAsync();
        }

        /// <summary>Alias with notification-oriented naming for later agents.</summary>
        public void NotifyInboxChanged() => MarkInboxCategoriesDirty();

        private void OnLanguageChanged(object sender, EventArgs e)
        {
            _appliedLanguage = AppStrings.Current.LanguageCode;
            ApplyLanguage();
        }

        private bool ApplyLanguageIfNeeded()
        {
            var language = AppStrings.Current.LanguageCode;
            if (language == _appliedLanguage) return false;
            _appliedLanguage = language;
            ApplyLanguage();
            return true;
        }

        private void ApplyLanguage()
        {
            foreach (var folder in Folders) folder.RefreshLanguage();
            foreach (var category in Categories) category.RefreshLanguage();
            foreach (var email in Emails) email.RefreshLanguage();

            OnPropertyChanged(nameof(SignInOutText));
            OnPropertyChanged(nameof(AccountSubtitle));
            OnPropertyChanged(nameof(CanCompose));
            RefreshSavedAccounts();
            NotifyEmptyState();
        }

        private void OnEmailChanged(object sender, EmailChangeEventArgs args) => RunOnUi(() =>
        {
            if (!_isActive || !ReferenceEquals(args.Account, _cacheAccount) ||
                !ReferenceEquals(args.Account, AuthService.Current)) return;
            if (args.Kind == EmailChangeKind.Read) OnEmailRead(args);
            else OnEmailDeleted(args);
        });

        private void OnEmailRead(EmailChangeEventArgs args)
        {
            SaveCurrentMailbox(false);
            foreach (var entry in _cache.ToArray())
            {
                bool firstPageChanged = false;
                foreach (var email in entry.Value.Emails.Where(email => email.Id == args.EmailId))
                    email.IsRead = true;
                foreach (var email in entry.Value.FirstPageEmails.Where(email => email.Id == args.EmailId))
                {
                    email.IsRead = true;
                    firstPageChanged = true;
                }
                if (!firstPageChanged) continue;
                int separator = entry.Key.IndexOf('/');
                if (separator <= 0) continue;
                string folder = entry.Key.Substring(0, separator);
                string category = entry.Key.Substring(separator + 1);
                QueuePersistMailbox(args.Account, folder, category.Length == 0 ? null : category, entry.Value);
            }
            foreach (var email in Emails.Where(email => email.Id == args.EmailId)) email.IsRead = true;
        }

        private void OnEmailDeleted(EmailChangeEventArgs args)
        {
            foreach (var entry in _cache.ToArray())
            {
                int separator = entry.Key.IndexOf('/');
                if (separator <= 0) continue;
                string folder = entry.Key.Substring(0, separator);
                string categoryId = entry.Key.Substring(separator + 1);
                bool firstPageChanged = entry.Value.FirstPageEmails.Any(email => email.Id == args.EmailId);
                if (firstPageChanged)
                {
                    // Keep the original server window plus a purge marker on
                    // disk. Never represent a filtered 24 rows as clean/server25.
                    entry.Value.Dirty = true;
                    entry.Value.HasMore = true;
                    entry.Value.PurgedIds = (entry.Value.PurgedIds ?? new string[0])
                        .Concat(new[] { args.EmailId }).Distinct(StringComparer.Ordinal).ToArray();
                    _dirtyMailboxes.Add(entry.Key);
                    QueuePersistMailbox(args.Account, folder, categoryId.Length == 0 ? null : categoryId,
                        entry.Value);
                }
                entry.Value.Emails = entry.Value.Emails.Where(email => email.Id != args.EmailId).ToArray();
                var category = CategoryFor(folder, categoryId.Length == 0 ? null : categoryId);
                var rows = category?.Emails;
                if (rows != null)
                {
                    var row = rows.FirstOrDefault(email => email.Id == args.EmailId);
                    if (row != null) rows.Remove(row);
                }
            }
            var active = Emails.FirstOrDefault(email => email.Id == args.EmailId);
            if (active != null) Emails.Remove(active);
            if ((_firstPageEmails ?? new Email[0]).Any(email => email.Id == args.EmailId))
                _purgedIds = (_purgedIds ?? new string[0]).Concat(new[] { args.EmailId })
                    .Distinct(StringComparer.Ordinal).ToArray();
            // FirstPageEmails deliberately remains the original server window.
            SaveCurrentMailbox(false);
            if (args.EmailId.StartsWith("INBOX:", StringComparison.Ordinal)) MarkInboxCategoriesDirty();
            else
            {
                string key = MailboxKey;
                _dirty = true;
                _dirtyMailboxes.Add(key);
                if (_cache.TryGetValue(key, out CachedMailbox cached)) cached.Dirty = true;
                if (_isActive && !IsLoading) _ = LoadMailboxAsync(false);
            }
            // Best-effort full-message purge for the locally trashed ID.
            // Runs off UI thread; failures contained.
            _ = MessageCacheService.PurgePurgedIdsAsync(args.Account.Key, new[] { args.EmailId });
            NotifyEmptyState();
        }

        private async Task SignInOrOutAsync()
        {
            if (IsLoading || _isSwitchingAccount || _isAddingAccount) return;
            IsLoading = true;
            bool shouldLoad = false;
            try
            {
                if (AuthService.IsAuthenticated)
                {
                    var strings = AppStrings.Current;
                    var confirmation = new ContentDialog
                    {
                        Title = strings.SignOutConfirmTitle,
                        Content = string.Format(strings.Culture,
                            SavedAccounts.Count > 1 ? strings.SignOutFallbackConfirmMessage : strings.SignOutConfirmMessage,
                            AccountSubtitle),
                        PrimaryButtonText = strings.SignOut,
                        CloseButtonText = strings.Cancel,
                        DefaultButton = ContentDialogButton.Close
                    };
                    if (await confirmation.ShowAsync() != ContentDialogResult.Primary) return;
                    await AuthService.SignOutAsync();
                    CheckCacheAccount();
                    Emails.Clear();
                    LastError = null;
                    ResetActiveMetadata();
                    // Sign-out may have activated a fallback account. The
                    // AuthChanged handler queued its reload while IsLoading
                    // was set; load it below instead of stranding that queue.
                    // With no fallback there is nothing to load.
                    shouldLoad = AuthService.IsAuthenticated;
                }
                else
                {
                    if (!await AuthService.SignInAsync())
                    {
                        LastError = AuthService.LastError ?? AppStrings.Current.SignInCancelled;
                        return;
                    }
                    Emails.Clear();
                    _lastLoadedUtc = null;
                    shouldLoad = true;
                }
            }
            catch (Exception ex)
            {
                PlatformDiagnostics.Failure("sign flow", ex);
                LastError = ex.Message;
                return;
            }
            finally
            {
                if (!AuthService.IsAuthenticated) CheckCacheAccount();
                RefreshSavedAccounts();
                OnPropertyChanged(nameof(SignInOutText));
                OnPropertyChanged(nameof(AccountSubtitle));
                OnPropertyChanged(nameof(CanCompose));
                OnPropertyChanged(nameof(CanChangeAccount));
                IsLoading = false;
            }
            if (shouldLoad) await LoadEmailsAsync();
        }

        private async Task SwitchToAccountAsync(string address)
        {
            if (_isSwitchingAccount) return;
            _isSwitchingAccount = true;
            OnPropertyChanged(nameof(CanChangeAccount));
            AddAccountCommand?.RaiseCanExecuteChanged();
            SignInOutCommand?.RaiseCanExecuteChanged();
            try
            {
                bool switched = await AuthService.SwitchAccountAsync(address);
                if (!switched)
                {
                    // Unknown-target and vault read/secret refusals are
                    // user-visible failures: surface them instead of silently
                    // discarding the selection. Current, the picker entries
                    // and the fallback stay untouched.
                    if (!string.IsNullOrEmpty(AuthService.LastError))
                        LastError = AuthService.LastError;
                    RefreshSavedAccounts();
                    return;
                }
                // The AuthChanged handler normally does this on the UI thread
                // (cancel obsolete work, clear only the previous account's
                // in-memory cache, refresh the picker, reload). This fallback
                // covers a queued/unsubscribed notification without
                // duplicating the handler's load when it already ran.
                if (!ReferenceEquals(_cacheAccount, AuthService.Current))
                {
                    CancelLoad();
                    CheckCacheAccount();
                    LastError = null;
                    OnPropertyChanged(nameof(SignInOutText));
                    OnPropertyChanged(nameof(CanCompose));
                    if (_isActive && AuthService.Current != null)
                    {
                        if (IsLoading) _reloadWhenIdle = true;
                        else _ = LoadMailboxAsync(false);
                    }
                }
                else
                {
                    RefreshSavedAccounts();
                }
            }
            catch (Exception ex)
            {
                PlatformDiagnostics.Failure("account switch", ex);
                RefreshSavedAccounts();
            }
            finally
            {
                _isSwitchingAccount = false;
                RefreshSavedAccounts();
                OnPropertyChanged(nameof(CanChangeAccount));
                AddAccountCommand?.RaiseCanExecuteChanged();
                SignInOutCommand?.RaiseCanExecuteChanged();
            }
        }

        private async Task AddAccountAsync()
        {
            if (_isAddingAccount || _isSwitchingAccount || IsLoading ||
                !AuthService.IsAuthenticated) return;
            // Capture the outgoing account's first page and scroll anchor
            // before the dialog. Nothing is cleared here: on cancel/failure
            // the current mailbox, cache, and picker selection stay intact.
            PersistCurrentAccountForSwitch();
            _isAddingAccount = true;
            OnPropertyChanged(nameof(CanChangeAccount));
            AddAccountCommand?.RaiseCanExecuteChanged();
            SignInOutCommand?.RaiseCanExecuteChanged();
            IsLoading = true;
            bool signedIn = false;
            try
            {
                signedIn = await AuthService.SignInAsync();
                if (!signedIn)
                {
                    LastError = AuthService.LastError ?? AppStrings.Current.SignInCancelled;
                    RefreshSavedAccounts();
                    return;
                }
                // Successful activation raised AuthChanged, which cancelled
                // obsolete work and queued the new account's reload. Only
                // fall back to the same sync if that handler has not run yet.
                if (!ReferenceEquals(_cacheAccount, AuthService.Current))
                {
                    CancelLoad();
                    CheckCacheAccount();
                    LastError = null;
                }
                RefreshSavedAccounts();
            }
            catch (Exception ex)
            {
                // Add-account verification failures are user-facing auth errors,
                // not socket/parser implementation details. Preserve a more
                // specific AuthService error when one was produced.
                PlatformDiagnostics.Failure("add account", ex);
                LastError = AuthService.LastError ?? AppStrings.Current.SignInRejected;
                RefreshSavedAccounts();
                return;
            }
            finally
            {
                _isAddingAccount = false;
                if (!AuthService.IsAuthenticated) CheckCacheAccount();
                RefreshSavedAccounts();
                OnPropertyChanged(nameof(SignInOutText));
                OnPropertyChanged(nameof(AccountSubtitle));
                OnPropertyChanged(nameof(CanCompose));
                OnPropertyChanged(nameof(CanChangeAccount));
                AddAccountCommand?.RaiseCanExecuteChanged();
                SignInOutCommand?.RaiseCanExecuteChanged();
                IsLoading = false;
            }
            if (signedIn) await LoadEmailsAsync();
        }

        public Task LoadEmailsAsync()
        {
            if (_isPrefetchLoading)
            {
                _prefetchCancelled = true;
                CancelLoad();
            }
            return LoadMailboxAsync(false);
        }

        public Task LoadMoreAsync()
        {
            CheckCacheAccount();
            return !IsLoading && HasMore && _isActive && AuthService.IsAuthenticated
                ? LoadMailboxAsync(true) : Task.CompletedTask;
        }

        private static string ValidityFromId(string id, string folder)
        {
            if (string.IsNullOrEmpty(id)) return null;
            string prefix = folder + ":";
            if (!id.StartsWith(prefix, StringComparison.Ordinal)) return null;
            int start = prefix.Length;
            int end = id.IndexOf(':', start);
            return end > start ? id.Substring(start, end - start) : null;
        }

        private bool FolderValidityChanged(string folder, string validity)
        {
            if (string.IsNullOrEmpty(validity)) return false;
            _folderValidity.TryGetValue(folder, out string known);
            known = known ?? _uidValidity;
            return !string.IsNullOrEmpty(known) && known != validity;
        }

        private bool RecoverFolderUidValidity(MailAccount account, string folder,
            string validity, long loadGeneration, CancellationTokenSource cancellation)
        {
            Func<bool> canApply = () => loadGeneration == _activeLoadGeneration &&
                !cancellation.IsCancellationRequested && folder == SelectedFolder?.Id &&
                ReferenceEquals(account, AuthService.Current) && ReferenceEquals(account, _cacheAccount);
            if (!canApply() || !ResetFolderUidValidity(account, folder, validity, true, canApply))
                return false;
            // FinishMailboxLoad starts this first-page request automatically;
            // no manual Refresh is required after an append generation failure.
            _reloadWhenIdle = true;
            LastError = null;
            return true;
        }

        private bool ResetFolderUidValidity(MailAccount account,
            string folder, string validity, bool selected, Func<bool> canApply)
        {
            // UIDVALIDITY belongs to the account/folder. All INBOX category
            // searches therefore share one generation and must be reset together.
            string[] categories = folder == "INBOX"
                ? Categories.Select(item => item.Id).ToArray() : new string[] { null };
            foreach (string category in categories)
            {
                string key = KeyFor(folder, category);
                _cache.Remove(key);
                _restoredMailboxes.Remove(key);
                _restoreEntries.Remove(key);
                NextCacheGeneration(key);
                _dirtyMailboxes.Add(key);
                _ = PreviewCacheService.DeleteAsync(account.Key, folder, category);
                var item = CategoryFor(folder, category);
                if (item != null)
                {
                    item.Emails.Clear();
                    item.HasMore = false;
                    item.ResetScrollPosition();
                }
            }
            // Best-effort full-message purge for the entire folder generation.
            // Runs off the UI thread; failures are contained and never delay UI.
            _ = MessageCacheService.PurgeAccountFolderAsync(account.Key, folder);
            if (folder == SelectedFolder?.Id) ResetActiveMetadata();
            _folderValidity[folder] = validity;
            if (folder == "INBOX") _queueAfterLoad = true;
            if (!canApply()) return false;
            if (!selected)
            {
                // A speculative category discovered the reset. It must not win
                // over visible selected mail: reconcile the selected category first.
                _reloadWhenIdle = true;
                _prefetchCancelled = true;
                CancelLoad();
                return false;
            }
            return true;
        }

        private Task CommitFirstPageAsync(MailAccount account, string folder,
            string category, ObservableCollection<Email> target, MailboxPage result,
            long revision, bool selected, Func<bool> canApply)
        {
            if (!canApply()) return Task.CompletedTask;
            string key = KeyFor(folder, category);
            _cache.TryGetValue(key, out CachedMailbox previous);
            Email[] oldRows = target.ToArray();
            string oldValidity = previous?.UidValidity ?? (selected ? _uidValidity : null);
            string oldCursor = previous?.Cursor ?? (selected ? _cursor : null);
            bool oldHasMore = previous?.HasMore ?? (selected && HasMore);
            bool hadOlderPages = oldRows.Length > PreviewCacheService.PreviewLimit;

            var serverRows = result.Emails.Take(PreviewCacheService.PreviewLimit).ToArray();
            bool trimmed = result.Emails.Length > serverRows.Length;
            string firstCursor = trimmed && serverRows.Length > 0
                ? serverRows[serverRows.Length - 1].Id : result.NextCursor;
            bool firstHasMore = trimmed || result.HasMore;
            _folderValidity.TryGetValue(folder, out string learnedValidity);
            oldValidity = learnedValidity ?? oldValidity;
            string validity = result.UidValidity ?? ValidityFromId(firstCursor, folder) ??
                (serverRows.Length > 0 ? ValidityFromId(serverRows[0].Id, folder) : null) ?? oldValidity;
            bool uidValidityChanged = !string.IsNullOrEmpty(oldValidity) &&
                !string.IsNullOrEmpty(validity) && oldValidity != validity;
            if (uidValidityChanged)
            {
                bool continueSelected = ResetFolderUidValidity(account, folder,
                    validity, selected, canApply);
                if (!continueSelected) return Task.CompletedTask;
                previous = null;
                oldRows = new Email[0];
                oldCursor = null;
                oldHasMore = false;
                hadOlderPages = false;
            }
            else if (!string.IsNullOrEmpty(validity)) _folderValidity[folder] = validity;

            // When the server says there are no older rows, its response is the
            // complete mailbox window and obsolete session rows can be removed.
            if (!firstHasMore)
            {
                oldRows = new Email[0];
                hadOlderPages = false;
            }

            // Otherwise keep every existing session row not replaced by the
            // authoritative first-page window. This preserves older pages and
            // displaced rows, prevents duplicates, and avoids holes on arrival.
            var merged = new List<Email>(serverRows.Length + oldRows.Length);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var email in serverRows) if (seen.Add(email.Id)) merged.Add(email);
            foreach (var email in oldRows) if (seen.Add(email.Id)) merged.Add(email);
            string sessionCursor = hadOlderPages ? oldCursor : firstCursor;
            bool sessionHasMore = hadOlderPages ? oldHasMore : firstHasMore;
            DateTime loaded = DateTime.UtcNow;

            CachedMailbox cached;
            if (selected)
            {
                ReplaceEmailRows(target, merged);
                _firstPageEmails = serverRows;
                _firstPageCursor = firstCursor;
                _firstPageHasMore = firstHasMore;
                _uidValidity = validity;
                _purgedIds = new string[0];
                _cursor = sessionCursor;
                HasMore = sessionHasMore;
                _lastLoadedUtc = loaded;
                _revision = revision;
                _dirty = false;
                SaveCurrentMailbox(false);
                cached = _cache[key];
            }
            else
            {
                var retained = merged.Take(100).ToArray();
                bool cacheTrimmed = merged.Count > retained.Length;
                ReplaceEmailRows(target, retained);
                cached = new CachedMailbox
                {
                    Emails = retained,
                    FirstPageEmails = serverRows,
                    Cursor = cacheTrimmed && retained.Length > 0
                        ? retained[retained.Length - 1].Id : sessionCursor,
                    HasMore = cacheTrimmed || sessionHasMore,
                    FirstPageCursor = firstCursor,
                    FirstPageHasMore = firstHasMore,
                    UidValidity = validity,
                    Loaded = loaded,
                    Revision = revision,
                    Dirty = false
                };
                _cache[key] = cached;
                NextCacheGeneration(key);
                var categoryObject = CategoryFor(folder, category);
                if (categoryObject != null) categoryObject.HasMore = cached.HasMore;
            }
            _dirtyMailboxes.Remove(key);
            cached.Dirty = false;
            QueuePersistMailbox(account, folder, category, cached);
            return Task.CompletedTask;
        }

        private void QueuePersistCurrentMailbox()
        {
            if (!_lastLoadedUtc.HasValue || !ReferenceEquals(_cacheAccount, AuthService.Current) ||
                !_cache.TryGetValue(MailboxKey, out CachedMailbox cached)) return;
            QueuePersistMailbox(_cacheAccount, SelectedFolder?.Id, CurrentCategoryId, cached);
        }

        private void QueuePersistAllMailboxes()
        {
            var account = _cacheAccount;
            if (account == null || !ReferenceEquals(account, AuthService.Current)) return;
            foreach (var entry in _cache.ToArray())
            {
                int separator = entry.Key.IndexOf('/');
                if (separator <= 0) continue;
                string folder = entry.Key.Substring(0, separator);
                string value = entry.Key.Substring(separator + 1);
                QueuePersistMailbox(account, folder, value.Length == 0 ? null : value, entry.Value);
            }
        }

        private void QueuePersistMailbox(MailAccount account, string folder,
            string category, CachedMailbox cached)
        {
            if (account == null || string.IsNullOrEmpty(folder)) return;
            var categoryObject = CategoryFor(folder, category);
            var snapshot = new PreviewCacheSnapshot
            {
                Emails = (cached.FirstPageEmails ?? new Email[0])
                    .Take(PreviewCacheService.PreviewLimit).ToArray(),
                UidValidity = cached.UidValidity,
                FirstPageCursor = cached.FirstPageCursor,
                HasMore = cached.FirstPageHasMore,
                NeedsReconciliation = cached.Dirty,
                PurgedIds = cached.PurgedIds ?? new string[0],
                LastSuccessfulSyncUtc = cached.Loaded,
                ScrollAnchorId = categoryObject?.ScrollAnchorId,
                ScrollAnchorTop = categoryObject?.ScrollAnchorTop ?? 0,
                ScrollVerticalOffset = categoryObject?.ScrollVerticalOffset ?? 0
            };
            var snapshotTask = PreviewCacheService.SaveAsync(account.Key, folder, category, snapshot);
            _cacheWrites[account.Key + "|" + KeyFor(folder, category)] = snapshotTask;
        }

        /// <summary>
        /// Suspension hook. Saves the latest first-page metadata and stable scroll
        /// anchor (never every scroll pixel), then awaits all outstanding writes.
        /// </summary>
        public async Task FlushPreviewCacheAsync()
        {
            SaveCurrentMailbox(false);
            QueuePersistAllMailboxes();
            Task[] writes = _cacheWrites.Values.Distinct().ToArray();
            if (writes.Length > 0)
            {
                try { await Task.WhenAll(writes); }
                catch (Exception) { }
            }
        }

        private async Task LoadMailboxAsync(bool append)
        {
            if (IsLoading)
            {
                if (!append) _reloadWhenIdle = true;
                return;
            }
            var cancellation = new CancellationTokenSource();
            _loadCancellation = cancellation;
            _reloadWhenIdle = false;
            long loadGeneration = ++_generationCounter;
            _activeLoadGeneration = loadGeneration;
            var folder = SelectedFolder?.Id;
            var category = CurrentCategoryId;
            var cursor = append ? _cursor : null;
            IsLoading = true;
            LastError = null;
            MailAccount account = null;
            try
            {
                if (!AuthService.IsAuthenticated) await AuthService.InitializeAsync();
                CheckCacheAccount();
                // Account synchronization invalidates older load generations. A
                // load that initialized/restored this account belongs to the new
                // generation and may continue with that account's network data.
                loadGeneration = _activeLoadGeneration;
                account = AuthService.Current;
                if (account == null)
                {
                    LastError = AuthService.LastError;
                    return;
                }
                if (string.IsNullOrEmpty(folder)) return;

                if (!append)
                {
                    Task<RestoreOutcome> restoring = EnsureMailboxRestoredAsync(
                        account, folder, category, Emails);
                    if (folder == "INBOX" && category != null)
                        StartOtherCategoryRestore(account, restoring);
                }

                // Start IMAP immediately. RestoreMailboxAsync applies cached rows
                // only while its generation is current, so a slow read can never
                // overwrite a successful network response or indefinitely delay it.
                long revision = EmailService.Revision;
                var result = await EmailService.GetMailboxPageAsync(folder, category, cursor, cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                if (loadGeneration != _activeLoadGeneration ||
                    folder != SelectedFolder?.Id || category != CurrentCategoryId ||
                    !ReferenceEquals(account, AuthService.Current) ||
                    !ReferenceEquals(account, _cacheAccount)) return;
                if (append)
                {
                    if (FolderValidityChanged(folder, result.UidValidity))
                    {
                        RecoverFolderUidValidity(account, folder, result.UidValidity,
                            loadGeneration, cancellation);
                        return;
                    }
                    var seen = new HashSet<string>(Emails.Select(email => email.Id));
                    foreach (var email in result.Emails)
                        if (seen.Add(email.Id)) Emails.Add(email);
                    _cursor = result.NextCursor;
                    HasMore = result.HasMore;
                    SaveCurrentMailbox(false);
                    // Deliberately no disk write: FirstPageCursor still points at
                    // row 25, so restart paging cannot skip rows 26-50.
                }
                else
                {
                    await CommitFirstPageAsync(account, folder, category, Emails,
                        result, revision, true, () => loadGeneration == _activeLoadGeneration &&
                            !cancellation.IsCancellationRequested && folder == SelectedFolder?.Id &&
                            category == CurrentCategoryId && ReferenceEquals(account, AuthService.Current) &&
                            ReferenceEquals(account, _cacheAccount));
                }
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (MailboxUidValidityChangedException ex) when (!cancellation.IsCancellationRequested)
            {
                if (account != null && loadGeneration == _activeLoadGeneration &&
                    folder == SelectedFolder?.Id && category == CurrentCategoryId &&
                    ReferenceEquals(account, AuthService.Current))
                    RecoverFolderUidValidity(account, ex.Folder, ex.UidValidity,
                        loadGeneration, cancellation);
            }
            catch (Exception ex)
            {
                if (!cancellation.IsCancellationRequested && loadGeneration == _activeLoadGeneration &&
                    folder == SelectedFolder?.Id && category == CurrentCategoryId)
                {
                    PlatformDiagnostics.Failure("mailbox load", ex);
                    _dirty = true;
                    string key = KeyFor(folder, category);
                    _dirtyMailboxes.Add(key);
                    if (_cache.TryGetValue(key, out CachedMailbox cached)) cached.Dirty = true;
                    LastError = ex.Message;
                }
            }
            finally
            {
                FinishMailboxLoad(cancellation);
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
