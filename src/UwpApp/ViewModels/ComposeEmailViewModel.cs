using System;
using System.Threading.Tasks;
using GmailMobile.Services;
using GmailMobile.Helpers;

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
            SendCommand = new RelayCommand(async () => await SendAsync(), () => !string.IsNullOrWhiteSpace(To) && !string.IsNullOrWhiteSpace(Subject));
        }

        public async Task SendAsync()
        {
            await EmailService.SendEmailAsync(To, Subject, Body);
        }
    }
}
