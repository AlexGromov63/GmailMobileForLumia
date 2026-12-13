using System;
using System.Collections.ObjectModel;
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
                _selectedCategory = value;
                OnPropertyChanged();
                NotifyEmptyState();
                if (_isActive)
                {
                    Emails.Clear();
                    LastError = null;
                    _lastLoadedUtc = null;
                    NotifyEmptyState();
                    _ = LoadEmailsAsync();
                }
            }
        }

        public bool ShowCategories => SelectedFolder?.Id == "INBOX";

        private MailFolder _selectedFolder;
        public MailFolder SelectedFolder
        {
            get => _selectedFolder;
            set
            {
                if (value == null || _selectedFolder == value) return;
                _selectedFolder = value;
                Emails.Clear();
                LastError = null;
                _lastLoadedUtc = null;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ShowCategories));
                NotifyEmptyState();
                if (_isActive) _ = LoadEmailsAsync();
            }
        }

        public bool CanCompose => AuthService.IsAuthenticated;
        public string SignInOutText => AuthService.IsAuthenticated
            ? AppStrings.Current.SignOut
            : AppStrings.Current.SignIn;

        public RelayCommand RefreshCommand { get; }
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

            RefreshCommand = new RelayCommand(async () => await LoadEmailsAsync(), () => !IsLoading);
            SignInOutCommand = new RelayCommand(async () => await SignInOrOutAsync(), () => !IsLoading);
        }

        /// <summary>Called from MainPage.OnNavigatedTo.</summary>
        public void Activate()
        {
            _isActive = true;
            AppStrings.Current.LanguageChanged += OnLanguageChanged;
            bool languageChanged = ApplyLanguageIfNeeded();
            if (!_subscribed)
            {
                EmailService.EmailDeleted += OnEmailDeleted;
                _subscribed = true;
            }

            // Returning from a message must not re-download the mailbox or reset
            // the scroll position. Reload only for a language change or stale data.
            if (languageChanged && AuthService.IsAuthenticated)
                _ = LoadEmailsAsync();
            else
                RefreshIfStale();
        }

        /// <summary>Called from MainPage.OnNavigatedFrom: unhooks events (no leaks).</summary>
        public void Deactivate()
        {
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
            if (_revision != EmailService.Revision || !_lastLoadedUtc.HasValue || !string.IsNullOrEmpty(LastError) ||
                DateTime.UtcNow - _lastLoadedUtc.Value > StaleAfter)
                _ = LoadEmailsAsync();
        }

        private void OnLanguageChanged(object sender, EventArgs e)
        {
            _appliedLanguage = AppStrings.Current.LanguageCode;
            ApplyLanguage();
            if (_isActive && AuthService.IsAuthenticated)
                _ = LoadEmailsAsync(); // rebuild the list so dates use the new culture.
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

            OnPropertyChanged(nameof(SignInOutText));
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
                    await AuthService.SignOutAsync();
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
                if (!AuthService.IsAuthenticated) Emails.Clear();
                OnPropertyChanged(nameof(SignInOutText));
                OnPropertyChanged(nameof(CanCompose));
                IsLoading = false;
            }
            await LoadEmailsAsync();
        }

        private string CurrentCategoryId =>
            ShowCategories ? SelectedCategory?.Id : null;

        public async Task LoadEmailsAsync()
        {
            // Commands and folder/category bindings run on the UI thread.
            if (IsLoading)
            {
                _reloadWhenIdle = true;
                return;
            }
            var cancellation = new CancellationTokenSource();
            _loadCancellation = cancellation;
            IsLoading = true;
            try
            {
                if (!AuthService.IsAuthenticated)
                    await AuthService.InitializeAsync();

                if (!AuthService.IsAuthenticated)
                {
                    // The empty state is the sign-in prompt; only surface a real error.
                    LastError = AuthService.LastError;
                    return;
                }

                OnPropertyChanged(nameof(CanCompose));
                // Coalesce folder or category changes while an IMAP request is in flight.
                while (true)
                {
                    cancellation.Token.ThrowIfCancellationRequested();
                    var folder = SelectedFolder?.Id;
                    var category = CurrentCategoryId;
                    if (string.IsNullOrEmpty(folder)) return;
                    long revision = EmailService.Revision;
                    Email[] emails;
                    try
                    {
                        emails = await EmailService.GetEmailsAsync(folder, 25, category, cancellation.Token);
                    }
                    catch (Exception) when ((folder != SelectedFolder?.Id || category != CurrentCategoryId) && AuthService.IsAuthenticated)
                    {
                        continue;
                    }
                    if (folder != SelectedFolder?.Id || category != CurrentCategoryId) continue;

                    Emails = new ObservableCollection<Email>(emails);
                    LastError = null;
                    _lastLoadedUtc = DateTime.UtcNow;
                    _revision = revision;
                    _reloadWhenIdle = false;
                    return;
                }
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                // Navigation cancelled an obsolete request; this is not an error.
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
            }
            finally
            {
                if (ReferenceEquals(_loadCancellation, cancellation)) _loadCancellation = null;
                cancellation.Dispose();
                if (!AuthService.IsAuthenticated) Emails.Clear();
                OnPropertyChanged(nameof(SignInOutText));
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
