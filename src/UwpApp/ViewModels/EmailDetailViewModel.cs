using System.ComponentModel;
using System.Runtime.CompilerServices;
using GmailMobile.Models;
using GmailMobile.Helpers;
using System.Threading.Tasks;
using GmailMobile.Services;

namespace GmailMobile.ViewModels
{
    public class EmailDetailViewModel : INotifyPropertyChanged
    {
        private Email _selectedEmail = new Email();
        public Email SelectedEmail
        {
            get => _selectedEmail;
            set { _selectedEmail = value; OnPropertyChanged(); }
        }

        public RelayCommand DeleteEmailCommand { get; }

        public EmailDetailViewModel()
        {
            DeleteEmailCommand = new RelayCommand(async () => await DeleteSelectedEmail(), () => SelectedEmail != null && !string.IsNullOrEmpty(SelectedEmail.Id));
        }

        private async Task DeleteSelectedEmail()
        {
            if (SelectedEmail == null) return;
            await Services.EmailService.DeleteEmailAsync(SelectedEmail.Id);
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
