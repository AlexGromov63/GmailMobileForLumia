using System;
using System.Runtime.InteropServices;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace GmailMobile.Views
{
    internal static class SafeVisualTree
    {
        internal static ScrollViewer FindScrollViewer(DependencyObject root)
        {
            if (root == null) return null;
            try
            {
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                {
                    var child = VisualTreeHelper.GetChild(root, i);
                    // Pivot recycling can briefly expose an empty native child.
                    if (child == null) continue;
                    if (child is ScrollViewer scroll) return scroll;
                    var nested = FindScrollViewer(child);
                    if (nested != null) return nested;
                }
            }
            catch (ArgumentException)
            {
                // The native element left the visual tree during layout.
                return null;
            }
            catch (InvalidOperationException)
            {
                // The native element is no longer in a valid lifecycle state.
                return null;
            }
            catch (COMException)
            {
                // The underlying native visual was invalidated during recycling.
                return null;
            }
            return null;
        }

        /// <summary>
        /// ScrollIntoView can race Pivot recycling: the managed ListView may
        /// still exist while its native presenter has already detached. False
        /// means the operation could not be issued; the caller must drop its
        /// cached ScrollViewer and retry on the next layout pass.
        /// </summary>
        internal static bool TryScrollIntoView(ListView list, object item,
            ScrollIntoViewAlignment alignment)
        {
            if (list == null) return false;
            try
            {
                list.ScrollIntoView(item, alignment);
                return true;
            }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
            catch (COMException) { return false; }
        }

        /// <summary>
        /// Runs ChangeView while distinguishing a real false result (already
        /// at the requested offset) from a stale native viewer. The out value
        /// is meaningful only when this method returns true.
        /// </summary>
        internal static bool TryChangeView(ScrollViewer scroll, double? horizontalOffset,
            double? verticalOffset, double? zoomFactor, bool disableAnimation, out bool changed)
        {
            changed = false;
            if (scroll == null) return false;
            // ScrollViewer.ChangeView takes float? for the zoom factor only;
            // passing the caller's double? there is CS1503. Convert explicitly
            // and preserve null (offsets stay double?, matching the API).
            float? zoom = zoomFactor.HasValue ? (float)zoomFactor.Value : (float?)null;
            try
            {
                changed = scroll.ChangeView(horizontalOffset, verticalOffset,
                    zoom, disableAnimation);
                return true;
            }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
            catch (COMException) { return false; }
        }
    }
}
