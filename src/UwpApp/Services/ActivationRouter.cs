using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.ApplicationModel.Activation;
using GmailMobile.Localization;
using GmailMobile.Models;

namespace GmailMobile.Services
{
    public enum ToastActivationKind
    {
        Message = 0,
        Summary = 1,
        Invalid = 2
    }

    /// <summary>Parsed toast launch argument. Error is localized when Kind is Invalid.</summary>
    public sealed class ToastActivationRequest
    {
        internal ToastActivationRequest(ToastActivationKind kind, string accountKey, string emailId, string error)
        {
            Kind = kind;
            AccountKey = accountKey;
            EmailId = emailId;
            Error = error;
        }

        public ToastActivationKind Kind { get; }
        public string AccountKey { get; }
        public string EmailId { get; }
        public string Error { get; }
        public bool IsMessage => Kind == ToastActivationKind.Message;
        public bool IsSummary => Kind == ToastActivationKind.Summary;
        public bool IsValid => Kind != ToastActivationKind.Invalid;
    }

    public enum ToastActivationOutcome
    {
        MessageOpened = 0,
        InboxOpened = 1,
        FallbackInbox = 2
    }

    /// <summary>Outcome of one handled activation. Error is localized on fallback.</summary>
    public sealed class ToastActivationResult
    {
        internal ToastActivationResult(ToastActivationOutcome outcome, string accountKey,
            string emailId, string error)
        {
            Outcome = outcome;
            AccountKey = accountKey;
            EmailId = emailId;
            Error = error;
        }

        public ToastActivationOutcome Outcome { get; }
        public string AccountKey { get; }
        public string EmailId { get; }
        public string Error { get; }
        public bool IsFallback => Outcome == ToastActivationOutcome.FallbackInbox;
        public bool OpenedMessage => Outcome == ToastActivationOutcome.MessageOpened;
    }

    /// <summary>
    /// Navigation sink supplied by App. The App implementation owns the real
    /// Frame, startup cleanup and page types; this router owns parsing,
    /// account validation and launch-record checks, so the same logic runs
    /// cold (no OnLaunched yet) and warm (app already running).
    /// ShowInboxAsync lands on MainPage, which is the signed-out/sign-in
    /// surface when no account is saved.
    /// </summary>
    public interface IToastActivationNavigator
    {
        Task<bool> ShowInboxAsync(string accountKey);
        Task<bool> ShowMessageAsync(string accountKey, Email email);
    }

    /// <summary>
    /// Handles toast activations for Goal D/E. Restores saved accounts with
    /// vault-only AuthService.InitializeAsync (never assumes OnLaunched ran),
    /// switches to the target account when saved, and only then opens the
    /// bounded launch preview. Malformed, stale (UIDVALIDITY changed),
    /// missing/deleted (no launch record), wrong-account (record stored
    /// under another account) and unknown-account arguments all fall back
    /// to the inbox/sign-in surface without throwing. Each call handles its
    /// activation exactly once; it never navigates directly.
    /// </summary>
    public static class ActivationRouter
    {
        private const int MaxArgumentChars = 1024;

        /// <summary>
        /// Parses a gmailmobile:toast: argument built by
        /// MailNotificationService.BuildMessageArgument/BuildSummaryArgument.
        /// Escaped segments contain no raw ':' so a plain split is exact.
        /// </summary>
        public static ToastActivationRequest ParseArgument(string argument)
        {
            var strings = AppStrings.Current;
            if (string.IsNullOrWhiteSpace(argument) || argument.Length > MaxArgumentChars)
                return Invalid(strings.ToastActivationInvalid);
            var parts = argument.Split(':');
            // prefix "gmailmobile" "toast" kind ...
            if (parts.Length < 3 ||
                !string.Equals(parts[0], "gmailmobile", StringComparison.Ordinal) ||
                !string.Equals(parts[1], "toast", StringComparison.Ordinal))
                return Invalid(strings.ToastActivationInvalid);

            if (string.Equals(parts[2], MailNotificationService.MessageArgumentKind, StringComparison.Ordinal))
            {
                if (parts.Length != 5) return Invalid(strings.ToastActivationInvalid);
                var accountKey = Unescape(parts[3]);
                var emailId = Unescape(parts[4]);
                if (AccountStore.NormalizeKey(accountKey) == null) return Invalid(strings.ToastActivationInvalid);
                string folder, validity;
                long uid;
                if (!NotificationLaunchStore.TryParseStableId(emailId, out folder, out validity, out uid))
                    return Invalid(strings.ToastActivationInvalid);
                return new ToastActivationRequest(ToastActivationKind.Message,
                    AccountStore.NormalizeKey(accountKey), emailId.Trim(), null);
            }
            if (string.Equals(parts[2], MailNotificationService.SummaryArgumentKind, StringComparison.Ordinal))
            {
                if (parts.Length != 4) return Invalid(strings.ToastActivationInvalid);
                var accountKey = Unescape(parts[3]);
                if (AccountStore.NormalizeKey(accountKey) == null) return Invalid(strings.ToastActivationInvalid);
                return new ToastActivationRequest(ToastActivationKind.Summary,
                    AccountStore.NormalizeKey(accountKey), null, null);
            }
            return Invalid(strings.ToastActivationInvalid);
        }

        public static Task<ToastActivationResult> HandleAsync(
            ToastNotificationActivatedEventArgs args, IToastActivationNavigator navigator)
        {
            return HandleArgumentAsync(args == null ? null : args.Argument, navigator);
        }

