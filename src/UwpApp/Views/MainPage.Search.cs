using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using GmailMobile.Localization;
using GmailMobile.Services;
using GmailMobile.ViewModels;

namespace GmailMobile.Views
{
    public sealed partial class MainPage
    {
        private MailAccount _searchAccount;
        private readonly DispatcherTimer _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
        private readonly List<INotifyCollectionChanged> _searchSources = new List<INotifyCollectionChanged>();

        private void Search_Click(object sender, RoutedEventArgs e)
        {
            if (CloseSearch() || !_vm.CanCompose || AuthService.Current == null) return;
            foreach (var state in _listStates.Values.ToArray()) SaveCategoryPosition(state);
            _searchAccount = AuthService.Current;
            MailboxSurface.Visibility = Visibility.Collapsed;
            SearchPanel.Visibility = Visibility.Visible;
            SearchListHost.ContentTemplate = (DataTemplate)Resources["MailboxListTemplate"];
            UpdateSearch();
            SearchBox.Focus(FocusState.Programmatic);
        }

        internal bool CloseSearch()
        {
            if (_searchAccount == null) return false;
            _searchAccount = null;
            _searchTimer.Stop();
            UnwatchSearchSources();
            SearchPanel.Visibility = Visibility.Collapsed;
            SearchBox.Text = string.Empty;
            UnreadFilter.IsChecked = false;
            SearchListHost.Content = null;
            SearchListHost.ContentTemplate = null;
            MailboxSurface.Visibility = Visibility.Visible;
            foreach (var state in _listStates.Values.ToArray()) PrepareRestore(state);
            PositionIndicator(false);
            return true;
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => QueueSearch();
        private void UnreadFilter_Click(object sender, RoutedEventArgs e) => UpdateSearch();
        private void SearchRowsChanged(object sender, NotifyCollectionChangedEventArgs e) => QueueSearch();

        private void QueueSearch()
        {
            if (_searchAccount == null || !_isMailboxVisible) return;
            _searchTimer.Stop();
            _searchTimer.Start();
        }

        private void UnwatchSearchSources()
        {
            foreach (var source in _searchSources) source.CollectionChanged -= SearchRowsChanged;
            _searchSources.Clear();
        }

        private void UpdateSearch()
        {
            _searchTimer.Stop();
            if (_searchAccount == null || !_isMailboxVisible) return;
            if (!ReferenceEquals(_searchAccount, AuthService.Current)) { CloseSearch(); return; }
            UnwatchSearchSources();
            if (_vm.ShowCategories)
                foreach (var category in _vm.Categories) _searchSources.Add(category.Emails);
            else _searchSources.Add(_vm.Emails);
            foreach (var source in _searchSources) source.CollectionChanged += SearchRowsChanged;

            var results = _vm.SearchLoaded(SearchBox.Text, UnreadFilter.IsChecked == true);
            var prior = SearchListHost.Content as MailboxSearch;
            if (prior == null || !prior.Emails.SequenceEqual(results.Emails)) SearchListHost.Content = results;
            SearchEmpty.Visibility = results.Emails.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            var strings = AppStrings.Current;
            SearchStatus.Text = string.Format(strings.Culture, strings.SearchCount, results.Emails.Length, results.Total);
        }
    }
}
