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

        internal MailboxSearch SearchLoaded(string query, bool unread)
        {
            if (_cacheAccount == null || !ReferenceEquals(_cacheAccount, AuthService.Current))
                return new MailboxSearch(new Email[0], query, unread);
            IEnumerable<Email> source = Emails;
            if (ShowCategories)
                source = source.Concat(Categories.Where(c => c != SelectedCategory).SelectMany(c => c.Emails));
            return new MailboxSearch(source, query, unread);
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
        private bool _imapUnavailable;
        private bool ShowingSavedMail => _imapUnavailable && _lastLoadedUtc.HasValue && Emails.Count > 0;
        public string MailboxBanner => ShowingSavedMail ? null : LastError;

        private void NotifyConnectionState()
        {
            OnPropertyChanged(nameof(MailboxBanner));
            OnPropertyChanged(nameof(HeaderSubtitle));
        }

        // Distinguishes an account-operation failure (add/sign-in/sign-out)
        // from an ordinary mailbox load failure. A mailbox reload must keep
        // the account error visible until a later successful refresh instead
        // of clearing it when the reload starts.
        private bool _accountError;
        public string LastError
        {
            get => _lastError;
            private set
            {
                _accountError = false;
                _imapUnavailable = false;
                _lastError = value;
                OnPropertyChanged();
                NotifyConnectionState();
                NotifyEmptyState();
            }
        }

        // Account operations report failures through this helper so queued
        // mailbox work still resumes while the localized banner stays up; the
        // banner is resolved only by a later successful user/mailbox refresh.
        private void SetAccountError(string message)
        {
            _accountError = !string.IsNullOrEmpty(message);
            _imapUnavailable = false;
            _lastError = message;
            OnPropertyChanged(nameof(LastError));
            NotifyConnectionState();
            NotifyEmptyState();
        }

        private bool _isLoading;
        public bool IsLoading
        {
            get => _isLoading;
            private set
            {
                _isLoading = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsMailboxLoading));
                RefreshCommand.RaiseCanExecuteChanged();
                LoadMoreCommand.RaiseCanExecuteChanged();
                NotifyEmptyState();
            }
        }

        // The other four tabs load in sequence after the visible page renders.
        // Keep the selected page interactive during that speculative work.
        public bool IsMailboxLoading => IsLoading && !_isPrefetchLoading;
        public bool ShowEmptyState => !IsMailboxLoading && Emails.Count == 0;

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
                if (value == null || _selectedCategory == value || !Categories.Contains(value)) return;
                if (_isPrefetchLoading || _dirtyMailboxes.Count > 0) _queueAfterLoad = true;
                _prefetchCancelled = true;
                SaveCurrentMailbox();
                QueuePersistCurrentMailbox();
                _selectedCategory.IsSelected = false;
                _selectedCategory = value;
                _selectedCategory.IsSelected = true;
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
                ResetScrollPositions();
                OnPropertyChanged();
                OnPropertyChanged(nameof(ShowCategories));
                OnPropertyChanged(nameof(ShowFolder));
                SwitchMailbox();
            }
        }

        public string HeaderSubtitle => ShowingSavedMail
            ? string.Format(AppStrings.Current.Culture, AppStrings.Current.SavedMail, _lastLoadedUtc.Value.ToLocalTime())
            : HasNewMailNotice ? AppStrings.Current.NewMailNotice : AccountSubtitle;
        public string AccountSubtitle => AuthService.Current?.Address ?? AppStrings.Current.SignInToGmail;
        public bool CanCompose => AuthService.IsAuthenticated;
        // Short fixed label for the single bottom Account button: a long
        // address must never reflow the CommandBar. Signed out, the button
        // reads "Sign In" and opens the normal sign-in flow directly.
        public string AccountButtonText => AuthService.IsAuthenticated
            ? AppStrings.Current.Account
            : AppStrings.Current.SignIn;

        public ObservableCollection<SavedAccountSummary> SavedAccounts { get; } =
            new ObservableCollection<SavedAccountSummary>();

        private SavedAccountSummary _selectedAccount;
        private bool _updatingAccountSelection;
        private bool _isSwitchingAccount;
        private bool _accountOperationBusy;

        /// <summary>
        /// True only while an add/sign-in/sign-out or account switch actually
        /// owns account state. The Account command and the conflicting dialog
        /// actions are unavailable for exactly this state; an ordinary mailbox
        /// load never disables account access.
        /// </summary>
        public bool IsAccountOperationBusy => _accountOperationBusy || _isSwitchingAccount;
        public bool CanManageAccounts => !IsAccountOperationBusy;

        private void NotifyAccountOperationBusy()
        {
            OnPropertyChanged(nameof(IsAccountOperationBusy));
            OnPropertyChanged(nameof(CanManageAccounts));
            AccountCommand.RaiseCanExecuteChanged();
        }

        private void SetAccountOperationBusy(bool value)
        {
            if (_accountOperationBusy == value) return;
            _accountOperationBusy = value;
            NotifyAccountOperationBusy();
        }

        private void SetAccountSwitching(bool value)
        {
            if (_isSwitchingAccount == value) return;
            _isSwitchingAccount = value;
            NotifyAccountOperationBusy();
        }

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
                    IsAccountOperationBusy)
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
            _imapUnavailable = false;
            HasNewMailNotice = false;
            ++_noticeVersion;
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
            ResetScrollPositions();
            RefreshSavedAccounts();
        }

        internal int ScrollContextVersion { get; private set; }

        private void ResetScrollPositions()
        {
            foreach (var category in Categories) category.ResetScrollPosition();
            ScrollContextVersion++;
            OnPropertyChanged(nameof(ScrollContextVersion));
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
            // Disk can finish after a failed network request. Re-evaluate the
            // overlay now so it cannot cover the newly restored rows.
            NotifyConnectionState();
            NotifyEmptyState();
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

        internal void SizeCategoryHeaders(double viewportWidth)
        {
            if (viewportWidth <= 0 || Categories.Count < 2) return;
            // Windows switches to static headers when all of them fit. Leave
            // part of the next header in view to keep the native carousel.
            double width = Math.Max(MailCategory.MinimumHeaderWidth,
                Math.Ceiling(viewportWidth / (Categories.Count - 0.5)));
            foreach (var category in Categories) category.HeaderWidth = width;
        }

        public void SwitchCategory(int direction)
        {
            if (!ShowCategories || Categories.Count == 0 || direction == 0) return;
            int index = Categories.IndexOf(SelectedCategory);
            SelectedCategory = Categories[(index + (direction > 0 ? 1 : -1) + Categories.Count) % Categories.Count];
        }
        /// <summary>
        /// The single bottom-bar Account button. Signed out, executing it
        /// opens the normal sign-in flow directly; signed in, it asks the
        /// shell (MainPage) to open the account-management dialog. A mailbox
        /// load never disables it; only an operation that already owns account
        /// state does, preventing duplicate add/sign-in/sign-out operations.
        /// </summary>
        public event EventHandler AccountManagementRequested;
        public RelayCommand AccountCommand { get; }
        private int _noticeVersion;
        private static readonly TimeSpan NewMailNoticeDuration = TimeSpan.FromSeconds(6);
        private bool _hasNewMailNotice;
        public bool HasNewMailNotice
        {
            get => _hasNewMailNotice;
            private set { _hasNewMailNotice = value; OnPropertyChanged(); OnPropertyChanged(nameof(HeaderSubtitle)); }
        }
        private void OnMailSyncCompleted(object sender, MailSyncCompletedEventArgs args)
        {
            string key = AuthService.Current?.Key;
            var result = key == null ? null : args?.Run?.ResultFor(key);
            if (result == null || !result.IsSuccess || result.IsBaseline || !result.HasNewArrivals) return;
            RunOnUi(() =>
            {
                if (!_isActive || AuthService.Current?.Key != key) return;
                HasNewMailNotice = true;
                _ = ClearNewMailNoticeAsync(++_noticeVersion, key);
            });
        }
        private async Task ClearNewMailNoticeAsync(int version, string accountKey)
        {
            await Task.Delay(NewMailNoticeDuration);
            RunOnUi(() =>
            {
                if (version == _noticeVersion && AuthService.Current?.Key == accountKey)
                    HasNewMailNotice = false;
            });
        }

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
        private TaskCompletionSource<bool> _prefetchFinished;
        private bool _restoringAccount;
        private bool _switchingMailbox;

        public MainPageViewModel()
        {
            Folders.Add(new MailFolder("INBOX", Symbol.Mail));
            Folders.Add(new MailFolder("SENT", Symbol.Send));
            Folders.Add(new MailFolder("DRAFTS", Symbol.Edit));
            Folders.Add(new MailFolder("TRASH", Symbol.Delete));
            Folders.Add(new MailFolder("SPAM", Symbol.ReportHacked));
            _selectedFolder = Folders[0];

            Categories.Add(new MailCategory("primary", Symbol.Mail, Color.FromArgb(255, 234, 67, 53)));
            Categories.Add(new MailCategory("social", Symbol.People, Color.FromArgb(255, 66, 133, 244)));
            Categories.Add(new MailCategory("promotions", Symbol.Tag, Color.FromArgb(255, 52, 168, 83)));
            Categories.Add(new MailCategory("updates", Symbol.Important, Color.FromArgb(255, 249, 171, 0)));
            Categories.Add(new MailCategory("forums", Symbol.Message, Color.FromArgb(255, 161, 66, 244)));
            _selectedCategory = Categories[0];
            _selectedCategory.IsSelected = true;
            _emails = Categories[0].Emails;

            LoadMoreCommand = new RelayCommand(async () => await LoadMoreAsync(),
                () => _isActive && !IsMailboxLoading && HasMore && AuthService.IsAuthenticated);
            foreach (var category in Categories) category.LoadMoreCommand = LoadMoreCommand;
            RefreshCommand = new RelayCommand(async () =>
            {
                ResetScrollPositions();
                await LoadEmailsAsync();
            }, () => !IsMailboxLoading);
            AccountCommand = new RelayCommand(async () => await AccountActionAsync(),
                () => !IsAccountOperationBusy);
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
                MailSyncService.SyncCompleted += OnMailSyncCompleted;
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
            ++_noticeVersion;
            HasNewMailNotice = false;
            _activeLoadGeneration = ++_generationCounter;
            CancelLoad();
            if (_subscribed)
            {
                AppStrings.Current.LanguageChanged -= OnLanguageChanged;
                AuthService.AuthChanged -= OnAuthChanged;
                EmailService.EmailChanged -= OnEmailChanged;
                MailSyncService.SyncCompleted -= OnMailSyncCompleted;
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
            // InitializeAsync raises AuthChanged synchronously on a cold launch.
            // The load that restored this account will adopt it below. Cancelling
            // that load here used to enqueue a second startup pass.
            if (_restoringAccount && _cacheAccount == null && AuthService.Current != null) return;
            RefreshSavedAccounts();
            if (ReferenceEquals(_cacheAccount, AuthService.Current)) return;
            // Rejection/fallback and external account switches may arrive on an
            // IMAP worker. Cancel old-account work before clearing its rows.
            CancelLoad();
            CheckCacheAccount();
            LastError = null;
            OnPropertyChanged(nameof(AccountButtonText));
            OnPropertyChanged(nameof(CanCompose));
            if (AuthService.Current != null)
            {
                // The account operation owns the final reload. Starting one
                // here as well would race its explicit active-page load.
                if (_accountOperationBusy || IsLoading) _reloadWhenIdle = true;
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
            var entry = new RestoreEntry();
            _restoreEntries[key] = entry;
            entry.Task = FinalizeRestoreAsync(key, entry.Identity,
                RestoreMailboxAsync(account, folder, category, target,
                    generation, _activeLoadGeneration));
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
            long generation, long selectionGeneration)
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
                // A second refresh of the same visible mailbox joins this
                // read. It can still use the snapshot if both network requests
                // fail. A successful response advances the cache generation
                // checked below, so disk can never overwrite fresher rows.
                if (!ReferenceEquals(account, AuthService.Current) ||
                    !ReferenceEquals(account, _cacheAccount)) return new RestoreOutcome();
                if (selectionGeneration != _activeLoadGeneration &&
                    (!_isActive || key != MailboxKey || !ReferenceEquals(target, Emails)))
                    return new RestoreOutcome { TransientFailure = true };
                _folderValidity.TryGetValue(folder, out string currentValidity);
                string requiredValidity = currentValidity ?? expectedValidity;
                if (!string.IsNullOrEmpty(requiredValidity) &&
                    !string.IsNullOrEmpty(snapshot.UidValidity) &&
                    requiredValidity != snapshot.UidValidity) return new RestoreOutcome();

                var categoryObject = CategoryFor(folder, category);
                // Disk caches restore rows only. Scroll belongs to this mailbox
                // session and must never leak across sign-in/account switches.
                if (!IsCurrentCacheGeneration(key, generation, account))
                    return new RestoreOutcome();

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
            var finished = new TaskCompletionSource<bool>();
            _prefetchFinished = finished;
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
                _prefetchFinished = null;
                try { FinishMailboxLoad(cancellation); }
                finally { finished.TrySetResult(true); }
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
            OnPropertyChanged(nameof(AccountButtonText));
            OnPropertyChanged(nameof(AccountSubtitle));
            OnPropertyChanged(nameof(CanCompose));
            RefreshSavedAccounts();
            IsLoading = false;
            StartPendingMailboxWork();
        }

        private void StartPendingMailboxWork()
        {
            if (_switchingMailbox || IsLoading || _accountOperationBusy || !_isActive) return;
            if (_reloadWhenIdle)
            {
                _reloadWhenIdle = false;
                _ = LoadMailboxAsync(false);
            }
            else if (!_imapUnavailable && _queueAfterLoad && ShowCategories && SelectedCategory != null &&
                AuthService.IsAuthenticated)
            {
                _queueAfterLoad = false;
                _prefetchStarted = true;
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
            if (!AuthService.IsAuthenticated || _reloadWhenIdle ||
                _revision != EmailService.Revision || !_lastLoadedUtc.HasValue ||
                _dirty || _pendingInboxDirty || !string.IsNullOrEmpty(LastError) ||
                IsStale(_lastLoadedUtc.Value))
            {
                _pendingInboxDirty = false;
                _ = LoadEmailsAsync();
            }
        }

        // The sync cursor covers all Inbox mail, but each category has its
        // own first page. Refresh the selected page even if the cached copy
        // is recent. Other categories can load as the user selects them.
        internal void RefreshOnReturn(bool receivedMail)
        {
            if (!AuthService.IsAuthenticated)
            {
                RefreshIfStale();
                return;
            }
            MarkInboxCategoriesDirty(receivedMail, returning: true);
            if (!ShowCategories) RefreshIfStale();
        }

        /// <summary>
        /// Notification/IDLE entry point. It is safe to call from any UI callback:
        /// all Inbox categories become dirty, the selected category is refreshed
        /// first, and one coalesced follow-up is queued while a load is running.
        /// A background socket agent should marshal onto the UI thread first.
        /// </summary>
        public void MarkInboxCategoriesDirty() => MarkInboxCategoriesDirty(true);

        private void MarkInboxCategoriesDirty(bool prefetch, bool returning = false)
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
            // Keep the category pass pending even when the reader owns the
            // frame. Activate refreshes the selected page before draining it.
            _queueAfterLoad |= prefetch;
            if (!_isActive) return;

            if (IsLoading || _accountOperationBusy)
            {
                _pendingInboxDirty = false;
                _reloadWhenIdle = true;
                // An IMAP read started before suspension can take a full
                // timeout to fail. Queue the new page before cancelling it,
                // since cancellation may finish the old load synchronously.
                if (_isPrefetchLoading) _prefetchCancelled = true;
                if (_isPrefetchLoading || returning) CancelLoad();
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
            foreach (var category in Categories)
            {
                category.RefreshLanguage();
                foreach (var email in category.Emails) email.RefreshLanguage();
            }
            foreach (var email in _folderEmails) email.RefreshLanguage();
            OnPropertyChanged(nameof(HeaderSubtitle));

            OnPropertyChanged(nameof(AccountButtonText));
            OnPropertyChanged(nameof(AccountSubtitle));
            OnPropertyChanged(nameof(CanCompose));
            RefreshSavedAccounts();
            NotifyEmptyState();
        }

        private void OnEmailChanged(object sender, EmailChangeEventArgs args) => RunOnUi(() =>
        {
            if (_isActive) ApplyMailboxChange(args);
        });

        // While a message is open, the cached list is detached from service
        // events. The reader forwards confirmed mutations on the UI thread.
        // Keep all affected tabs consistent without starting a hidden fetch.
        internal void RecordReaderChange(EmailChangeEventArgs args)
        {
            if (!_isActive) ApplyMailboxChange(args);
        }

        private void ApplyMailboxChange(EmailChangeEventArgs args)
        {
            if (args?.Account == null || !ReferenceEquals(args.Account, _cacheAccount) ||
                !ReferenceEquals(args.Account, AuthService.Current)) return;
            if (args.Kind == EmailChangeKind.Read) OnEmailRead(args);
            else OnEmailDeleted(args);
        }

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

        /// <summary>
        /// Bottom-bar Account action. Signed out, the normal sign-in flow runs
        /// directly (an empty management dialog would be pointless); signed
        /// in, the shell shows the account-management dialog and every choice
        /// it raises routes back through this view model.
        /// </summary>
        private async Task AccountActionAsync()
        {
            if (IsAccountOperationBusy) return;
            if (!AuthService.IsAuthenticated)
            {
                await SignInFromAccountButtonAsync();
                return;
            }
            AccountManagementRequested?.Invoke(this, EventArgs.Empty);
        }

        // Account operations share one small busy state instead of refusing to
        // run while the mailbox is loading. IsLoading remains owned exclusively
        // by real mailbox work; account operations only cancel obsolete work and
        // resume its generation-safe follow-up when they finish.
        private void BeginAccountOperation()
        {
            SetAccountOperationBusy(true);
        }

        private void CancelObsoleteMailboxWork()
        {
            if (_isPrefetchLoading) _prefetchCancelled = true;
            CancelLoad();
        }

        private void EndAccountOperation(bool loadPending)
        {
            if (!AuthService.IsAuthenticated) CheckCacheAccount();
            RefreshSavedAccounts();
            OnPropertyChanged(nameof(AccountButtonText));
            OnPropertyChanged(nameof(AccountSubtitle));
            OnPropertyChanged(nameof(CanCompose));
            SetAccountOperationBusy(false);
            // Queued mailbox work must not strand when the operation ends
            // without its own final load — including after a reported account
            // error: the reload runs while the localized banner stays visible
            // and only a later successful refresh resolves it. A hidden page
            // performs no I/O here; its next Activate/RefreshIfStale picks the
            // work up instead.
            if (_isActive && !loadPending) StartPendingMailboxWork();
        }

        // Raw socket/timeout details stay in diagnostics; account flows show
        // only localized network/credential-store/auth errors.
        private static string LocalizedAccountOperationError(Exception ex, string fallback)
        {
            if (ex is OperationCanceledException || ex is TimeoutException ||
                ex is System.IO.IOException || ex is System.Runtime.InteropServices.COMException)
                return AppStrings.Current.MailTimedOut;
            return fallback;
        }

        /// <summary>Signed-out account button: the normal sign-in flow, owned here.</summary>
        private async Task SignInFromAccountButtonAsync()
        {
            if (IsAccountOperationBusy) return;
            BeginAccountOperation();
            bool shouldLoad = false;
            try
            {
                CancelObsoleteMailboxWork();
                if (!await AuthService.SignInAsync())
                {
                    // Cancelling the sign-in dialog is normal, not an error:
                    // only a real AuthService failure surfaces a banner.
                    SetAccountError(AuthService.LastError);
                    return;
                }
                if (!ReferenceEquals(_cacheAccount, AuthService.Current))
                {
                    CancelLoad();
                    CheckCacheAccount();
                }
                Emails.Clear();
                _lastLoadedUtc = null;
                shouldLoad = true;
            }
            catch (Exception ex)
            {
                PlatformDiagnostics.Failure("sign flow", ex);
                SetAccountError(LocalizedAccountOperationError(ex, AppStrings.Current.SignInRefused));
                return;
            }
            finally
            {
                EndAccountOperation(shouldLoad);
            }
            if (shouldLoad && _isActive) await LoadEmailsAsync();
        }

        /// <summary>
        /// Account-dialog sign-out: the existing single/fallback localized
        /// confirmation guards the current account; cancelling (or closing)
        /// keeps the account and mailbox untouched.
        /// </summary>
        public async Task SignOutWithConfirmationAsync()
        {
            if (IsAccountOperationBusy || !AuthService.IsAuthenticated) return;
            bool shouldLoad = false;
            bool operationStarted = false;
            try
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
                // Do not even cancel mailbox work until the user confirms.
                if (await confirmation.ShowAsync() != ContentDialogResult.Primary) return;
                if (IsAccountOperationBusy || !AuthService.IsAuthenticated) return;
                BeginAccountOperation();
                operationStarted = true;
                // The in-flight mailbox load still belongs to this account
                // until the authentication transition actually succeeds, so it
                // must keep running here: a durable-marker failure leaves it
                // and its rows untouched with the localized error surfaced.
                // Once the transition succeeds, the AuthChanged handler
                // cancels the obsolete work and this flow performs the reload.
                if (!await AuthService.SignOutAsync())
                {
                    // A sign-out whose durable marker failed is not a success:
                    // the account, mailbox rows and metadata stay untouched and
                    // the localized credential-store error is surfaced.
                    SetAccountError(AuthService.LastError ?? AppStrings.Current.CredentialStoreUnavailable);
                    return;
                }
                CheckCacheAccount();
                Emails.Clear();
                LastError = null;
                ResetActiveMetadata();
                // Sign-out may have activated a usable fallback account. The
                // AuthChanged handler queued its reload while this operation
                // owned account state; load it below instead of stranding it.
                shouldLoad = AuthService.IsAuthenticated;
            }
            catch (Exception ex)
            {
                PlatformDiagnostics.Failure("sign flow", ex);
                SetAccountError(LocalizedAccountOperationError(ex, AppStrings.Current.CredentialStoreUnavailable));
                return;
            }
            finally
            {
                if (operationStarted) EndAccountOperation(shouldLoad);
            }
            if (shouldLoad && _isActive) await LoadEmailsAsync();
        }

        private async Task SwitchToAccountAsync(string address)
        {
            if (IsAccountOperationBusy) return;
            SetAccountSwitching(true);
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
                        SetAccountError(AuthService.LastError);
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
                    OnPropertyChanged(nameof(AccountButtonText));
                    OnPropertyChanged(nameof(CanCompose));
                    if (_isActive && AuthService.Current != null)
                    {
                        if (_accountOperationBusy || IsLoading) _reloadWhenIdle = true;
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
                SetAccountSwitching(false);
                RefreshSavedAccounts();
                // A canceled load owns its queued follow-up in FinishMailboxLoad.
                // Do not start a replacement here before that load has unwound.
            }
        }

        /// <summary>
        /// Account-dialog add choice: the existing add-account sign-in flow.
        /// Cancel/failure preserves the current account, mailbox and cache.
        /// </summary>
        public async Task AddAccountAsync()
        {
            if (IsAccountOperationBusy || !AuthService.IsAuthenticated) return;
            // Capture the outgoing account's first page and scroll anchor
            // before the dialog. Nothing is cleared here: on cancel/failure
            // the current mailbox, cache, and picker selection stay intact.
            PersistCurrentAccountForSwitch();
            BeginAccountOperation();
            bool signedIn = false;
            try
            {
                // Do not cancel the current mailbox load here: until the
                // authentication transition actually succeeds it is still the
                // current account's work, and an in-flight refresh must finish
                // and keep its rows on cancel/failure. On success the
                // AuthChanged handler cancels obsolete work and queues the new
                // account's reload; the fallback below only covers a
                // notification that has not run yet.
                signedIn = await AuthService.SignInAsync();
                if (!signedIn)
                {
                    // Dialog cancellation is normal; only actual AuthService
                    // errors surface, never a synthetic "cancelled" banner.
                    SetAccountError(AuthService.LastError);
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
                SetAccountError(AuthService.LastError ??
                    LocalizedAccountOperationError(ex, AppStrings.Current.SignInRejected));
                RefreshSavedAccounts();
                return;
            }
            finally
            {
                EndAccountOperation(signedIn);
            }
            if (signedIn && _isActive) await LoadEmailsAsync();
        }

        // A successful load resolves the visible error banner. An
        // account-operation failure raised while this load was already in
        // flight (this load began before the error) stays up until the next
        // refresh that started after it.
        private void ClearResolvedError(bool accountErrorAtStart)
        {
            if (!accountErrorAtStart && _accountError) return;
            LastError = null;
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

        public async Task LoadMoreAsync()
        {
            CheckCacheAccount();
            if (!_isActive || !HasMore || !AuthService.IsAuthenticated || IsMailboxLoading) return;

            // Yield the IMAP slot to an explicit page request. A queued
            // live refresh, account switch or navigation takes precedence.
            if (_isPrefetchLoading)
            {
                var finished = _prefetchFinished;
                if (finished == null) return;
                var account = _cacheAccount;
                var generation = _activeLoadGeneration;
                string key = MailboxKey, cursor = _cursor;
                _prefetchCancelled = true;
                CancelLoad();
                await finished.Task;
                if (!_isActive || IsLoading || !HasMore || _accountOperationBusy ||
                    !ReferenceEquals(account, AuthService.Current) || generation != _activeLoadGeneration ||
                    key != MailboxKey || cursor != _cursor) return;
                _queueAfterLoad = true;
            }
            await LoadMailboxAsync(true);
        }

        private const int MaxSelectedEmailRows = 100;

        private static long MessageUid(string id)
        {
            string folder, validity;
            return NotificationLaunchStore.TryParseStableId(id, out folder, out validity, out long uid) ? uid : 0;
        }

        private static void BoundSelectedRows(ObservableCollection<Email> rows,
            ref string continuation, ref bool hasMore)
        {
            if (rows.Count <= MaxSelectedEmailRows) return;
            while (rows.Count > MaxSelectedEmailRows) rows.RemoveAt(rows.Count - 1);
            if (rows.Count == 0) return;
            // The discarded tail remains reachable by paging from the oldest
            // retained UID; never leave the deeper, now-unreachable cursor.
            continuation = rows[rows.Count - 1].Id;
            hasMore = true;
        }

        private static void BoundAppendedRows(ObservableCollection<Email> rows)
        {
            // Paging moves forward through older mail. Shed already-visited
            // newest rows instead of dropping the page just fetched and
            // repeating the same continuation forever. A refresh restores them.
            while (rows.Count > MaxSelectedEmailRows) rows.RemoveAt(0);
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

        internal event Action<MailCategory> NewestRowInsertedAtTop;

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

            // Keep unchanged rows and their realized containers on refresh.
            // A full read may have recovered a preview beyond the IMAP prefix.
            // Only reuse it for the same immutable folder/validity/UID.
            if (!uidValidityChanged && oldRows.Length != 0)
            {
                var known = new Dictionary<string, Email>(StringComparer.Ordinal);
                foreach (var row in oldRows) known[row.Id] = row;
                for (int i = 0; i < serverRows.Length; i++)
                {
                    var incoming = serverRows[i];
                    if (!known.TryGetValue(incoming.Id, out var existing)) continue;
                    if (incoming.IsPartial && incoming.PreviewLine.Length == 0 && existing.PreviewLine.Length > 0)
                        incoming.Body = incoming.Snippet = existing.PreviewLine;
                    if (existing.SamePreview(incoming)) serverRows[i] = existing;
                }
            }

            // When the server says there are no older rows, its response is the
            // complete mailbox window and obsolete session rows can be removed.
            if (!firstHasMore)
            {
                oldRows = new Email[0];
                hadOlderPages = false;
            }

            long serverOldestUid = serverRows.Length > 0 ? MessageUid(serverRows[serverRows.Length - 1].Id) : 0;
            long oldNewestUid = oldRows.Length > 0 ? MessageUid(oldRows[0].Id) : 0;
            if (hadOlderPages && (serverRows.Length == 0 || oldRows.Length == 0 ||
                (serverOldestUid > oldNewestUid && serverOldestUid - oldNewestUid > 1)))
            {
                // A burst larger than one page can leave a genuine UID gap.
                // Discard the old continuation instead of joining two disjoint
                // windows and making the intervening mail unreachable.
                oldRows = new Email[0];
                hadOlderPages = false;
            }

            var merged = new List<Email>(serverRows.Length + oldRows.Length);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var email in serverRows) if (seen.Add(email.Id)) merged.Add(email);
            long authoritativeOldest = serverOldestUid;
            foreach (var email in oldRows)
            {
                if (seen.Contains(email.Id)) continue;
                // Absence inside (or above) the authoritative newest window is
                // a deletion/move, not an older page to preserve. Only rows
                // strictly older than that window may be appended unchanged.
                long uid = MessageUid(email.Id);
                if (uid > 0 && uid >= authoritativeOldest) continue;
                if (seen.Add(email.Id)) merged.Add(email);
            }
            string sessionCursor = hadOlderPages ? oldCursor : firstCursor;
            bool sessionHasMore = hadOlderPages ? oldHasMore : firstHasMore;
            DateTime loaded = DateTime.UtcNow;

            // KeepItemsInView should hold a scrolled reader's place. At
            // offset zero, however, the anchor is the top of the list, not
            // the former first row which has just moved down.
            var position = CategoryFor(folder, category);
            bool followNewest = position != null && position.ScrollVerticalOffset <= 0.5 &&
                target.Count > 0 && serverRows.Length > 0 &&
                MessageUid(serverRows[0].Id) > MessageUid(target[0].Id);
            CachedMailbox cached;
            if (selected)
            {
                ReplaceEmailRows(target, merged);
                BoundSelectedRows(target, ref sessionCursor, ref sessionHasMore);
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
            if (followNewest)
            {
                position.ResetScrollPosition();
                if (selected) NewestRowInsertedAtTop?.Invoke(position);
            }
            QueuePersistMailbox(account, folder, category, cached);
            if (folder == "INBOX")
            {
                TileMessageStore.Merge(account, serverRows);
                LiveTileService.Refresh();
            }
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

        internal TimeSpan MailboxRetryDelay { get; set; } = TimeSpan.FromSeconds(5);

        private async Task RetryMailboxAsync(long generation, string key)
        {
            // Leave cached mail usable and Refresh enabled during backoff.
            // Any subsequent load, navigation or account change supersedes this attempt.
            await Task.Delay(MailboxRetryDelay);
            if (!_isActive || !_imapUnavailable || _activeLoadGeneration != generation ||
                IsLoading || _accountOperationBusy || key != MailboxKey ||
                !ReferenceEquals(_cacheAccount, AuthService.Current)) return;
            await LoadMailboxAsync(false, retry: true);
        }

        private async Task LoadMailboxAsync(bool append, bool retry = false)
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
            // Keep any visible banner until this load actually resolves it:
            // an account-operation failure raised around this load must
            // survive cancellations and in-flight completions.
            bool accountErrorAtStart = _accountError;
            MailAccount account = null;
            try
            {
                if (!AuthService.IsAuthenticated)
                {
                    _restoringAccount = true;
                    try { await AuthService.InitializeAsync(); }
                    finally { _restoringAccount = false; }
                }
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
                InboxLiveService.MailboxReachable(account);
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
                    BoundAppendedRows(Emails);
                    _cursor = result.NextCursor;
                    HasMore = result.HasMore;
                    SaveCurrentMailbox(false);
                    // Deliberately no disk write: FirstPageCursor still points at
                    // row 25, so restart paging cannot skip rows 26-50.
                    ClearResolvedError(accountErrorAtStart);
                }
                else
                {
                    Func<bool> canApply = () => loadGeneration == _activeLoadGeneration &&
                        !cancellation.IsCancellationRequested && folder == SelectedFolder?.Id &&
                        category == CurrentCategoryId && ReferenceEquals(account, AuthService.Current) &&
                        ReferenceEquals(account, _cacheAccount);
                    await CommitFirstPageAsync(account, folder, category, Emails,
                        result, revision, true, canApply);
                    if (canApply()) ClearResolvedError(accountErrorAtStart);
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
                    if (ex is ImapConnectionException && !append && !_accountError)
                    {
                        _imapUnavailable = true;
                        _lastError = ex.Message;
                        OnPropertyChanged(nameof(LastError));
                        NotifyConnectionState();
                        NotifyEmptyState();
                        if (!retry && _isActive) _ = RetryMailboxAsync(loadGeneration, key);
                    }
                    else if (!_accountError) LastError = ex.Message;
                }
            }
            finally
            {
                FinishMailboxLoad(cancellation);
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
            if (name == nameof(AccountSubtitle))
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HeaderSubtitle)));
        }
    }
}
