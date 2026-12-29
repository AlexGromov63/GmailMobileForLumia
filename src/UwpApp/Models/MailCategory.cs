using System.ComponentModel;
using System.Collections.ObjectModel;
using GmailMobile.Helpers;
using Windows.UI;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using GmailMobile.Localization;

namespace GmailMobile.Models
{
    // A cached page may receive a final zero offset while its list unloads.
    // Keep an independent bookmark until Back returns to the same mailbox.
    internal sealed class ReaderBookmark
    {
        private readonly MailCategory category;
        private readonly int context;
        private readonly string id;
        private readonly double top, offset;

        internal ReaderBookmark(MailCategory category, int context, string id, double top, double offset)
        {
            this.category = category;
            this.context = context;
            this.id = id;
            this.top = top;
            this.offset = offset;
        }

        internal bool TryRestore(MailCategory current, int currentContext)
        {
            if (category == null || !ReferenceEquals(current, category) || context != currentContext) return false;
            category.ScrollAnchorId = id;
            category.ScrollAnchorTop = top;
            category.ScrollVerticalOffset = offset;
            return true;
        }
    }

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
        private bool isSelected;
        public bool IsSelected
        {
            get => isSelected;
            internal set
            {
                if (isSelected == value) return;
                isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }

        internal static double IndicatorLeft(double viewport, double width, int index, int count)
        {
            if (count <= 0 || index < 0 || index >= count || viewport <= width) return 0;
            return System.Math.Max(0, System.Math.Min(viewport - width,
                viewport * (index + 0.5) / count - width / 2));
        }

        internal const double MinimumHeaderWidth = 84;
        private double headerWidth = MinimumHeaderWidth;
        public double HeaderWidth
        {
            get => headerWidth;
            internal set
            {
                if (headerWidth == value) return;
                headerWidth = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HeaderWidth)));
            }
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