        public static async Task<ToastActivationResult> HandleArgumentAsync(
            string argument, IToastActivationNavigator navigator)
        {
            if (navigator == null)
                return new ToastActivationResult(ToastActivationOutcome.FallbackInbox,
                    null, null, AppStrings.Current.ToastActivationInvalid);
            try
            {
                return await HandleArgumentCoreAsync(argument, navigator).ConfigureAwait(false);
            }
            catch (Exception)
            {
                return await FallbackAsync(navigator, null, null,
                    AppStrings.Current.ToastActivationInvalid).ConfigureAwait(false);
            }
        }

        private static async Task<ToastActivationResult> HandleArgumentCoreAsync(
            string argument, IToastActivationNavigator navigator)
        {
            var strings = AppStrings.Current;
            try { await AuthService.InitializeAsync().ConfigureAwait(false); }
            catch (Exception) { /* fall through to the saved-account checks */ }

            var request = ParseArgument(argument);
            if (!request.IsValid)
                return await FallbackAsync(navigator, null, null, request.Error).ConfigureAwait(false);

            SavedAccountSummary target = null;
            var saved = AuthService.SavedAccounts;
            if (saved != null)
            {
                for (int i = 0; i < saved.Count; i++)
                {
                    if (saved[i] != null && string.Equals(saved[i].Key, request.AccountKey, StringComparison.Ordinal))
                    {
                        target = saved[i];
                        break;
                    }
                }
            }
            if (target == null)
            {
                return await FallbackAsync(navigator, request.AccountKey, request.EmailId,
                    strings.ToastActivationAccountUnavailable).ConfigureAwait(false);
            }

            var current = AuthService.Current;
            bool alreadyCurrent = current != null &&
                string.Equals(current.Key, request.AccountKey, StringComparison.Ordinal);
            if (!alreadyCurrent)
            {
                bool switched = false;
                try { switched = await AuthService.SwitchAccountAsync(target.Address).ConfigureAwait(false); }
                catch (Exception) { switched = false; }
                if (!switched)
                {
                    return await FallbackAsync(navigator, request.AccountKey, request.EmailId,
                        strings.ToastActivationAccountUnavailable).ConfigureAwait(false);
                }
            }

            if (request.IsSummary)
            {
                bool shown = await navigator.ShowInboxAsync(request.AccountKey).ConfigureAwait(false);
                if (shown)
                    return new ToastActivationResult(ToastActivationOutcome.InboxOpened,
                        request.AccountKey, null, null);
                return await FallbackAsync(navigator, request.AccountKey, null,
                    strings.ToastActivationInvalid).ConfigureAwait(false);
            }

            // Single message: the bounded preview must exist under exactly
            // this account and this stable identity, and its UIDVALIDITY
            // must still be the account's current one.
            string folder, validity;
            long uid;
            NotificationLaunchRecord record;
            if (!NotificationLaunchStore.TryParseStableId(request.EmailId, out folder, out validity, out uid) ||
                !NotificationLaunchStore.TryGet(request.AccountKey, request.EmailId, out record) ||
                record == null ||
                !string.Equals(record.AccountKey, request.AccountKey, StringComparison.Ordinal) ||
                !string.Equals(record.EmailId, request.EmailId, StringComparison.Ordinal) ||
                !string.Equals(record.UidValidity, validity, StringComparison.Ordinal))
            {
                return await FallbackAsync(navigator, request.AccountKey, request.EmailId,
                    strings.ToastActivationMessageUnavailable).ConfigureAwait(false);
            }

            var state = SyncStateStore.Load(request.AccountKey);
            if (state.IsBaselineInitialized && !string.IsNullOrEmpty(state.UidValidity) &&
                !string.Equals(state.UidValidity, validity, StringComparison.Ordinal))
            {
                return await FallbackAsync(navigator, request.AccountKey, request.EmailId,
                    strings.ToastActivationMessageUnavailable).ConfigureAwait(false);
            }

            bool opened = await navigator.ShowMessageAsync(request.AccountKey, record.ToEmail()).ConfigureAwait(false);
            if (opened)
            {
                return new ToastActivationResult(ToastActivationOutcome.MessageOpened,
                    request.AccountKey, request.EmailId, null);
            }
            return await FallbackAsync(navigator, request.AccountKey, request.EmailId,
                strings.ToastActivationMessageUnavailable).ConfigureAwait(false);
        }

        private static async Task<ToastActivationResult> FallbackAsync(
            IToastActivationNavigator navigator, string accountKey, string emailId, string error)
        {
            bool shown = false;
            try { shown = await navigator.ShowInboxAsync(null).ConfigureAwait(false); }
            catch (Exception) { shown = false; }
            // Even a failed inbox navigation reports the same safe outcome;
            // the app simply stays where it is instead of crashing.
            return new ToastActivationResult(ToastActivationOutcome.FallbackInbox,
                accountKey, emailId, error ?? AppStrings.Current.ToastActivationInvalid);
        }

        private static ToastActivationRequest Invalid(string error) =>
            new ToastActivationRequest(ToastActivationKind.Invalid, null, null, error);

        private static string Unescape(string value)
        {
            if (value == null) return null;
            try { return Uri.UnescapeDataString(value); }
            catch (Exception) { return null; }
        }
    }
}
