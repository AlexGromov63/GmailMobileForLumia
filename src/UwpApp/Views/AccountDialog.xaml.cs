using System;
using System.Collections.Generic;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using GmailMobile.Services;
using GmailMobile.ViewModels;

namespace GmailMobile.Views
{
    /// <summary>
    /// Account management choices for the bottom-bar Account button. The
    /// dialog presents the saved accounts (Address/Key/IsCurrent only) and
    /// captures at most one choice; MainPageViewModel/AuthService perform
    /// the switch, add and confirmed sign-out, so this view never touches
    /// account state.
    /// </summary>
    public sealed partial class AccountDialog : ContentDialog
    {
        /// <summary>Choice captured by a tap and dispatched by the shell after ShowAsync completes.</summary>
        internal enum PendingAction { None, Switch, Add, SignOut }

        private PendingAction _pending;
        private SavedAccountSummary _pendingAccount;

        public AccountDialog(IEnumerable<SavedAccountSummary> accounts,
            MainPageViewModel viewModel)
        {
            this.InitializeComponent();
            AccountList.ItemsSource = accounts;
            // Only account-mutating controls disable while an operation owns
            // account state. The Close button always remains available.
            DataContext = viewModel;
        }

        /// <summary>
        /// Returns the single action captured before the dialog closed, exactly
        /// once. UWP allows one ContentDialog at a time, so the shell must not
        /// open the sign-in or sign-out dialogs until this dialog's ShowAsync
        /// has completed; Hide() only starts that closure, which is why the
        /// choice is recorded here instead of dispatched by an event.
        /// </summary>
        internal bool TryTakePendingAction(out PendingAction action,
            out SavedAccountSummary account)
        {
            action = _pending;
            account = _pendingAccount;
            _pending = PendingAction.None;
            _pendingAccount = null;
            return action != PendingAction.None;
        }

        // Every action only records the choice and hides the dialog. The
        // first tap wins: while the close animation runs, further taps on the
        // list, Add or SignOut must not replace the captured action or queue
        // duplicate work. Cancel/Close records nothing (None).
        private void RecordPending(PendingAction action, SavedAccountSummary account)
        {
            if (_pending != PendingAction.None) return;
            _pending = action;
            _pendingAccount = account;
            Hide();
        }

        private void AccountList_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (!(e.ClickedItem is SavedAccountSummary account)) return;
            RecordPending(PendingAction.Switch, account);
        }

        private void AddAccountButton_Click(object sender, RoutedEventArgs e)
        {
            RecordPending(PendingAction.Add, null);
        }

        private void SignOutButton_Click(object sender, RoutedEventArgs e)
        {
            RecordPending(PendingAction.SignOut, null);
        }
    }
}
