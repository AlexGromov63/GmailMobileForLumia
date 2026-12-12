using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using GmailMobile.Helpers;
using GmailMobile.Models;
using GmailMobile.Services;

namespace GmailMobile.ViewModels
{
    public class EmailDetailViewModel : INotifyPropertyChanged
    {
        private Email _selectedEmail;
        public Email SelectedEmail
        {
            get => _selectedEmail;
            set
            {
                _selectedEmail = value;
                OnPropertyChanged();
                DeleteEmailCommand.RaiseCanExecuteChanged();
            }
        }

        private bool _isDeleting;
        public bool IsDeleting
        {
            get => _isDeleting;
            private set
            {
                _isDeleting = value;
                OnPropertyChanged();
                DeleteEmailCommand.RaiseCanExecuteChanged();
            }
        }

        private string _lastError;
        public string LastError
        {
            get => _lastError;
            private set { _lastError = value; OnPropertyChanged(); }
        }

        /// <summary>Raised (on the UI thread) after a successful delete so the page can navigate back.</summary>
        public event Action DeleteSucceeded;

        public RelayCommand DeleteEmailCommand { get; }

        public EmailDetailViewModel()
        {
            DeleteEmailCommand = new RelayCommand(async () => await DeleteSelectedEmailAsync(),
                () => !IsDeleting && SelectedEmail != null && !string.IsNullOrEmpty(SelectedEmail.Id));
        }

        public async Task<bool> DeleteSelectedEmailAsync()
        {
            if (SelectedEmail == null || IsDeleting) return false;

            IsDeleting = true;
            LastError = null;
            try
            {
                var ok = await EmailService.DeleteEmailAsync(SelectedEmail.Id);
                if (ok)
                {
                    DeleteSucceeded?.Invoke();
                    return true;
                }
                LastError = "The email could not be deleted.";
                return false;
            }
            catch (Exception ex)
            {
                LastError = "Delete failed: " + ex.Message;
                return false;
            }
            finally
            {
                IsDeleting = false;
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
