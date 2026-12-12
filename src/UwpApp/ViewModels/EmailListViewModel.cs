using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Threading.Tasks;
using GmailMobile.Models;
using GmailMobile.Services;
using System.Linq;
using Windows.UI.Xaml;

namespace GmailMobile.ViewModels
{
    public class EmailListViewModel : INotifyPropertyChanged
    {
        private string _selectedFolder = "Inbox";
        public string SelectedFolder
        {
            get => _selectedFolder;
            set
            {
                if (_selectedFolder != value)
                {
                    _selectedFolder = value;
                    OnPropertyChanged(nameof(SelectedFolder));
                }
            }
        }

        public ObservableCollection<Email> Emails { get; } = new ObservableCollection<Email>();

        private readonly DispatcherTimer _refreshTimer = new DispatcherTimer();

        public EmailListViewModel()
        {
            // Initial load
            _ = LoadEmailsAsync();
            EmailService.EmailDeleted += OnEmailDeleted;

            _refreshTimer.Interval = TimeSpan.FromSeconds(60);
            _refreshTimer.Tick += async (s, e) => await LoadEmailsAsync();
            _refreshTimer.Start();
        }

        public string LastError { get; private set; }

        private async Task LoadEmailsAsync()
        {
            try
            {
                Emails.Clear();
                var items = await EmailService.GetEmailsAsync("me");
                foreach (var item in items)
                    Emails.Add(item);
                LastError = null;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                OnPropertyChanged(nameof(LastError));
            }
        }

        private void OnEmailDeleted(string emailId)
        {
            var toRemove = Emails.FirstOrDefault(e => e.Id == emailId);
            if (toRemove != null) Emails.Remove(toRemove);
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}