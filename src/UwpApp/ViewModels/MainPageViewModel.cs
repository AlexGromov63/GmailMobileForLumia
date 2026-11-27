using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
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

        public MainPageViewModel()
        {
            LoadEmails();
        }

        private async void LoadEmails()
        {
            var emailStrings = await EmailService.FetchEmailsAsync("primary");
            Emails.Clear();
            foreach (var body in emailStrings)
                Emails.Add(new Email { Body = body, Subject = "Demo", Timestamp = DateTime.Now });
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
