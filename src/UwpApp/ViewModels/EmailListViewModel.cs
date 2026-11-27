using System.Collections.ObjectModel;
using GmailMobile.Services;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Linq;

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
                    var _ = LoadEmailsAsync();
                }
            }
        }

        public ObservableCollection<Email> Emails { get; } = new();

        public EmailListViewModel()
        {
            // Initial load
            var _ = LoadEmailsAsync();
            EmailService.EmailDeleted += OnEmailDeleted;
        }

        private async Task LoadEmailsAsync()
        {
            Emails.Clear();
            var service = new Services.EmailService();
            var items = await service.GetEmailsAsync(SelectedFolder);
            foreach(var item in items) Emails.Add(item);
        }

        private void OnEmailDeleted(string emailId)
        {
            var toRemove = Emails.FirstOrDefault(e => e.Id == emailId);
            if (toRemove != null) Emails.Remove(toRemove);
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
