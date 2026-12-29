using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Windows.Storage;
using GmailMobile.Helpers;
using GmailMobile.Localization;
using GmailMobile.Services;

namespace GmailMobile.ViewModels
{
    public class ComposeEmailViewModel : INotifyPropertyChanged
    {
        private readonly MailAccount _composeAccount = AuthService.Current;
        public string FromAddress => _composeAccount?.Address ?? string.Empty;
        internal bool IsCurrentAccount => _composeAccount != null && ReferenceEquals(_composeAccount, AuthService.Current);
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

        internal const int MaxAttachments = 5;
        internal const long MaxAttachmentBytes = 10L * 1024 * 1024;

        public ObservableCollection<OutgoingAttachment> Attachments { get; } =
            new ObservableCollection<OutgoingAttachment>();
        public bool HasAttachments => Attachments.Count > 0;
        public string AttachmentSummary
        {
            get
            {
                long bytes = 0;
                foreach (var file in Attachments) bytes += file.Size;
                var strings = AppStrings.Current;
                return string.Format(strings.Culture, strings.ComposeFiles, Attachments.Count, MaxAttachments,
                    bytes / (1024d * 1024d));
            }
        }

        private OutgoingAttachment _selectedAttachment;
        public OutgoingAttachment SelectedAttachment
        {
            get => _selectedAttachment;
            set { _selectedAttachment = value; OnPropertyChanged(); RemoveAttachmentCommand.RaiseCanExecuteChanged(); }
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
                RemoveAttachmentCommand.RaiseCanExecuteChanged();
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
                RemoveAttachmentCommand.RaiseCanExecuteChanged();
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
        public RelayCommand RemoveAttachmentCommand { get; }

        public ComposeEmailViewModel()
        {
            Attachments.CollectionChanged += (sender, args) =>
            {
                OnPropertyChanged(nameof(HasAttachments));
                OnPropertyChanged(nameof(AttachmentSummary));
            };
            SendCommand = new RelayCommand(async () => await SendAsync(),
                () => IsReady && !IsSending && !string.IsNullOrWhiteSpace(To) && !string.IsNullOrWhiteSpace(Subject));
            RemoveAttachmentCommand = new RelayCommand(() =>
            {
                if (SelectedAttachment == null || !Attachments.Remove(SelectedAttachment)) return;
                SelectedAttachment = Attachments.Count == 0 ? null : Attachments[Attachments.Count - 1];
            }, () => IsReady && !IsSending && SelectedAttachment != null);
        }

        public async Task<bool> AddAttachmentsAsync(IEnumerable<StorageFile> files)
        {
            if (!IsReady || IsSending || files == null) return false;
            IsReady = false;
            try { return await ReadAttachmentsAsync(files); }
            finally { IsReady = true; }
        }

        private async Task<bool> ReadAttachmentsAsync(IEnumerable<StorageFile> files)
        {
            LastError = null;
            var selected = new List<StorageFile>(files);
            if (selected.Count == 0) return true;
            if (Attachments.Count + selected.Count > MaxAttachments)
            {
                LastError = AppStrings.Current.AttachmentLimit;
                return false;
            }
            var loaded = new List<OutgoingAttachment>(selected.Count);
            long total = 0;
            foreach (var existing in Attachments) total += existing.Size;
            try
            {
                foreach (var file in selected)
                {
                    long remaining = MaxAttachmentBytes - total;
                    var attachment = await OutgoingAttachment.CreateAsync(file, remaining);
                    total += attachment.Size;
                    loaded.Add(attachment);
                }
            }
            catch (AttachmentTooLargeException)
            {
                LastError = AppStrings.Current.AttachmentTooLarge;
                return false;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                LastError = AppStrings.Current.AttachmentReadFailed;
                return false;
            }
            if (IsSending) return false;
            foreach (var attachment in loaded) Attachments.Add(attachment);
            if (Attachments.Count > 0) SelectedAttachment = Attachments[Attachments.Count - 1];
            return true;
        }

        public async Task<bool> SendAsync()
        {
            if (!IsReady || IsSending) return false;
            if (string.IsNullOrWhiteSpace(To) || string.IsNullOrWhiteSpace(Subject))
            {
                LastError = AppStrings.Current.ComposeNeedsFields;
                return false;
            }

            if (!ReferenceEquals(_composeAccount, AuthService.Current))
            {
                LastError = AppStrings.Current.MessageMoved;
                return false;
            }
            IsSending = true;
            LastError = null;
            try
            {
                var ok = await EmailService.SendEmailAsync(To, Subject, Body, Attachments);
                if (!ok)
                {
                    LastError = EmailService.LastSendMayHaveBeenAccepted
                        ? AppStrings.Current.SendingOutcomeUnknown
                        : EmailService.LastSendError ?? AppStrings.Current.SendingFailed;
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
