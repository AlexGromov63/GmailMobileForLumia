using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using GmailMobile.Helpers;
using GmailMobile.Localization;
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

        private bool _isLoading;
        public bool IsLoading
        {
            get => _isLoading;
            private set
            {
                _isLoading = value;
                OnPropertyChanged();
                DeleteEmailCommand.RaiseCanExecuteChanged();
            }
        }

        public async Task OpenAsync(Email preview)
        {
            SelectedEmail = preview;
            if (preview.IsPartial)
            {
                IsLoading = true;
                try { SelectedEmail = await EmailService.GetEmailAsync(preview.Id); }
                catch (Exception ex) { LastError = AppStrings.Current.ShowingPreview + " " + ex.Message; return; }
                finally { IsLoading = false; }
            }
            if (SelectedEmail.IsPartial) LastError = AppStrings.Current.ShowingFirst4Mb;
            else if (string.IsNullOrEmpty(SelectedEmail.Body)) LastError = AppStrings.Current.NoReadableText;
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
                () => !IsLoading && !IsDeleting && SelectedEmail != null && !SelectedEmail.IsInTrash && !string.IsNullOrEmpty(SelectedEmail.Id));
        }

        public async Task<bool> DeleteSelectedEmailAsync()
        {
            if (!DeleteEmailCommand.CanExecute(null)) return false;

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
                LastError = AppStrings.Current.CouldNotDelete;
                return false;
            }
            catch (Exception ex)
            {
                LastError = AppStrings.Current.DeleteFailed + " " + ex.Message;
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
