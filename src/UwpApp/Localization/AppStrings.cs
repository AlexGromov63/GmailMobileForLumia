using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using Windows.Storage;
using Windows.System.UserProfile;

namespace GmailMobile.Localization
{
    /// <summary>
    /// Small app-local string table. Keeping it in one observable object lets every
    /// open page switch language immediately without restarting the app.
    /// </summary>
    public sealed class AppStrings : INotifyPropertyChanged
    {
        private const string LanguageSetting = "ui_language";
        private static readonly CultureInfo EnglishCulture = new CultureInfo("en-US");
        private static readonly CultureInfo RussianCulture = new CultureInfo("ru-RU");
        private static AppStrings _current;

        private static readonly Dictionary<string, string> EnglishStrings = new Dictionary<string, string>
        {
            ["MailboxLoadMore"] = "Load more messages",
            ["ReaderReadableView"] = "Readable view",
            ["ReaderPrevious"] = "Previous",
            ["ReaderNext"] = "Next",
            ["ReaderSaveOriginal"] = "Save original",
            ["ReaderRetry"] = "Retry",
            ["ReaderAttachments"] = "Attachments",
            ["ReaderOpen"] = "Open attachment",
            ["ReaderSave"] = "Save attachment",
            ["ReaderRendering"] = "Rendering email…",
            ["ReaderLoading"] = "Loading message",
            ["ReaderCancelled"] = "Loading stopped. Tap Retry to continue.",
            ["ReaderRetryHint"] = "Could not finish loading. Tap Retry.",
            ["ReaderMarkReadFailed"] = "Could not mark as read.",
            ["ReaderFile"] = "Email file",
            ["ReaderNoHandler"] = "No installed app can open this attachment. Use Save attachment.",
            ["ReaderDecodeWarning"] = "Some content could not be decoded. Save original preserves the complete message.",
            ["ReaderPartDecodeWarning"] = "A message part could not be decoded. Save original preserves it.",
            ["ReaderUnknownCharset"] = "An unknown character set was read as UTF-8. Save original preserves the source.",
            ["ReaderMoreAttachments"] = "Additional attachments are available in Save original.",
            ["ReaderIncompleteMime"] = "The message structure is incomplete. Partial content is shown; Save original preserves the source.",
            ["ReaderNoReadableText"] = "No readable text. Check the attachments or save the original message.",
            ["ReaderMessageTooLarge"] = "This message is larger than 64 MiB and cannot be opened on the phone.",
            ["ReaderInlineImage"] = "[image: {0}]",
            ["ReaderInlineImageOnly"] = "[image]",
            ["ReaderKiB"] = "KiB",
            ["AppSubtitle"] = "Mobile mailbox",
            ["Back"] = "Back",
            ["Refresh"] = "Refresh",
            ["Compose"] = "Compose",
            ["SignIn"] = "Sign In",
            ["SignOut"] = "Sign Out",
            ["SignOutConfirmTitle"] = "Sign out?",
            ["SignOutConfirmMessage"] = "Sign out of {0} on this device?",
            ["SignInButton"] = "Sign in",
            ["Settings"] = "Settings",
            ["Inbox"] = "Inbox",
            ["Sent"] = "Sent",
            ["Drafts"] = "Drafts",
            ["Trash"] = "Trash",
            ["Primary"] = "Primary",
            ["Social"] = "Social",
            ["Promotions"] = "Promotions",
            ["Updates"] = "Updates",
            ["Forums"] = "Forums",
            ["SignInToGmail"] = "Sign in to Gmail",
            ["SignInPrompt"] = "Use the Sign In command below to connect your Gmail account.",
            ["CouldNotLoad"] = "Could not load",
            ["NoMessagesIn"] = "No messages in",
            ["NoMessagesCategory"] = "No messages in this category",
            ["NewMessagesHere"] = "New messages in this folder will appear here. Tap Refresh to check again.",
            ["ErrorHint"] = "Check the message above, then tap Refresh to try again.",
            ["CategoryEmptyHint"] = "New messages in this category will appear here. Tap Refresh to check again.",
            ["SignInCancelled"] = "Sign-in was cancelled.",
            ["Yesterday"] = "Yesterday",
            ["To"] = "To",
            ["MoveToTrash"] = "Move to Trash",
            ["ShowingPreview"] = "Showing preview.",
            ["ShowingFirst4Mb"] = "Showing only the first 4 MB of this message.",
            ["NoReadableText"] = "No readable text in this message.",
            ["NoSubject"] = "(no subject)",
            ["UnknownSender"] = "(Unknown sender)",
            ["NoPreview"] = "(no preview)",
            ["MessageTruncated"] = "This message is too long for the phone. Only the first part is shown.",
            ["HtmlTooComplex"] = "This HTML message is too complex to display.",
            ["CouldNotDelete"] = "The email could not be deleted.",
            ["DeleteFailed"] = "Delete failed:",
            ["NewMessage"] = "New message",
            ["ComposeSubtitle"] = "Sent through your Gmail account",
            ["Subject"] = "Subject",
            ["Message"] = "Message",
            ["ToPlaceholder"] = "name@example.com",
            ["SubjectPlaceholder"] = "What is this message about?",
            ["MessagePlaceholder"] = "Write your message",
            ["Sending"] = "Sending…",
            ["Send"] = "Send",
            ["DraftRestoreError"] = "Could not restore your saved draft.",
            ["DraftSaveError"] = "Could not save your draft. Check free space.",
            ["DraftRemoveError"] = "Sent, but the saved draft could not be removed.",
            ["ComposeNeedsFields"] = "Please fill in both To and Subject.",
            ["SendingFailed"] = "Sending failed. Please try again.",
            ["ConnectGmail"] = "Connect Gmail",
            ["Cancel"] = "Cancel",
            ["AppPasswordTitle"] = "Use a Google app password",
            ["AppPasswordInstructions"] = "Turn on 2-Step Verification first. Never enter your regular Google password.",
            ["CreateAppPassword"] = "Create an app password",
            ["GmailAddress"] = "Gmail address",
            ["GmailAddressPlaceholder"] = "name@gmail.com",
            ["AppPasswordField"] = "16-character app password",
            ["AppPasswordStoredNote"] = "Spaces are accepted. The password is stored only in Windows PasswordVault.",
            ["InvalidSignInDetails"] = "Enter your full email address and the 16-character password Google generated.",
            ["SignInRejected"] = "Gmail rejected the app password. Create a new one and sign in again.",
            ["SignInRefused"] = "Gmail refused sign-in. Check your email, app password and account permissions.",
            ["SignInRequired"] = "Please sign in first.",
            ["MailTimedOut"] = "Gmail timed out. Check your connection.",
            ["MessageMoved"] = "Message moved or removed. Refresh the mailbox.",
            ["SettingsTitle"] = "Settings",
            ["SettingsSubtitle"] = "Personalize Gmail Mobile",
            ["LanguageTitle"] = "Language",
            ["LanguageDescription"] = "Choose the language used by the app. Message content is not translated.",
            ["AppearanceTitle"] = "Appearance",
            ["AppearanceDescription"] = "Follows your phone's light or dark theme and accent color automatically. High Contrast is supported.",
            ["English"] = "English",
            ["Russian"] = "Русский"
        };

