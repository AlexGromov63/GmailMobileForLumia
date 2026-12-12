using System.ComponentModel;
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
