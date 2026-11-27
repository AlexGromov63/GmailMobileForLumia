using System;
using System.Threading.Tasks;
using GmailMobile.Services;

namespace GmailMobile.ViewModels
{
    public class ComposeEmailViewModel
    {
        public string To { get; set; } = string.Empty;
        public string Subject { get; set; } = string.Empty;
        public string Body { get; set; } = string.Empty;

        public RelayCommand SendCommand { get; }

        public ComposeEmailViewModel()
        {
            SendCommand = new RelayCommand(async () => await SendEmailAsync(), () => !string.IsNullOrWhiteSpace(To) && !string.IsNullOrWhiteSpace(Subject));
        }

        private async Task SendEmailAsync()
        {
            await EmailService.SendEmailAsync(To, Subject, Body);
        }
    }
}