        private static readonly Dictionary<string, string> RussianStrings = new Dictionary<string, string>
        {
            ["MailboxLoadMore"] = "Загрузить ещё письма",
            ["ReaderReadableView"] = "Режим чтения",
            ["ReaderPrevious"] = "Назад",
            ["ReaderNext"] = "Далее",
            ["ReaderSaveOriginal"] = "Сохранить оригинал",
            ["ReaderRetry"] = "Повторить",
            ["ReaderAttachments"] = "Вложения",
            ["ReaderOpen"] = "Открыть вложение",
            ["ReaderSave"] = "Сохранить вложение",
            ["ReaderRendering"] = "Отображение письма…",
            ["ReaderLoading"] = "Загрузка письма",
            ["ReaderCancelled"] = "Загрузка остановлена. Нажмите «Повторить».",
            ["ReaderRetryHint"] = "Не удалось загрузить письмо. Нажмите «Повторить».",
            ["ReaderMarkReadFailed"] = "Не удалось отметить как прочитанное.",
            ["ReaderFile"] = "Файл письма",
            ["ReaderNoHandler"] = "Нет приложения для открытия этого вложения. Сохраните его.",
            ["ReaderDecodeWarning"] = "Не удалось декодировать часть содержимого. Полное письмо сохранено в оригинале.",
            ["ReaderPartDecodeWarning"] = "Не удалось декодировать часть письма. Она сохранена в оригинале.",
            ["ReaderUnknownCharset"] = "Неизвестная кодировка прочитана как UTF-8. Исходник сохранён в оригинале.",
            ["ReaderMoreAttachments"] = "Остальные вложения доступны в сохранённом оригинале.",
            ["ReaderIncompleteMime"] = "Структура письма повреждена. Показана доступная часть; исходник сохранён в оригинале.",
            ["ReaderNoReadableText"] = "Нет читаемого текста. Проверьте вложения или сохраните оригинал письма.",
            ["ReaderMessageTooLarge"] = "Письмо больше 64 МиБ и не может быть открыто на телефоне.",
            ["ReaderInlineImage"] = "[изображение: {0}]",
            ["ReaderInlineImageOnly"] = "[изображение]",
            ["ReaderKiB"] = "КиБ",
            ["AppSubtitle"] = "Мобильная почта",
            ["Back"] = "Назад",
            ["Refresh"] = "Обновить",
            ["Compose"] = "Написать",
            ["SignIn"] = "Войти",
            ["SignOut"] = "Выйти",
            ["SignOutConfirmTitle"] = "Выйти из аккаунта?",
            ["SignOutConfirmMessage"] = "Выйти из аккаунта {0} на этом устройстве?",
            ["SignInButton"] = "Войти",
            ["Settings"] = "Параметры",
            ["Inbox"] = "Входящие",
            ["Sent"] = "Отправленные",
            ["Drafts"] = "Черновики",
            ["Trash"] = "Корзина",
            ["Primary"] = "Основные",
            ["Social"] = "Соцсети",
            ["Promotions"] = "Акции",
            ["Updates"] = "Обновления",
            ["Forums"] = "Форумы",
            ["SignInToGmail"] = "Войдите в Gmail",
            ["SignInPrompt"] = "Используйте команду «Войти» ниже, чтобы подключить аккаунт Gmail.",
            ["CouldNotLoad"] = "Не удалось загрузить",
            ["NoMessagesIn"] = "Нет писем:",
            ["NoMessagesCategory"] = "В этой категории нет писем",
            ["NewMessagesHere"] = "Новые письма появятся здесь. Нажмите «Обновить», чтобы проверить снова.",
            ["ErrorHint"] = "Проверьте сообщение выше и нажмите «Обновить», чтобы повторить.",
            ["CategoryEmptyHint"] = "Новые письма этой категории появятся здесь. Нажмите «Обновить», чтобы проверить.",
            ["SignInCancelled"] = "Вход отменён.",
            ["Yesterday"] = "Вчера",
            ["To"] = "Кому",
            ["MoveToTrash"] = "В корзину",
            ["ShowingPreview"] = "Показан предпросмотр.",
            ["ShowingFirst4Mb"] = "Показаны только первые 4 МБ сообщения.",
            ["NoReadableText"] = "В сообщении нет читаемого текста.",
            ["NoSubject"] = "(без темы)",
            ["UnknownSender"] = "(Неизвестный отправитель)",
            ["NoPreview"] = "(нет предпросмотра)",
            ["MessageTruncated"] = "Письмо слишком длинное для телефона. Показано только начало.",
            ["HtmlTooComplex"] = "Это HTML-письмо слишком сложное для отображения.",
            ["CouldNotDelete"] = "Не удалось удалить письмо.",
            ["DeleteFailed"] = "Ошибка удаления:",
            ["NewMessage"] = "Новое письмо",
            ["ComposeSubtitle"] = "Отправляется с вашего аккаунта Gmail",
            ["Subject"] = "Тема",
            ["Message"] = "Сообщение",
            ["ToPlaceholder"] = "name@example.com",
            ["SubjectPlaceholder"] = "О чём это письмо?",
            ["MessagePlaceholder"] = "Введите сообщение",
            ["Sending"] = "Отправка…",
            ["Send"] = "Отправить",
            ["DraftRestoreError"] = "Не удалось восстановить сохранённый черновик.",
            ["DraftSaveError"] = "Не удалось сохранить черновик. Проверьте свободное место.",
            ["DraftRemoveError"] = "Письмо отправлено, но черновик не удалось удалить.",
            ["ComposeNeedsFields"] = "Заполните поля «Кому» и «Тема».",
            ["SendingFailed"] = "Не удалось отправить письмо. Попробуйте снова.",
            ["ConnectGmail"] = "Подключить Gmail",
            ["Cancel"] = "Отмена",
            ["AppPasswordTitle"] = "Используйте пароль приложения Google",
            ["AppPasswordInstructions"] = "Сначала включите двухэтапную аутентификацию. Не вводите обычный пароль Google.",
            ["CreateAppPassword"] = "Создать пароль приложения",
            ["GmailAddress"] = "Адрес Gmail",
            ["GmailAddressPlaceholder"] = "name@gmail.com",
            ["AppPasswordField"] = "16-значный пароль приложения",
            ["AppPasswordStoredNote"] = "Пробелы допускаются. Пароль хранится только в Windows PasswordVault.",
            ["InvalidSignInDetails"] = "Введите полный адрес и 16-значный пароль, созданный Google.",
            ["SignInRejected"] = "Gmail отклонил пароль приложения. Создайте новый пароль и войдите снова.",
            ["SignInRefused"] = "Gmail отклонил вход. Проверьте адрес, пароль приложения и разрешения аккаунта.",
            ["SignInRequired"] = "Сначала войдите в аккаунт.",
            ["MailTimedOut"] = "Gmail не ответил вовремя. Проверьте подключение.",
            ["MessageMoved"] = "Письмо перемещено или удалено. Обновите почту.",
            ["SettingsTitle"] = "Параметры",
            ["SettingsSubtitle"] = "Настройте Gmail Mobile",
            ["LanguageTitle"] = "Язык",
            ["LanguageDescription"] = "Выберите язык интерфейса. Содержимое писем не переводится.",
            ["AppearanceTitle"] = "Оформление",
            ["AppearanceDescription"] = "Автоматически использует светлую или тёмную тему телефона и цвет акцента. Поддерживается режим высокой контрастности.",
            ["English"] = "English",
            ["Russian"] = "Русский"
        };

