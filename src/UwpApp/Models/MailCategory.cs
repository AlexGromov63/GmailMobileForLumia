using System.ComponentModel;
using System.Collections.ObjectModel;
using GmailMobile.Helpers;
using Windows.UI;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using GmailMobile.Localization;

namespace GmailMobile.Models
{
    public sealed class MailCategory : INotifyPropertyChanged
    {
        public string Id { get; }
        public Symbol Symbol { get; }
        public Brush AccentBrush { get; }

        private ObservableCollection<Email> emails = new ObservableCollection<Email>();
        public ObservableCollection<Email> Emails => emails;
        public RelayCommand LoadMoreCommand { get; internal set; }
        private bool hasMore;
        public bool HasMore
        {
            get => hasMore;
            internal set { hasMore = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasMore))); }
        }
        private double headerWidth = 54;
        public double HeaderWidth
        {
            get => headerWidth;
            internal set { headerWidth = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HeaderWidth))); }
        }
        internal void SetEmails(ObservableCollection<Email> value)
        {
            if (ReferenceEquals(emails, value)) return;
            emails = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Emails)));
        }

        // The view owns these UI-only values. Email.Id remains valid when a
        // virtualized container is recycled, unlike an index or VerticalOffset.
        internal string ScrollAnchorId { get; set; }
        internal double ScrollAnchorTop { get; set; }
        internal double ScrollVerticalOffset { get; set; }

        internal void ResetScrollPosition()
        {
            ScrollAnchorId = null;
            ScrollAnchorTop = 0;
            ScrollVerticalOffset = 0;
        }

        public MailCategory(string id, Symbol symbol, Color color)
        {
            Id = id;
            Symbol = symbol;
            AccentBrush = new SolidColorBrush(color);
        }

        public string Name
        {
            get
            {
                var strings = AppStrings.Current;
                switch (Id)
                {
                    case "social": return strings.Social;
                    case "promotions": return strings.Promotions;
                    case "updates": return strings.Updates;
                    case "forums": return strings.Forums;
                    default: return strings.Primary;
                }
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        public void RefreshLanguage() =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
    }
}
