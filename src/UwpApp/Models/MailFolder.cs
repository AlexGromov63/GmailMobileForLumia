using System.ComponentModel;
using Windows.UI.Xaml.Controls;
using GmailMobile.Localization;

namespace GmailMobile.Models
{
    /// <summary>
    /// A fixed Gmail mailbox folder. The IMAP name never changes; only the
    /// displayed name follows the selected app language.
    /// </summary>
    public sealed class MailFolder : INotifyPropertyChanged
    {
        public string Id { get; }
        public Symbol Symbol { get; }

        public MailFolder(string id, Symbol symbol)
        {
            Id = id;
            Symbol = symbol;
        }

        public string Name => AppStrings.Current.FolderName(Id);

        public event PropertyChangedEventHandler PropertyChanged;

        public void RefreshLanguage() =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));

        public override string ToString() => Id;
    }
}