        private string _language;

        public AppStrings()
        {
            _current = this;
            _language = LoadLanguage();
        }

        public static AppStrings Current => _current ?? (_current = new AppStrings());

        public string LanguageCode => _language;
        public bool IsRussian => _language == "ru";
        public CultureInfo Culture => IsRussian ? RussianCulture : EnglishCulture;

        public event PropertyChangedEventHandler PropertyChanged;
        public event EventHandler LanguageChanged;

        public string AppSubtitle => T("AppSubtitle");
        public string Back => T("Back");
        public string MailboxLoadMore => T(nameof(MailboxLoadMore));
        public string Refresh => T("Refresh");
        public string Compose => T("Compose");
        public string SignIn => T("SignIn");
        public string SignOutConfirmTitle => T(nameof(SignOutConfirmTitle));
        public string SignOutConfirmMessage => T(nameof(SignOutConfirmMessage));
        public string SignOut => T("SignOut");
        public string SignInButton => T("SignInButton");
        public string Settings => T("Settings");
        public string Inbox => T("Inbox");
        public string Sent => T("Sent");
        public string Drafts => T("Drafts");
        public string Trash => T("Trash");
        public string Primary => T("Primary");
        public string Social => T("Social");
        public string Promotions => T("Promotions");
        public string Updates => T("Updates");
        public string Forums => T("Forums");
        public string SignInToGmail => T("SignInToGmail");
        public string SignInPrompt => T("SignInPrompt");
        public string CouldNotLoad => T("CouldNotLoad");
        public string NoMessagesIn => T("NoMessagesIn");
        public string NoMessagesCategory => T("NoMessagesCategory");
        public string NewMessagesHere => T("NewMessagesHere");
        public string ErrorHint => T("ErrorHint");
        public string CategoryEmptyHint => T("CategoryEmptyHint");
        public string SignInCancelled => T("SignInCancelled");
        public string Yesterday => T("Yesterday");
        public string To => T("To");
        public string MoveToTrash => T("MoveToTrash");
        public string ShowingPreview => T("ShowingPreview");
        public string ShowingFirst4Mb => T("ShowingFirst4Mb");
        public string NoReadableText => T("NoReadableText");
        public string NoSubject => T("NoSubject");
        public string UnknownSender => T("UnknownSender");
        public string NoPreview => T("NoPreview");
        public string MessageTruncated => T("MessageTruncated");
        public string HtmlTooComplex => T("HtmlTooComplex");
        public string CouldNotDelete => T("CouldNotDelete");
        public string DeleteFailed => T("DeleteFailed");
        public string NewMessage => T("NewMessage");
        public string ComposeSubtitle => T("ComposeSubtitle");
        public string Subject => T("Subject");
        public string Message => T("Message");
        public string ToPlaceholder => T("ToPlaceholder");
        public string SubjectPlaceholder => T("SubjectPlaceholder");
        public string MessagePlaceholder => T("MessagePlaceholder");
        public string Sending => T("Sending");
        public string Send => T("Send");
        public string DraftRestoreError => T("DraftRestoreError");
        public string DraftSaveError => T("DraftSaveError");
        public string DraftRemoveError => T("DraftRemoveError");
        public string ComposeNeedsFields => T("ComposeNeedsFields");
        public string SendingFailed => T("SendingFailed");
        public string ConnectGmail => T("ConnectGmail");
        public string Cancel => T("Cancel");
        public string AppPasswordTitle => T("AppPasswordTitle");
        public string AppPasswordInstructions => T("AppPasswordInstructions");
        public string CreateAppPassword => T("CreateAppPassword");
        public string GmailAddress => T("GmailAddress");
        public string GmailAddressPlaceholder => T("GmailAddressPlaceholder");
        public string AppPasswordField => T("AppPasswordField");
        public string AppPasswordStoredNote => T("AppPasswordStoredNote");
        public string InvalidSignInDetails => T("InvalidSignInDetails");
        public string SignInRejected => T("SignInRejected");
        public string SignInRefused => T("SignInRefused");
        public string SignInRequired => T("SignInRequired");
        public string MailTimedOut => T("MailTimedOut");
        public string MessageMoved => T("MessageMoved");
        public string SettingsTitle => T("SettingsTitle");
        public string SettingsSubtitle => T("SettingsSubtitle");
        public string LanguageTitle => T("LanguageTitle");
        public string LanguageDescription => T("LanguageDescription");
        public string AppearanceTitle => T("AppearanceTitle");
        public string AppearanceDescription => T("AppearanceDescription");
        public string English => T("English");
        public string Russian => T("Russian");

