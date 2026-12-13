using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using GmailMobile.Helpers;
using GmailMobile.Localization;
using GmailMobile.Services;

namespace GmailMobile.ViewModels
{
    public class ComposeEmailViewModel : INotifyPropertyChanged
    {
        private string _to = string.Empty;
        public string To
        {
            get => _to;
            set
            {
                if (_to != value)
                {
                    _to = value;
                    OnPropertyChanged();
                    SendCommand.RaiseCanExecuteChanged();
                }
            }
        }

        private string _subject = string.Empty;
        public string Subject
        {
            get => _subject;
            set
            {
                if (_subject != value)
                {
                    _subject = value;
                    OnPropertyChanged();
                    SendCommand.RaiseCanExecuteChanged();
                }
            }
        }

        private string _body = string.Empty;
        public string Body
        {
            get => _body;
            set
            {
                if (_body == value) return;
                _body = value;
                OnPropertyChanged();
            }
        }

        private bool _isReady;
        public bool IsReady
        {
            get => _isReady;
            set
            {
                _isReady = value;
                OnPropertyChanged();
                SendCommand.RaiseCanExecuteChanged();
            }
        }

        private bool _isSending;
        public bool IsSending
        {
            get => _isSending;
            private set
            {
                _isSending = value;
                OnPropertyChanged();
                SendCommand.RaiseCanExecuteChanged();
            }
        }

        private string _lastError;
        public string LastError
        {
            get => _lastError;
            private set { _lastError = value; OnPropertyChanged(); }
        }

        /// <summary>Raised (on the UI thread) after a successful send so the page can navigate back.</summary>
        public event Action SendSucceeded;

        public RelayCommand SendCommand { get; }

        public ComposeEmailViewModel()
        {
            SendCommand = new RelayCommand(async () => await SendAsync(),
                () => IsReady && !IsSending && !string.IsNullOrWhiteSpace(To) && !string.IsNullOrWhiteSpace(Subject));
        }

        public async Task<bool> SendAsync()
        {
            if (!IsReady || IsSending) return false;
            if (string.IsNullOrWhiteSpace(To) || string.IsNullOrWhiteSpace(Subject))
            {
                LastError = AppStrings.Current.ComposeNeedsFields;
                return false;
            }

            IsSending = true;
            LastError = null;
            try
            {
                var ok = await EmailService.SendEmailAsync(To, Subject, Body);
                if (!ok)
                {
                    LastError = EmailService.LastSendError ?? AppStrings.Current.SendingFailed;
                    return false;
                }
                SendSucceeded?.Invoke();
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return false;
            }
            finally
            {
                IsSending = false;
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
