using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using GmailMobile.Models;
using GmailMobile.ViewModels;

namespace GmailMobile.Views
{
    public sealed partial class MainPage : Page
    {
        // NavigationCacheMode.Required keeps one mailbox page for the app
        // lifetime. Suspension can therefore flush it even while Compose is shown.
        internal static MainPage ActiveInstance { get; private set; }
        private readonly MainPageViewModel _vm;
        private readonly Dictionary<ListView, CategoryListState> _listStates =
            new Dictionary<ListView, CategoryListState>();

        private sealed class CategoryListState
        {
            internal MailCategory Category;
            internal ListView List;
            internal ScrollViewer Scroll;
            internal bool RestorePending;
            internal bool ApplyingRestore;
            internal int RestoreStage;
            internal int RestoreAttempts;
        }

        public MainPage()
        {
            Debug.WriteLine("GmailMobile startup: MainPage loading XAML");
            this.InitializeComponent();
            Debug.WriteLine("GmailMobile startup: MainPage XAML loaded");
            // Keep the selected folder/category and scroll position when the
            // user returns from a message, the composer or Settings.
            NavigationCacheMode = NavigationCacheMode.Required;
            Debug.WriteLine("GmailMobile startup: constructing mailbox view model");
            _vm = new MainPageViewModel();
            this.DataContext = _vm;
            _vm.PropertyChanged += MainPageViewModel_PropertyChanged;
            ActiveInstance = this;

            Debug.WriteLine("GmailMobile startup: MainPage constructed");
        }

