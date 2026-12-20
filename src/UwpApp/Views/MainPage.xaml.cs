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
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Media;
using Windows.UI.Core;
using GmailMobile.Models;
using GmailMobile.Services;
using GmailMobile.ViewModels;

namespace GmailMobile.Views
{
    public sealed partial class MainPage : Page
    {
        // NavigationCacheMode.Required keeps one mailbox page for the app
        // lifetime. Suspension can therefore flush it even while Compose is shown.
        internal static MainPage ActiveInstance { get; private set; }
        private readonly MainPageViewModel _vm;
        private bool _isMailboxVisible;
        private ReaderBookmark _readerBookmark;
        private Storyboard _underlineAnimation;
        private double _underlineTarget = double.NaN;
        private bool _underlineUpdateQueued;

        // SelectionChanged can precede the binding/layout update. Read current
        // selection when the UI callback runs, never capture the old category.
        private void QueueCategoryUnderlineUpdate()
        {
            if (!_isMailboxVisible || _underlineUpdateQueued) return;
            _underlineUpdateQueued = true;
            _ = Dispatcher.RunAsync(CoreDispatcherPriority.Low, () =>
            {
                _underlineUpdateQueued = false;
                UpdateCategoryUnderline();
            });
        }

        private void MailboxPivot_LayoutUpdated(object sender, object e) => UpdateCategoryUnderline();

        private FrameworkElement FindCurrentCategoryHeader(DependencyObject root, string categoryId)
        {
            if (root == null) return null;
            var element = root as FrameworkElement;
            if (element != null && element.Name == "CategoryHeaderRoot" &&
                string.Equals(element.Tag as string, categoryId, StringComparison.Ordinal) &&
                element.ActualWidth > 0 && element.ActualHeight > 0)
                return element;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var found = FindCurrentCategoryHeader(VisualTreeHelper.GetChild(root, i), categoryId);
                if (found != null) return found;
            }
            return null;
        }

        private void ResetCategoryUnderline()
        {
            _underlineAnimation?.Stop();
            _underlineAnimation = null;
            _underlineTarget = double.NaN;
            if (CategoryUnderline != null) CategoryUnderline.Opacity = 0;
        }

        private void UpdateCategoryUnderline()
        {
            if (!_isMailboxVisible || _vm == null || CategoryUnderline == null) return;
            if (!_vm.ShowCategories) { ResetCategoryUnderline(); return; }
            try
            {
                // Search only attached headers; Pivot can rebuild them on load,
                // resize and return from another page. No cached visual survives.
                var header = FindCurrentCategoryHeader(MailboxPivot, _vm.SelectedCategory?.Id);
                if (header == null) { ResetCategoryUnderline(); return; }
                var point = header.TransformToVisual(MailboxSurface).TransformPoint(new Point(0, header.ActualHeight));
                double target = point.X + (header.ActualWidth - CategoryUnderline.Width) / 2;
                CategoryUnderlineOffset.Y = Math.Max(0, point.Y - 3);
                if (!double.IsNaN(_underlineTarget) && Math.Abs(target - _underlineTarget) < 0.5) return;
                double from = CategoryUnderlineOffset.X;
                bool firstPosition = double.IsNaN(_underlineTarget);
                _underlineAnimation?.Stop();
                _underlineAnimation = null;
                CategoryUnderlineOffset.X = target;
                if (!firstPosition)
                {
                    var slide = new DoubleAnimation
                    {
                        From = from, To = target, Duration = new Duration(TimeSpan.FromMilliseconds(180)),
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                    };
                    Storyboard.SetTarget(slide, CategoryUnderlineOffset);
                    Storyboard.SetTargetProperty(slide, "X");
                    _underlineAnimation = new Storyboard();
                    _underlineAnimation.Children.Add(slide);
                    _underlineAnimation.Begin();
                }
                // Commit only after positioning/animation succeeds; failure must
                // remain retryable on the next layout pass.
                _underlineTarget = target;
                CategoryUnderline.Opacity = 1;
            }
            catch (ArgumentException) { ResetCategoryUnderline(); }
            catch (InvalidOperationException) { ResetCategoryUnderline(); }
            catch (COMException) { ResetCategoryUnderline(); }
        }

        private readonly MailCategory _folderPosition = new MailCategory(
            "folder-position", Symbol.Mail, Windows.UI.Colors.Transparent);
        private MailCategory CurrentPosition => _vm.ShowCategories ? _vm.SelectedCategory : _folderPosition;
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
            _vm.NewestRowInsertedAtTop += OnNewestRowInsertedAtTop;
            // The view model owns account operations; the shell only hosts
            // the management dialog its Account button requests.
            _vm.AccountManagementRequested += ShowAccountDialog;
            ActiveInstance = this;

