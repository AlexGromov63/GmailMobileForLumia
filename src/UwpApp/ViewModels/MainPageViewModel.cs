using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using GmailMobile.Helpers;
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
            set { _emails = value; OnPropertyChanged(); }
        }

        private string _lastError;
        public string LastError
        {
            get => _lastError;
            private set { _lastError = value; OnPropertyChanged(); }
        }

        private bool _isLoading;
        public bool IsLoading
        {
            get => _isLoading;
            private set { _isLoading = value; OnPropertyChanged(); }
        }

        public List<string> Folders { get; } = new List<string> { "INBOX", "SENT", "DRAFTS", "TRASH" };

        private string _selectedFolder = "INBOX";
        public string SelectedFolder
        {
            get => _selectedFolder;
            set
            {
                if (_selectedFolder != value && Folders.Contains(value))
                {
                    _selectedFolder = value;
                    OnPropertyChanged();
                    _ = LoadEmailsAsync();
                }
            }
        }

        public string SignInOutText => AuthService.IsAuthenticated ? "Sign Out" : "Sign In";

        public RelayCommand RefreshCommand { get; }
        public RelayCommand SignInOutCommand { get; }

        private readonly DispatcherTimer _refreshTimer = new DispatcherTimer();
        private int _fetchInFlight; // Interlocked guard against overlapping refreshes
        private bool _subscribed;

        public MainPageViewModel()
        {
            RefreshCommand = new RelayCommand(async () => await LoadEmailsAsync(), () => !IsLoading);
            SignInOutCommand = new RelayCommand(async () => await SignInOrOutAsync());

            _refreshTimer.Interval = TimeSpan.FromSeconds(60);
            _refreshTimer.Tick += async (s, e) => await LoadEmailsAsync();
        }

        /// <summary>Called from MainPage.OnNavigatedTo.</summary>
        public void Activate()
        {
            if (!_subscribed)
            {
                EmailService.EmailDeleted += OnEmailDeleted;
                _subscribed = true;
            }
            _refreshTimer.Start();
            _ = LoadEmailsAsync();
        }

        /// <summary>Called from MainPage.OnNavigatedFrom: stops timers and unhooks events (no leaks).</summary>
        public void Deactivate()
        {
            _refreshTimer.Stop();
            if (_subscribed)
            {
                EmailService.EmailDeleted -= OnEmailDeleted;
                _subscribed = false;
            }
        }

        private void OnEmailDeleted(string emailId)
        {
            // EmailService marshals this event onto the UI thread.
            var toRemove = Emails.FirstOrDefault(e => e.Id == emailId);
            if (toRemove != null) Emails.Remove(toRemove);
        }

        private async Task SignInOrOutAsync()
        {
            if (AuthService.IsAuthenticated)
            {
                AuthService.SignOut();
                Emails.Clear();
                LastError = null;
            }
            else
            {
                IsLoading = true;
                var ok = await AuthService.SignInAsync();
                IsLoading = false;
                if (!ok)
                {
                    LastError = AuthService.LastError ?? "Sign-in was cancelled.";
                }
            }
            OnPropertyChanged(nameof(SignInOutText));
            if (AuthService.IsAuthenticated) await LoadEmailsAsync();
        }

        public async Task LoadEmailsAsync()
        {
            // Prevent overlapping timer/manual refreshes.
            if (Interlocked.CompareExchange(ref _fetchInFlight, 1, 0) != 0) return;
            IsLoading = true;
            try
            {
                if (!AuthService.IsAuthenticated)
                {
                    await AuthService.InitializeAsync();
                    OnPropertyChanged(nameof(SignInOutText));
                }

                if (!AuthService.IsAuthenticated)
                {
                    LastError = AuthService.LastError ?? "Please sign in to load your emails.";
                    return;
                }

                var emails = await EmailService.GetEmailsAsync(SelectedFolder);

                // Only replace the list after a successful fetch so transient
                // network errors never wipe the currently displayed emails.
                var replacement = new ObservableCollection<Email>(emails);
                Emails = replacement;
                LastError = null;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
            }
            finally
            {
                IsLoading = false;
                Interlocked.Exchange(ref _fetchInFlight, 0);
                RefreshCommand.RaiseCanExecuteChanged();
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