        public void SetLanguage(string languageCode)
        {
            if (languageCode != "en" && languageCode != "ru") return;
            if (_language == languageCode) return;

            _language = languageCode;
            try
            {
                ApplicationData.Current.LocalSettings.Values[LanguageSetting] = languageCode;
            }
            catch (Exception)
            {
                // The setting is still applied for this session.
            }
            RaiseAll();
            LanguageChanged?.Invoke(this, EventArgs.Empty);
        }

        public string FolderName(string folder)
        {
            switch (folder)
            {
                case "INBOX": return Inbox;
                case "SENT": return Sent;
                case "DRAFTS": return Drafts;
                case "TRASH": return Trash;
                default: return folder ?? string.Empty;
            }
        }

        public string ReaderReadableView => T(nameof(ReaderReadableView));
        public string ReaderPrevious => T(nameof(ReaderPrevious));
        public string ReaderNext => T(nameof(ReaderNext));
        public string ReaderSaveOriginal => T(nameof(ReaderSaveOriginal));
        public string ReaderRetry => T(nameof(ReaderRetry));
        public string ReaderAttachments => T(nameof(ReaderAttachments));
        public string ReaderOpen => T(nameof(ReaderOpen));
        public string ReaderSave => T(nameof(ReaderSave));
        public string ReaderRendering => T(nameof(ReaderRendering));
        public string ReaderLoading => T(nameof(ReaderLoading));
        public string ReaderCancelled => T(nameof(ReaderCancelled));
        public string ReaderRetryHint => T(nameof(ReaderRetryHint));
        public string ReaderMarkReadFailed => T(nameof(ReaderMarkReadFailed));
        public string ReaderFile => T(nameof(ReaderFile));
        public string ReaderNoHandler => T(nameof(ReaderNoHandler));
        public string ReaderDecodeWarning => T(nameof(ReaderDecodeWarning));
        public string ReaderPartDecodeWarning => T(nameof(ReaderPartDecodeWarning));
        public string ReaderUnknownCharset => T(nameof(ReaderUnknownCharset));
        public string ReaderMoreAttachments => T(nameof(ReaderMoreAttachments));
        public string ReaderIncompleteMime => T(nameof(ReaderIncompleteMime));
        public string ReaderNoReadableText => T(nameof(ReaderNoReadableText));
        public string ReaderMessageTooLarge => T(nameof(ReaderMessageTooLarge));
        public string ReaderInlineImage => T(nameof(ReaderInlineImage));
        public string ReaderInlineImageOnly => T(nameof(ReaderInlineImageOnly));
        public string ReaderKiB => T(nameof(ReaderKiB));