            Debug.WriteLine("GmailMobile startup: MainPage constructed");
        }

        private void MainPageViewModel_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MainPageViewModel.SelectedCategory) ||
                e.PropertyName == nameof(MainPageViewModel.ShowCategories))
                QueueCategoryUnderlineUpdate();
            if (e.PropertyName != nameof(MainPageViewModel.ScrollContextVersion)) return;
            _folderPosition.ResetScrollPosition();
            foreach (var state in _listStates.Values.ToArray()) PrepareRestore(state);
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            // Freeze anchors before activation can mutate observable rows.
            foreach (var state in _listStates.Values.ToArray()) PrepareRestore(state);
            _isMailboxVisible = true;
            _vm.Activate(); // subscribes to changes and refreshes stale data
            if (e.NavigationMode == NavigationMode.Back &&
                _readerBookmark?.TryRestore(CurrentPosition, _vm.ScrollContextVersion) == true)
            {
                foreach (var state in _listStates.Values)
                    if (ReferenceEquals(state.Category, CurrentPosition)) PrepareRestore(state);
            }
            _readerBookmark = null;
            ResetCategoryUnderline();
            QueueCategoryUnderlineUpdate();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            foreach (var state in _listStates.Values.ToArray())
            {
                SaveCategoryPosition(state);
                PrepareRestore(state);
            }
            _isMailboxVisible = false;
            ResetCategoryUnderline();
            base.OnNavigatedFrom(e);
            _vm.Deactivate(); // unsubscribes events and stops prefetch (no leaks)
        }

        internal void RefreshOnReturn(bool receivedMail) => _vm.RefreshOnReturn(receivedMail);

        private void OnNewestRowInsertedAtTop(MailCategory category)
        {
            if (!_isMailboxVisible || !ReferenceEquals(category, CurrentPosition)) return;
            // LayoutUpdated applies zero after the virtualized panel has
            // adjusted the old first row for the insert.
            var state = FindState(category);
            if (state != null) PrepareRestore(state);
        }

        internal bool TryShowInbox(string accountKey)
        {
            if (accountKey != null)
            {
                var current = Services.AuthService.Current;
                if (current == null || !string.Equals(current.Key,
                    Services.AccountStore.NormalizeKey(accountKey), StringComparison.Ordinal)) return false;
            }
            foreach (var folder in _vm.Folders)
                if (string.Equals(folder.Id, "INBOX", StringComparison.Ordinal))
                {
                    // MainPage is cached with its previous folder. Notification
                    // activation is explicitly INBOX-only, even when already warm.
                    if (!ReferenceEquals(_vm.SelectedFolder, folder)) _vm.SelectedFolder = folder;
                    if (!_vm.IsLoading) _vm.RefreshOnReturn(true);
                    return true;
                }
            return false;
        }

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
            // headers fit; disabling the carousel keeps their order stationary.
            double width = Math.Max(28, (MailboxPivot.ActualWidth - 32) / _vm.Categories.Count);
            foreach (var category in _vm.Categories) category.HeaderWidth = width;
            QueueCategoryUnderlineUpdate();
        }

        private void MailboxPivot_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            QueueCategoryUnderlineUpdate();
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
            if (_vm == null || !_isMailboxVisible) return;
            // LayoutUpdated has no reliable sender. Reacquire viewers here after
            // native list templates are re-created during Back navigation.
            foreach (var list in _listStates.Keys.ToArray()) EnsureListState(list);
            var state = FindState(CurrentPosition);
            if (state != null) TryRestore(state);
            // This is gated in the view model by active, loaded, authenticated
            // state, so an early empty Loaded event cannot start speculative I/O.
            _vm.NotifyMailboxRendered();
            UpdateTopButton();
        }

        private CategoryListState EnsureListState(ListView list)
        {
            if (list == null) return null;
            var category = list.DataContext as MailCategory;
            if (ReferenceEquals(list.DataContext, _vm)) category = _folderPosition;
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
                    PrepareRestore(state);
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
            if (!_isMailboxVisible || state == null || state.ApplyingRestore ||
                !ReferenceEquals(CurrentPosition, state.Category)) return;
            if (state.RestorePending) TryRestore(state);
            else SaveCategoryPosition(state);
            UpdateTopButton();
        }

        private void UpdateTopButton()
        {
            var state = FindState(CurrentPosition);
            ReturnToTopButton.Visibility = _isMailboxVisible && state?.Scroll != null &&
                !state.RestorePending && state.Scroll.VerticalOffset >= 240
                ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ReturnToTop_Click(object sender, RoutedEventArgs e)
        {
            var state = FindState(CurrentPosition);
            if (state?.Scroll == null) return;
            state.Category.ResetScrollPosition();
            bool changed;
            SafeVisualTree.TryChangeView(state.Scroll, null, 0, null, true, out changed);
            UpdateTopButton();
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
            if (!_isMailboxVisible || state?.Category == null || state.List == null || state.Scroll == null ||
                state.ApplyingRestore || state.RestorePending) return;
            state.Category.ScrollVerticalOffset = state.Scroll.VerticalOffset;
            if (!TryGetFirstVisible(state, out Email anchor, out double top)) return;
            state.Category.ScrollAnchorId = anchor.Id;
            state.Category.ScrollAnchorTop = top;
        }

        private void TryRestore(CategoryListState state)
        {
            if (!_isMailboxVisible || state?.Category == null || state.List == null || state.Scroll == null ||
                state.List.Items == null || !state.RestorePending || state.ApplyingRestore || _vm == null ||
                !ReferenceEquals(CurrentPosition, state.Category) ||
                state.List.ActualWidth <= 0 || state.Scroll.ViewportHeight <= 0) return;

            Email anchor = null;
            if (!string.IsNullOrEmpty(state.Category.ScrollAnchorId))
                anchor = state.List.Items.OfType<Email>().FirstOrDefault(email =>
                    email.Id == state.Category.ScrollAnchorId);

            // A refresh may still be populating a previously empty category.
            // LayoutUpdated will retry when its rows arrive, without a timer.
            if (anchor == null && _vm.IsLoading &&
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
            // A cached list can already be exactly where the user left it.
            // Leading alignment would move a partially visible row to the top.
            if (Math.Abs(itemTop - state.Category.ScrollAnchorTop) <= 0.5)
            {
                CompleteRestore(state);
                return;
            }
            if (state.RestoreStage == 0 && (itemTop >= state.Scroll.ViewportHeight ||
                itemTop + container.ActualHeight <= 0))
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
            if (!(e.ClickedItem is Email email)) return;
            var state = EnsureListState(sender as ListView);
            if (state?.Scroll != null && ReferenceEquals(state.Category, CurrentPosition))
            {
                string anchor = null;
                double anchorTop = 0;
                // Anchor the actual tapped row. It remains at the same screen
                // position even if mail arrives above it while the reader is open.
                var container = state.List.ContainerFromItem(email) as FrameworkElement;
                if (TryGetContainerTop(container, state.Scroll, out double top))
                {
                    anchor = email.Id;
                    anchorTop = top;
                }
                else if (TryGetFirstVisible(state, out Email first, out double firstTop))
                {
                    anchor = first.Id;
                    anchorTop = firstTop;
                }
                _readerBookmark = new ReaderBookmark(state.Category, _vm.ScrollContextVersion,
                    anchor, anchorTop, state.Scroll.VerticalOffset);
            }
            if (!Frame.Navigate(typeof(Views.EmailDetailPage), email)) _readerBookmark = null;
        }

        private void ComposeButton_Click(object sender, RoutedEventArgs e)
        {
            if (_vm.CanCompose) Frame.Navigate(typeof(Views.ComposeEmailPage));
        }

        // Account dialog: presents saved accounts and choices only. Every
        // operation routes back through MainPageViewModel/AuthService; the
        // switch reuses the existing SelectedAccount path (cache generation,
        // obsolete-load cancellation), add reuses SignInAsync, and sign-out
        // reuses the confirmed localized flow with its fallback handling.
        // UWP allows one ContentDialog at a time, so the choice captured by a
        // tap is dispatched exactly once here — after ShowAsync completed and
        // this dialog has closed — never from an event racing the closure.
        private async void ShowAccountDialog(object sender, EventArgs e)
        {
            var dialog = new AccountDialog(_vm.SavedAccounts, _vm);
            try
            {
                await dialog.ShowAsync();
            }
            catch (Exception)
            {
                // The dialog host can refuse to show (for example another
                // dialog is still closing). Nothing else changed and the
                // Account button simply works on the next tap.
                return;
            }
            if (!dialog.TryTakePendingAction(out AccountDialog.PendingAction action,
                out SavedAccountSummary account)) return;
            switch (action)
            {
                case AccountDialog.PendingAction.Switch:
                    _vm.SelectedAccount = account;
                    break;
                case AccountDialog.PendingAction.Add:
                    _ = _vm.AddAccountAsync();
                    break;
                case AccountDialog.PendingAction.SignOut:
                    _ = _vm.SignOutWithConfirmationAsync();
                    break;
            }
        }

        private void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(Views.SettingsPage));
        }
    }
}
