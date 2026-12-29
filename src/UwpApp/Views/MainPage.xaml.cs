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
using Windows.UI.Xaml.Data;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Navigation;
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
            _searchTimer.Tick += (s, args) => UpdateSearch();
            BuildCategoryStrip();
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
            if (_searchAccount != null)
            {
                if (!ReferenceEquals(AuthService.Current, _searchAccount) ||
                    e.PropertyName == nameof(MainPageViewModel.SelectedFolder)) CloseSearch();
                else if (e.PropertyName == nameof(MainPageViewModel.Emails) ||
                         (e.PropertyName == nameof(MainPageViewModel.IsLoading) && !_vm.IsLoading))
                    QueueSearch();
            }
            if (e.PropertyName == nameof(MainPageViewModel.SelectedCategory))
                PositionIndicator(true);
            else if (e.PropertyName == nameof(MainPageViewModel.ShowCategories))
                PositionIndicator(false);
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
            UpdateSearch();
            if (e.NavigationMode == NavigationMode.Back &&
                _readerBookmark?.TryRestore(CurrentPosition, _vm.ScrollContextVersion) == true)
            {
                foreach (var state in _listStates.Values)
                    if (ReferenceEquals(state.Category, CurrentPosition)) PrepareRestore(state);
            }
            _readerBookmark = null;
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            foreach (var state in _listStates.Values.ToArray())
            {
                SaveCategoryPosition(state);
                PrepareRestore(state);
            }
            _isMailboxVisible = false;
            _searchTimer.Stop();
            PositionIndicator(false);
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
            CloseSearch();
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

        internal void RecordReaderChange(EmailChangeEventArgs args) => _vm.RecordReaderChange(args);

        internal Task FlushPreviewCacheAsync()
        {
            foreach (var state in _listStates.Values.ToArray()) SaveCategoryPosition(state);
            return _vm.FlushPreviewCacheAsync();
        }

        private Storyboard _indicatorMotion;

        private void BuildCategoryStrip()
        {
            foreach (var category in _vm.Categories)
            {
                var button = new Button { Content = category, Style = (Style)Resources["CategoryButton"] };
                button.SetBinding(AutomationProperties.NameProperty,
                    new Binding { Source = category, Path = new PropertyPath(nameof(MailCategory.Name)) });
                button.Click += CategoryButton_Click;
                Grid.SetColumn(button, CategoryButtons.ColumnDefinitions.Count);
                CategoryButtons.ColumnDefinitions.Add(new ColumnDefinition
                    { Width = new GridLength(1, GridUnitType.Star) });
                CategoryButtons.Children.Add(button);
            }
        }

        private void CategoryButton_Click(object sender, RoutedEventArgs e)
        {
            var category = ((Button)sender).Content as MailCategory;
            if (category != null && _vm.ShowCategories) _vm.SelectedCategory = category;
        }

        private void CategoryStrip_Loaded(object sender, RoutedEventArgs e) => PositionIndicator(false);

        private void CategoryStrip_SizeChanged(object sender, SizeChangedEventArgs e) => PositionIndicator(false);

        private void PositionIndicator(bool animate)
        {
            if (_vm == null || IndicatorTranslation == null) return;
            // Read the animated position before cancelling an interrupted slide.
            double from = IndicatorTranslation.X;
            try { _indicatorMotion?.Stop(); }
            catch (COMException) { /* The old page may already be detached. */ }
            _indicatorMotion = null;
            int index = _vm.Categories.IndexOf(_vm.SelectedCategory);
            if (index < 0 || CategoryStrip.ActualWidth <= 0) return;
            double target = MailCategory.IndicatorLeft(CategoryStrip.ActualWidth,
                CategoryIndicator.Width, index, _vm.Categories.Count);
            // Commit the final position first. No completion callback can race
            // a later tap, a wrap, a size change or a cached-page restore.
            IndicatorTranslation.X = target;
            for (int i = 0; i < CategoryButtons.Children.Count; i++)
                CategoryButtons.Children[i].Opacity = i == index ? 1 : 0.74;
            if (!animate || !_isMailboxVisible || !_vm.ShowCategories || Math.Abs(target - from) < 0.5) return;
            try
            {
                if (!new Windows.UI.ViewManagement.UISettings().AnimationsEnabled) return;
                var slide = new DoubleAnimation
                {
                    From = from, To = target, FillBehavior = FillBehavior.Stop,
                    Duration = new Duration(TimeSpan.FromMilliseconds(175)),
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
                };
                Storyboard.SetTarget(slide, IndicatorTranslation);
                Storyboard.SetTargetProperty(slide, "X");
                _indicatorMotion = new Storyboard();
                _indicatorMotion.Children.Add(slide);
                _indicatorMotion.Begin();
            }
            catch (Exception ex)
            {
                // Animation is optional. A failed storyboard must never interrupt
                // SelectedCategory's mailbox switch or leave an older target.
                _indicatorMotion = null;
                IndicatorTranslation.X = target;
                PlatformDiagnostics.Failure("Category indicator", ex);
            }
        }

        private void MailboxPivot_Loaded(object sender, RoutedEventArgs e) =>
            _vm?.SizeCategoryHeaders(MailboxPivot.ActualWidth);

        private void MailboxPivot_SizeChanged(object sender, SizeChangedEventArgs e) =>
            _vm?.SizeCategoryHeaders(e.NewSize.Width);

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
            if (_vm == null || !_isMailboxVisible || _searchAccount != null) return;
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
            if (!_isMailboxVisible || _searchAccount != null || state?.Category == null || state.List == null || state.Scroll == null ||
                state.ApplyingRestore || state.RestorePending) return;
            state.Category.ScrollVerticalOffset = state.Scroll.VerticalOffset;
            if (!TryGetFirstVisible(state, out Email anchor, out double top)) return;
            state.Category.ScrollAnchorId = anchor.Id;
            state.Category.ScrollAnchorTop = top;
        }

        private void TryRestore(CategoryListState state)
        {
            if (!_isMailboxVisible || _searchAccount != null || state?.Category == null || state.List == null || state.Scroll == null ||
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
            if ((sender as ListView)?.DataContext is MailboxSearch results &&
                (_searchAccount == null || !ReferenceEquals(_searchAccount, AuthService.Current) ||
                 !ReferenceEquals(SearchListHost.Content, results) || !results.Emails.Contains(email))) return;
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