        private void MainPageViewModel_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(MainPageViewModel.SelectedAccount)) return;
            // An account switch keeps the same category lists while the view
            // model swaps in the new account's rows and disk scroll anchor.
            // Flag every list for restoration; LayoutUpdated applies it once
            // the restored anchor's row is realized. Only flagging here, not
            // restoring immediately, avoids completing against the old rows.
            foreach (var state in _listStates.Values.ToArray()) PrepareRestore(state);
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            _vm.Activate(); // subscribes to changes and refreshes stale data
            var state = FindState(_vm.SelectedCategory);
            if (state != null) PrepareRestore(state);
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            foreach (var state in _listStates.Values.ToArray())
            {
                SaveCategoryPosition(state);
                PrepareRestore(state);
            }
            base.OnNavigatedFrom(e);
            _vm.Deactivate(); // unsubscribes events and stops prefetch (no leaks)
        }

        internal void RefreshIfStale() => _vm.RefreshIfStale();

        // UI-thread entry point for a later IDLE/socket notification agent.
        internal void NotifyInboxChanged() => _vm.MarkInboxCategoriesDirty();

        internal Task FlushPreviewCacheAsync()
        {
            foreach (var state in _listStates.Values.ToArray()) SaveCategoryPosition(state);
            return _vm.FlushPreviewCacheAsync();
        }

        private void MailboxPivot_Loaded(object sender, RoutedEventArgs e) => SizePivotHeaders();
        private void MailboxPivot_SizeChanged(object sender, SizeChangedEventArgs e) => SizePivotHeaders();
        private void SizePivotHeaders()
        {
            if (_vm == null || MailboxPivot.ActualWidth <= 0) return;
            // Leave room for the native header panel's end insets. All five
            // headers fit, so the native carousel keeps their order stationary.
            double width = Math.Max(28, (MailboxPivot.ActualWidth - 32) / _vm.Categories.Count);
            foreach (var category in _vm.Categories) category.HeaderWidth = width;
        }

        private void MailboxPivot_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // Pivot selection changes do not necessarily unload either item.
            // Freeze the old anchor before its containers are recycled and mark
            // the new item for restoration on its next realized layout pass.
            foreach (var category in e.RemovedItems.OfType<MailCategory>())
            {
                var state = FindState(category);
                if (state == null) continue;
                SaveCategoryPosition(state);
                PrepareRestore(state);
            }
            foreach (var category in e.AddedItems.OfType<MailCategory>())
            {
                var state = FindState(category);
                if (state == null) continue;
                PrepareRestore(state);
                TryRestore(state);
            }
        }

        private void MailboxList_Loaded(object sender, RoutedEventArgs e)
        {
            var state = EnsureListState(sender as ListView);
            TryRestore(state);
        }

        private void MailboxList_LayoutUpdated(object sender, object e)
        {
            var state = EnsureListState(sender as ListView);
            TryRestore(state);
        }

        private void MailboxList_Unloaded(object sender, RoutedEventArgs e)
        {
            var list = sender as ListView;
            if (list == null || !_listStates.TryGetValue(list, out CategoryListState state)) return;
            if (state != null)
            {
                SaveCategoryPosition(state);
                PrepareRestore(state);
                DetachScrollViewer(state);
            }
            _listStates.Remove(list);
        }

        private void MainPage_LayoutUpdated(object sender, object e)
        {
            if (_vm == null) return;
            var state = FindState(_vm.SelectedCategory);
            if (state != null) TryRestore(state);
            // This is gated in the view model by active, loaded, authenticated
            // state, so an early empty Loaded event cannot start speculative I/O.
            _vm.NotifyMailboxRendered();
        }

        private CategoryListState EnsureListState(ListView list)
        {
            if (list == null) return null;
            var category = list.DataContext as MailCategory;
            // A folder presenter, or a Pivot item whose context is temporarily
            // cleared, must not replace an existing category's saved state.
            if (category == null) return null;
            if (!_listStates.TryGetValue(list, out CategoryListState state) ||
                state == null || state.Category == null ||
                !ReferenceEquals(state.Category, category))
            {
                if (state != null)
                {
                    SaveCategoryPosition(state);
                    DetachScrollViewer(state);
                }
                state = new CategoryListState { Category = category, List = list };
                _listStates[list] = state;
                PrepareRestore(state);
            }

            var scroll = SafeVisualTree.FindScrollViewer(list);
            // A missing tree is transient. Keep any current scroll reference and
            // retry on the next layout pass. Repeated passes with the same native
            // ScrollViewer must not add another ViewChanged subscription.
            if (scroll != null && !ReferenceEquals(state.Scroll, scroll))
            {
                DetachScrollViewer(state);
                try
                {
                    // Removing first makes reattachment idempotent even when a
                    // previous stale native unsubscribe could not be confirmed.
                    // If either native operation fails, do not subscribe again;
                    // the next layout pass retries with a clean state.
                    scroll.ViewChanged -= MailboxScroll_ViewChanged;
                    scroll.ViewChanged += MailboxScroll_ViewChanged;
                    state.Scroll = scroll;
                }
                catch (ArgumentException) { state.Scroll = null; }
                catch (InvalidOperationException) { state.Scroll = null; }
                catch (COMException) { state.Scroll = null; }
            }
            return state;
        }

        private CategoryListState FindState(MailCategory category)
        {
            if (category == null) return null;
            return _listStates.Values.FirstOrDefault(state =>
                state != null && ReferenceEquals(state.Category, category));
        }

        private void DetachScrollViewer(CategoryListState state)
        {
            var scroll = state?.Scroll;
            if (scroll == null) return;
            // Reset the managed reference even when the native viewer is
            // already invalid. EnsureListState will find/reattach it later.
            state.Scroll = null;
            try { scroll.ViewChanged -= MailboxScroll_ViewChanged; }
            catch (ArgumentException) { /* native viewer already detached */ }
            catch (InvalidOperationException) { /* native viewer already detached */ }
            catch (COMException) { /* native viewer already invalidated */ }
        }

        // A stale native viewer must never complete the restore: completing
        // would overwrite the saved anchor with the current (wrong) position.
        // Keep RestorePending and all Category scroll metadata intact, detach
        // the handler/reference, and let the next LayoutUpdated retry.
        private void ResetStaleScrollViewer(CategoryListState state)
        {
            if (state == null) return;
            DetachScrollViewer(state);
            state.RestoreStage = 0;
            state.RestoreAttempts = 0;
        }

        private void ScrollAnchorIntoView(CategoryListState state, Email anchor)
        {
            state.ApplyingRestore = true;
            try
            {
                if (!SafeVisualTree.TryScrollIntoView(state.List, anchor,
                    ScrollIntoViewAlignment.Leading)) ResetStaleScrollViewer(state);
            }
            finally { state.ApplyingRestore = false; }
        }

        private static void PrepareRestore(CategoryListState state)
        {
            if (state == null) return;
            state.RestorePending = true;
            state.RestoreStage = 0;
            state.RestoreAttempts = 0;
        }

        private void MailboxScroll_ViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
        {
            var state = _listStates.Values.FirstOrDefault(value =>
                value != null && ReferenceEquals(value.Scroll, sender));
            if (state == null || state.ApplyingRestore) return;
            if (state.RestorePending) TryRestore(state);
            else SaveCategoryPosition(state);
        }

        private static bool TryGetContainerTop(FrameworkElement container,
            ScrollViewer scroll, out double top)
        {
            top = 0;
            if (container == null || scroll == null) return false;
            try
            {
                top = container.TransformToVisual(scroll).TransformPoint(new Point(0, 0)).Y;
                return true;
            }
            catch (ArgumentException)
            {
                // A Pivot container can briefly belong to a different visual tree.
                return false;
            }
            catch (InvalidOperationException) { return false; }
            catch (COMException) { return false; }
        }

        private static bool TryGetFirstVisible(CategoryListState state,
            out Email anchor, out double top)
        {
            anchor = null;
            top = 0;
            if (state?.Scroll == null || state.List == null || state.List.Items == null ||
                state.Scroll.ViewportHeight <= 0) return false;
            for (int i = 0; i < state.List.Items.Count; i++)
            {
                if (!(state.List.ContainerFromIndex(i) is FrameworkElement container) ||
                    !(state.List.Items[i] is Email email) || container.ActualHeight <= 0) continue;
                if (!TryGetContainerTop(container, state.Scroll, out double itemTop)) continue;
                if (itemTop + container.ActualHeight <= 0) continue;
                if (itemTop >= state.Scroll.ViewportHeight) break;
                anchor = email;
                top = itemTop;
                return true;
            }
            return false;
        }

        private void SaveCategoryPosition(CategoryListState state)
        {
            if (state?.Category == null || state.List == null || state.Scroll == null ||
                state.ApplyingRestore || state.RestorePending) return;
            state.Category.ScrollVerticalOffset = state.Scroll.VerticalOffset;
            if (!TryGetFirstVisible(state, out Email anchor, out double top)) return;
            state.Category.ScrollAnchorId = anchor.Id;
            state.Category.ScrollAnchorTop = top;
        }

        private void TryRestore(CategoryListState state)
        {
            if (state?.Category == null || state.List == null || state.Scroll == null ||
                state.List.Items == null || !state.RestorePending || state.ApplyingRestore || _vm == null ||
                !_vm.ShowCategories || !ReferenceEquals(_vm.SelectedCategory, state.Category) ||
                state.List.ActualWidth <= 0 || state.Scroll.ViewportHeight <= 0) return;

            Email anchor = null;
            if (!string.IsNullOrEmpty(state.Category.ScrollAnchorId))
                anchor = state.List.Items.OfType<Email>().FirstOrDefault(email =>
                    email.Id == state.Category.ScrollAnchorId);

            // A refresh may still be populating a previously empty category.
            // LayoutUpdated will retry when its rows arrive, without a timer.
            if (anchor == null && state.List.Items.Count == 0 && _vm.IsLoading &&
                (!string.IsNullOrEmpty(state.Category.ScrollAnchorId) || state.Category.ScrollVerticalOffset > 0)) return;
            if (anchor == null)
            {
                RestoreVerticalFallback(state);
                return;
            }

            var container = state.List.ContainerFromItem(anchor) as FrameworkElement;
            if (container == null)
            {
                if (state.RestoreAttempts >= 6)
                {
                    state.RestoreAttempts = 0;
                    RestoreVerticalFallback(state);
                    return;
                }
                state.RestoreAttempts++;
                state.RestoreStage = 1;
                ScrollAnchorIntoView(state, anchor);
                return;
            }

            if (!TryGetContainerTop(container, state.Scroll, out double itemTop)) return;
            if (state.RestoreStage == 0 && Math.Abs(itemTop) > 0.5)
            {
                // ScrollIntoView realizes virtualized containers. The following
                // LayoutUpdated/ViewChanged pass applies the intra-item pixels.
                state.RestoreAttempts++;
                state.RestoreStage = 1;
                ScrollAnchorIntoView(state, anchor);
                return;
            }

            state.RestoreStage = 2;
            double delta = itemTop - state.Category.ScrollAnchorTop;
            if (Math.Abs(delta) <= 0.5 || state.RestoreAttempts >= 6)
            {
                CompleteRestore(state);
                return;
            }
            state.RestoreAttempts++;
            state.ApplyingRestore = true;
            bool changed;
            bool applied;
            try
            {
                applied = SafeVisualTree.TryChangeView(state.Scroll, null,
                    state.Scroll.VerticalOffset + delta, null, true, out changed);
            }
            finally { state.ApplyingRestore = false; }
            if (!applied)
            {
                ResetStaleScrollViewer(state);
                return;
            }
            if (!changed) CompleteRestore(state);
        }

        private void RestoreVerticalFallback(CategoryListState state)
        {
            double offset = Math.Max(0, state.Category.ScrollVerticalOffset);
            if (Math.Abs(state.Scroll.VerticalOffset - offset) <= 0.5 || state.RestoreAttempts >= 6)
            {
                CompleteRestore(state);
                return;
            }
            state.RestoreAttempts++;
            state.ApplyingRestore = true;
            bool changed;
            bool applied;
            try
            {
                applied = SafeVisualTree.TryChangeView(state.Scroll, null, offset,
                    null, true, out changed);
            }
            finally { state.ApplyingRestore = false; }
            if (!applied)
            {
                ResetStaleScrollViewer(state);
                return;
            }
            if (!changed) CompleteRestore(state);
        }

        private void CompleteRestore(CategoryListState state)
        {
            state.RestorePending = false;
            state.RestoreStage = 0;
            state.RestoreAttempts = 0;
            SaveCategoryPosition(state);
        }

        private void EmailList_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is Email email)
                Frame.Navigate(typeof(Views.EmailDetailPage), email);
        }

        private void ComposeButton_Click(object sender, RoutedEventArgs e)
        {
            if (_vm.CanCompose) Frame.Navigate(typeof(Views.ComposeEmailPage));
        }

        private void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(Views.SettingsPage));
        }
    }
}