        private string T(string key)
        {
            var table = IsRussian ? RussianStrings : EnglishStrings;
            string value;
            return table.TryGetValue(key, out value) ? value : key;
        }

        private static string LoadLanguage()
        {
            try
            {
                var saved = ApplicationData.Current.LocalSettings.Values[LanguageSetting] as string;
                if (saved == "en" || saved == "ru") return saved;
                if (GlobalizationPreferences.Languages.Any(l =>
                    l.StartsWith("ru", StringComparison.OrdinalIgnoreCase)))
                    return "ru";
            }
            catch (Exception)
            {
                // Use English when device settings are unavailable.
            }
            return "en";
        }

        private void RaiseAll()
        {
            Raise(nameof(ReaderReadableView));
            Raise(nameof(ReaderPrevious));
            Raise(nameof(ReaderNext));
            Raise(nameof(ReaderSaveOriginal));
            Raise(nameof(ReaderRetry));
            Raise(nameof(ReaderAttachments));
            Raise(nameof(ReaderOpen));
            Raise(nameof(ReaderSave));
            Raise(nameof(ReaderRendering));
            Raise(nameof(ReaderLoading));
            Raise(nameof(ReaderCancelled));
            Raise(nameof(ReaderRetryHint));
            Raise(nameof(ReaderMarkReadFailed));
            Raise(nameof(ReaderFile));
            Raise(nameof(ReaderNoHandler));
            Raise(nameof(ReaderDecodeWarning));
            Raise(nameof(ReaderPartDecodeWarning));
            Raise(nameof(ReaderUnknownCharset));
            Raise(nameof(ReaderMoreAttachments));
            Raise(nameof(ReaderIncompleteMime));
            Raise(nameof(ReaderNoReadableText));
            Raise(nameof(ReaderMessageTooLarge));
            Raise(nameof(ReaderInlineImage));
            Raise(nameof(ReaderInlineImageOnly));
            Raise(nameof(ReaderKiB));
            Raise(nameof(AppSubtitle));
            Raise(nameof(Back));
            Raise(nameof(MailboxLoadMore));
            Raise(nameof(Refresh));
            Raise(nameof(Compose));
            Raise(nameof(SignIn));
            Raise(nameof(SignOut));
            Raise(nameof(SignOutConfirmTitle));
            Raise(nameof(SignOutConfirmMessage));
            Raise(nameof(SignInButton));
            Raise(nameof(Settings));
            Raise(nameof(Inbox));
            Raise(nameof(Sent));
            Raise(nameof(Drafts));
            Raise(nameof(Trash));
            Raise(nameof(Primary));
            Raise(nameof(Social));
            Raise(nameof(Promotions));
            Raise(nameof(Updates));
            Raise(nameof(Forums));
            Raise(nameof(SignInToGmail));
            Raise(nameof(SignInPrompt));
            Raise(nameof(CouldNotLoad));
            Raise(nameof(NoMessagesIn));
            Raise(nameof(NoMessagesCategory));
            Raise(nameof(NewMessagesHere));
            Raise(nameof(ErrorHint));
            Raise(nameof(CategoryEmptyHint));
            Raise(nameof(SignInCancelled));
            Raise(nameof(Yesterday));
            Raise(nameof(To));
            Raise(nameof(MoveToTrash));
            Raise(nameof(ShowingPreview));
            Raise(nameof(ShowingFirst4Mb));
            Raise(nameof(NoReadableText));
            Raise(nameof(NoSubject));
            Raise(nameof(UnknownSender));
            Raise(nameof(NoPreview));
            Raise(nameof(MessageTruncated));
            Raise(nameof(HtmlTooComplex));
            Raise(nameof(CouldNotDelete));
            Raise(nameof(DeleteFailed));
            Raise(nameof(NewMessage));
            Raise(nameof(ComposeSubtitle));
            Raise(nameof(Subject));
            Raise(nameof(Message));
            Raise(nameof(ToPlaceholder));
            Raise(nameof(SubjectPlaceholder));
            Raise(nameof(MessagePlaceholder));
            Raise(nameof(Sending));
            Raise(nameof(Send));
            Raise(nameof(DraftRestoreError));
            Raise(nameof(DraftSaveError));
            Raise(nameof(DraftRemoveError));
            Raise(nameof(ComposeNeedsFields));
            Raise(nameof(SendingFailed));
            Raise(nameof(ConnectGmail));
            Raise(nameof(Cancel));
            Raise(nameof(AppPasswordTitle));
            Raise(nameof(AppPasswordInstructions));
            Raise(nameof(CreateAppPassword));
            Raise(nameof(GmailAddress));
            Raise(nameof(GmailAddressPlaceholder));
            Raise(nameof(AppPasswordField));
            Raise(nameof(AppPasswordStoredNote));
            Raise(nameof(InvalidSignInDetails));
            Raise(nameof(SignInRejected));
            Raise(nameof(SignInRefused));
            Raise(nameof(SignInRequired));
            Raise(nameof(MailTimedOut));
            Raise(nameof(MessageMoved));
            Raise(nameof(SettingsTitle));
            Raise(nameof(SettingsSubtitle));
            Raise(nameof(LanguageTitle));
            Raise(nameof(LanguageDescription));
            Raise(nameof(AppearanceTitle));
            Raise(nameof(AppearanceDescription));
            Raise(nameof(English));
            Raise(nameof(Russian));
        }

        private void Raise(string propertyName) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
