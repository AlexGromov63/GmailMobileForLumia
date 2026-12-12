using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using GmailMobile.Models;
using GmailMobile.Services;
using Windows.UI.Xaml;
using System;
using System.Linq;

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

        public string LastError { get; private set; }

        private readonly DispatcherTimer _refreshTimer = new DispatcherTimer();

        public MainPageViewModel()
        {
            _ = LoadEmailsAsync();
            EmailService.EmailDeleted += OnEmailDeleted;

            _refreshTimer.Interval = TimeSpan.FromSeconds(60);
            _refreshTimer.Tick += async (s, e) => await LoadEmailsAsync();
            _refreshTimer.Start();
        }

        private void OnEmailDeleted(string emailId)
        {
            var toRemove = Emails.FirstOrDefault(e => e.Id == emailId);
            if (toRemove != null) Emails.Remove(toRemove);
        }

        private async Task LoadEmailsAsync()
        {
            try
            {
                // Ensure authentication is ready
                await AuthService.InitializeAsync();

                // Use "me" as the account id (the signed-in user)
                var emails = await EmailService.GetEmailsAsync("me");
                Emails.Clear();
                foreach (var email in emails)
                {
                    Emails.Add(email);
                }
                LastError = null;
                OnPropertyChanged(nameof(LastError));
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                OnPropertyChanged(nameof(LastError));
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}