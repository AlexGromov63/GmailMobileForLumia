using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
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
            private set
            {
                _isLoading = value;
                OnPropertyChanged();
                RefreshCommand.RaiseCanExecuteChanged();
                SignInOutCommand.RaiseCanExecuteChanged();
            }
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
                    Emails.Clear();
                    LastError = null;
                    OnPropertyChanged();
                    _ = LoadEmailsAsync();
                }
            }
        }

        public bool CanCompose => AuthService.IsAuthenticated;
        public string SignInOutText => AuthService.IsAuthenticated ? "Sign Out" : "Sign In";

        public RelayCommand RefreshCommand { get; }
        public RelayCommand SignInOutCommand { get; }

        private readonly DispatcherTimer _refreshTimer = new DispatcherTimer();
        private bool _subscribed;

        public MainPageViewModel()
        {
            RefreshCommand = new RelayCommand(async () => await LoadEmailsAsync(), () => !IsLoading);
            SignInOutCommand = new RelayCommand(async () => await SignInOrOutAsync(), () => !IsLoading);

            _refreshTimer.Interval = TimeSpan.FromSeconds(60);
            _refreshTimer.Tick += async (s, e) =>
            {
                if (AuthService.IsAuthenticated) await LoadEmailsAsync();
            };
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
            if (IsLoading) return;
            IsLoading = true;
            try
            {
                if (AuthService.IsAuthenticated)
                {
                    await AuthService.SignOutAsync();
                    Emails.Clear();
                    LastError = null;
                    return;
                }

                if (!await AuthService.SignInAsync())
                {
                    LastError = AuthService.LastError ?? "Sign-in was cancelled.";
                    return;
                }
                Emails.Clear();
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

        public async Task LoadEmailsAsync()
        {
            // Commands, folder bindings and DispatcherTimer all run on the UI thread.
            if (IsLoading) return;
            IsLoading = true;
            try
            {
                if (!AuthService.IsAuthenticated)
                    await AuthService.InitializeAsync();

                if (!AuthService.IsAuthenticated)
                {
                    LastError = AuthService.LastError ?? "Please sign in to load your emails.";
                    return;
                }

                OnPropertyChanged(nameof(CanCompose));
                // Coalesce folder changes while an IMAP request is in flight.
                while (true)
                {
                    var folder = SelectedFolder;
                    Email[] emails;
                    try
                    {
                        emails = await EmailService.GetEmailsAsync(folder);
                    }
                    catch (Exception) when (folder != SelectedFolder && AuthService.IsAuthenticated)
                    {
                        continue;
                    }
                    if (folder != SelectedFolder) continue;

                    Emails = new ObservableCollection<Email>(emails);
                    LastError = null;
                    return;
                }
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
            }
            finally
            {
                if (!AuthService.IsAuthenticated) Emails.Clear();
                OnPropertyChanged(nameof(SignInOutText));
                OnPropertyChanged(nameof(CanCompose));
                IsLoading = false;
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
