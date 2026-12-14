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
        private ObservableCollection<Email> _emails = new ObservableCollection<Email>();
        public ObservableCollection<Email> Emails
        {
            get => _emails;
            set
            {
                _emails = value;
                if (ShowCategories) SelectedCategory?.SetEmails(value);
                OnPropertyChanged();
                NotifyEmptyState();
            }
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
                NotifyEmptyState();
            }
        }

        public bool ShowEmptyState => !IsLoading && Emails.Count == 0;

        public string EmptyStateTitle
        {
            get
            {
                var strings = AppStrings.Current;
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
                SaveCurrentMailbox();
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
                SaveCurrentMailbox();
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

        public RelayCommand RefreshCommand { get; }
        public RelayCommand LoadMoreCommand { get; }
        private bool _hasMore;
        public bool HasMore
        {
            get => _hasMore;
            private set { _hasMore = value; if (ShowCategories && SelectedCategory != null) SelectedCategory.HasMore = value; OnPropertyChanged(); LoadMoreCommand.RaiseCanExecuteChanged(); }
        }
        private string _cursor;
        private MailAccount _cacheAccount;
        private sealed class CachedMailbox
        {
            internal Email[] Emails;
            internal string Cursor;
            internal bool HasMore;
            internal DateTime Loaded;
            internal long Revision;
        }
        private readonly Dictionary<string, CachedMailbox> _cache = new Dictionary<string, CachedMailbox>();
        private string MailboxKey => SelectedFolder?.Id + "/" + CurrentCategoryId;

        private void CheckCacheAccount()
        {
            if (ReferenceEquals(_cacheAccount, AuthService.Current)) return;
            _cacheAccount = AuthService.Current;
            OnPropertyChanged(nameof(AccountSubtitle));
            _cache.Clear();
            foreach (var category in Categories) { category.SetEmails(new ObservableCollection<Email>()); category.HasMore = false; }
            Emails.Clear();
            _cursor = null; HasMore = false; _lastLoadedUtc = null;
        }

        private void SaveCurrentMailbox(bool leaving = true)
        {
            if (!_lastLoadedUtc.HasValue || !ReferenceEquals(_cacheAccount, AuthService.Current)) return;
            // Retain only compact previews for inactive mailboxes. Further pages
            // can be fetched again from the last retained UID, without gaps.
            var rows = Emails.Take(100).ToArray();
            bool trimmed = Emails.Count > rows.Length;
            _cache[MailboxKey] = new CachedMailbox { Emails = rows,
                Cursor = trimmed ? rows[rows.Length - 1].Id : _cursor,
                HasMore = trimmed || HasMore, Loaded = _lastLoadedUtc.Value, Revision = _revision };
            if (ShowCategories && SelectedCategory != null)
            {
                SelectedCategory.SetEmails(leaving ? new ObservableCollection<Email>(rows) : Emails);
                SelectedCategory.HasMore = leaving ? trimmed || HasMore : HasMore;
            }
        }

        private void SwitchMailbox()
        {
            CheckCacheAccount();
            CancelLoad();
            LastError = null;
            _lastLoadedUtc = null; _cursor = null; HasMore = false;
            if (_cache.TryGetValue(MailboxKey, out CachedMailbox cached) &&
                cached.Revision == EmailService.Revision && DateTime.UtcNow - cached.Loaded < StaleAfter)
            {
                foreach (var row in cached.Emails) row.RefreshLanguage();
                Emails = new ObservableCollection<Email>(cached.Emails);
                _cursor = cached.Cursor; HasMore = cached.HasMore;
                _lastLoadedUtc = cached.Loaded; _revision = cached.Revision;
                _reloadWhenIdle = false;
            }
            else
            {
                Emails = new ObservableCollection<Email>();
                if (_isActive) _ = LoadEmailsAsync();
            }
            NotifyEmptyState();
        }

        public void SwitchCategory(int direction)
        {
            if (!ShowCategories || Categories.Count == 0 || direction == 0) return;
            int index = Categories.IndexOf(SelectedCategory);
            SelectedCategory = Categories[(index + (direction > 0 ? 1 : -1) + Categories.Count) % Categories.Count];
        }
        public RelayCommand SignInOutCommand { get; }

        private static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(5);
        private bool _subscribed;
        private bool _isActive;
        private string _appliedLanguage;
        private DateTime? _lastLoadedUtc;
        private long _revision;
        private CancellationTokenSource _loadCancellation;
        private bool _reloadWhenIdle;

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

            LoadMoreCommand = new RelayCommand(async () => await LoadMoreAsync(),
                () => _isActive && !IsLoading && HasMore && AuthService.IsAuthenticated);
            foreach (var category in Categories) category.LoadMoreCommand = LoadMoreCommand;
            RefreshCommand = new RelayCommand(async () => await LoadEmailsAsync(), () => !IsLoading);
            SignInOutCommand = new RelayCommand(async () => await SignInOrOutAsync(), () => !IsLoading);
        }

        /// <summary>Called from MainPage.OnNavigatedTo.</summary>
        public void Activate()
        {
            _isActive = true;
            CheckCacheAccount();
            AppStrings.Current.LanguageChanged += OnLanguageChanged;
            ApplyLanguageIfNeeded();
            if (!_subscribed)
            {
                EmailService.EmailDeleted += OnEmailDeleted;
                _subscribed = true;
            }

            // Language changes update cached rows locally, including offline.
            // Returning from a page refreshes only stale or changed mailboxes.
            RefreshIfStale();
        }

        /// <summary>Called from MainPage.OnNavigatedFrom: unhooks events (no leaks).</summary>
        public void Deactivate()
        {
            SaveCurrentMailbox(false);
            _isActive = false;
            AppStrings.Current.LanguageChanged -= OnLanguageChanged;
            CancelLoad();
            if (_subscribed)
            {
                EmailService.EmailDeleted -= OnEmailDeleted;
                _subscribed = false;
            }
        }

        private void CancelLoad()
        {
            var cancellation = _loadCancellation;
            _loadCancellation = null;
            if (cancellation == null) return;
            cancellation.Cancel();
        }

        /// <summary>Refreshes after resume or navigation only when the data is stale.</summary>
        public void RefreshIfStale()
        {
            if (!_isActive) return;
            if (IsLoading)
            {
                // A refresh cancelled while navigating away may still be unwinding.
                _reloadWhenIdle = true;
                return;
            }
            if (!AuthService.IsAuthenticated || _revision != EmailService.Revision || !_lastLoadedUtc.HasValue || !string.IsNullOrEmpty(LastError) ||
                DateTime.UtcNow - _lastLoadedUtc.Value > StaleAfter)
                _ = LoadEmailsAsync();
        }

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
            foreach (var folder in Folders)
                folder.RefreshLanguage();
            foreach (var category in Categories)
                category.RefreshLanguage();
            foreach (var email in Emails)
                email.RefreshLanguage();

            OnPropertyChanged(nameof(SignInOutText));
            OnPropertyChanged(nameof(AccountSubtitle));
            OnPropertyChanged(nameof(CanCompose));
            NotifyEmptyState();
        }

        private void OnEmailDeleted(string emailId)
        {
            // EmailService marshals this event onto the UI thread.
            var toRemove = Emails.FirstOrDefault(e => e.Id == emailId);
            if (toRemove != null) Emails.Remove(toRemove);
            NotifyEmptyState();
        }

        private async Task SignInOrOutAsync()
        {
            if (IsLoading) return;
            IsLoading = true;
            try
            {
                if (AuthService.IsAuthenticated)
                {
                    var strings = AppStrings.Current;
                    var confirmation = new ContentDialog
                    {
                        Title = strings.SignOutConfirmTitle,
                        Content = string.Format(strings.Culture, strings.SignOutConfirmMessage, AccountSubtitle),
                        PrimaryButtonText = strings.SignOut,
                        CloseButtonText = strings.Cancel,
                        DefaultButton = ContentDialogButton.Close
                    };
                    if (await confirmation.ShowAsync() != ContentDialogResult.Primary) return;
                    await AuthService.SignOutAsync();
                    CheckCacheAccount();
                    Emails.Clear();
                    LastError = null;
                    _lastLoadedUtc = null;
                    return;
                }

                if (!await AuthService.SignInAsync())
                {
                    LastError = AuthService.LastError ?? AppStrings.Current.SignInCancelled;
                    return;
                }
                Emails.Clear();
                _lastLoadedUtc = null;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return;
            }
            finally
            {
                if (!AuthService.IsAuthenticated) CheckCacheAccount();
                OnPropertyChanged(nameof(SignInOutText));
                OnPropertyChanged(nameof(AccountSubtitle));
                OnPropertyChanged(nameof(CanCompose));
                IsLoading = false;
            }
            await LoadEmailsAsync();
        }

        private string CurrentCategoryId =>
            ShowCategories ? SelectedCategory?.Id : null;

        public Task LoadEmailsAsync() => LoadMailboxAsync(false);
        public Task LoadMoreAsync()
        {
            CheckCacheAccount();
            return !IsLoading && HasMore && _isActive && AuthService.IsAuthenticated
                ? LoadMailboxAsync(true) : Task.CompletedTask;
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
            var folder = SelectedFolder?.Id;
            var category = CurrentCategoryId;
            var cursor = append ? _cursor : null;
            IsLoading = true;
            LastError = null;
            try
            {
                if (!AuthService.IsAuthenticated) await AuthService.InitializeAsync();
                CheckCacheAccount();
                if (!AuthService.IsAuthenticated)
                {
                    LastError = AuthService.LastError;
                    return;
                }
                if (string.IsNullOrEmpty(folder)) return;
                long revision = EmailService.Revision;
                var result = await EmailService.GetMailboxPageAsync(folder, category, cursor, cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                if (folder != SelectedFolder?.Id || category != CurrentCategoryId) return;
                if (append)
                {
                    var seen = new HashSet<string>(Emails.Select(email => email.Id));
                    foreach (var email in result.Emails)
                        if (seen.Add(email.Id)) Emails.Add(email);
                }
                else Emails = new ObservableCollection<Email>(result.Emails);
                _cursor = result.NextCursor;
                HasMore = result.HasMore;
                _lastLoadedUtc = DateTime.UtcNow;
                _revision = revision;
                SaveCurrentMailbox(false);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (!cancellation.IsCancellationRequested) LastError = ex.Message;
            }
            finally
            {
                if (ReferenceEquals(_loadCancellation, cancellation)) _loadCancellation = null;
                cancellation.Dispose();
                if (!AuthService.IsAuthenticated) CheckCacheAccount();
                OnPropertyChanged(nameof(SignInOutText));
                OnPropertyChanged(nameof(AccountSubtitle));
                OnPropertyChanged(nameof(CanCompose));
                IsLoading = false;
                if (_reloadWhenIdle && _isActive)
                {
                    _reloadWhenIdle = false;
                    _ = LoadEmailsAsync();
                }
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
