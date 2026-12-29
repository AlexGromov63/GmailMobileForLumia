using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace GmailMobile.Views
{
    // The visible category buttons are outside the Pivot. Keep the native
    // carousel measured horizontally so touch navigation can still wrap.
    public sealed class CompactPivot : Pivot
    {
        protected override void OnApplyTemplate()
        {
            base.OnApplyTemplate();

            // Even transparent navigation buttons can reserve a full row.
            HideNavigationButton("PreviousButton");
            HideNavigationButton("NextButton");
            var header = GetTemplateChild("HeaderClipper") as FrameworkElement;
            if (header == null) return;
            header.IsHitTestVisible = false;
            header.MinHeight = 0;
            header.MaxHeight = 1;
            header.Margin = new Thickness(0);

            // Only constrain the standard two-row layout. A different
            // template must never apply this height to the messages.
            var layout = GetTemplateChild("PivotLayoutElement") as Grid;
            var content = GetTemplateChild("PivotItemPresenter") as FrameworkElement;
            if (layout != null && layout.RowDefinitions.Count == 2 &&
                content != null && Grid.GetRow(header) == 0 && Grid.GetRow(content) == 1)
            {
                layout.RowDefinitions[0].MinHeight = 0;
                layout.RowDefinitions[0].MaxHeight = 1;
            }
        }

        private void HideNavigationButton(string name)
        {
            var button = GetTemplateChild(name) as FrameworkElement;
            if (button != null) button.Visibility = Visibility.Collapsed;
        }
    }
}
