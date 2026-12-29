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
            ["SearchMail"] = "Search mail",
            ["AppUpdates"] = "App updates",
            ["InstalledVersion"] = "Installed version {0}",
            ["CheckRelease"] = "Check for updates",
            ["CheckingRelease"] = "Checking GitHub…",
            ["ReleaseCurrent"] = "No newer Lumia version is available.",
            ["ReleaseAvailable"] = "Version {0} is available. Open the downloaded bundle to confirm installation in Windows.",
            ["ReleaseUnavailable"] = "Couldn’t verify a Lumia update. Try again later or open GitHub releases.",
            ["DownloadRelease"] = "Download for Lumia",
            ["ReleaseHistory"] = "GitHub releases",
            ["SearchHint"] = "Search loaded mail",
            ["SearchCount"] = "{0} of {1} loaded messages",
            ["SearchNone"] = "No matches in loaded mail",
            ["SearchHelp"] = "Try a name, address, subject or preview.",
            ["UnreadOnly"] = "Unread",
            ["CloseSearch"] = "Close search",
            ["FromLabel"] = "From",
            ["ReaderDetails"] = "Message details",
            ["ReaderWhen"] = "Date",
            ["DiscardDraft"] = "Discard draft",
            ["DiscardPrompt"] = "Remove this draft from this device and close the editor? The original files and Gmail messages stay intact.",
            ["DiscardFailed"] = "Could not discard the draft. Your message is still open.",
            ["DraftSavedLocal"] = "Draft saved on this device",
            ["DraftRestoredLocal"] = "Draft restored",
            ["DraftEditing"] = "Unsaved changes",
            ["ComposeFiles"] = "Attachments · {0} of {1} · {2:0.##} MB of 10 MB",
            ["DeliveryTools"] = "Delivery status and tests",
            ["DeliveryHide"] = "Hide delivery tools",
            ["AlertSettings"] = "Notifications and privacy",
            ["AccountPickerHint"] = "Choose a mailbox to switch accounts.",
            ["ReaderProgress"] = "{0:0}% · {1} of {2} KiB",
            ["MailboxLoadMore"] = "Load more messages",
            ["ReaderReadableView"] = "Readable view",
            ["ReaderOriginalView"] = "Original view",
            ["ReaderBackToTop"] = "Back to top",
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
            ["ReaderNoReadableText"] = "No message text.",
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
            ["Account"] = "Account",
            ["AccountCurrent"] = "Current account",
            ["AddAccount"] = "Add account",
            ["SignOutConfirmTitle"] = "Sign out?",
            ["SignOutConfirmMessage"] = "Sign out of {0} on this device?",
            ["SignOutFallbackConfirmMessage"] = "Sign out of {0}? Another saved account will become active, if available.",
            ["SignInButton"] = "Sign in",
            ["Settings"] = "Settings",
            ["Inbox"] = "Inbox",
            ["Sent"] = "Sent",
            ["Drafts"] = "Drafts",
            ["NewMailNotice"] = "New message received",
            ["Spam"] = "Spam",
            ["MarkSpam"] = "Mark as spam",
            ["Reply"] = "Reply",
            ["SpamFailed"] = "Could not mark this message as spam. Please try again.",
            ["Trash"] = "Trash",
            ["Primary"] = "Primary",
            ["Social"] = "Social",
            ["Promotions"] = "Promotions",
            ["Updates"] = "Updates",
            ["Forums"] = "Forums",
            ["SignInToGmail"] = "Sign in to Gmail",
            ["SignInPrompt"] = "Use the Sign In command below to connect your Gmail account.",
            ["CredentialStoreUnavailable"] = "Windows could not read the saved Gmail accounts. Tap Refresh to try again.",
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
            ["NoReadableText"] = "No message text.",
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
            ["SendingOutcomeUnknown"] = "Sending may have completed. Check Sent before retrying.",
            ["Attach"] = "Attach",
            ["Attachments"] = "Attachments",
            ["RemoveAttachment"] = "Remove attachment",
            ["AttachmentLimit"] = "You can attach up to 5 files.",
            ["AttachmentTooLarge"] = "Attachments must be 10 MB or less in total.",
            ["AttachmentReadFailed"] = "Could not read the attachment.",
            ["AttachmentsDraftNote"] = "Attachments are not saved in drafts.",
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
            ["ImapUnreachable"] = "Cannot reach imap.gmail.com on port 993. Try another network and tap Refresh.",
            ["SavedMail"] = "Offline · Saved {0:g}",
            ["MailTimedOut"] = "Gmail timed out. Check your connection.",
            ["MessageMoved"] = "Message moved or removed. Refresh the mailbox.",
            ["SettingsTitle"] = "Settings",
            ["SettingsSubtitle"] = "Personalize Gmail Mobile",
            ["LanguageTitle"] = "Language",
            ["LanguageDescription"] = "Choose the language used by the app. Message content is not translated.",
            ["MailUpdatesTitle"] = "Mail updates",
            ["MailUpdatesDescription"] = "Choose when to check all accounts.",
            ["MailUpdatesBackgroundTitle"] = "Background checks",
            ["MailUpdatesBackgroundDescription"] = "Check on a schedule and when the connection returns, even with the app closed.",
            ["MailUpdatesLiveTitle"] = "Live connection",
            ["MailUpdatesLiveDescription"] = "Get mail as it arrives when supported. Otherwise the open app checks every 30 seconds.",
            ["MailUpdatesIntervalTitle"] = "Check every",
            ["MailUpdatesIntervalDescription"] = "Backup schedule for background checks.",
            ["MailUpdatesInterval15"] = "15 minutes",
            ["MailUpdatesInterval30"] = "30 minutes",
            ["MailUpdatesInterval60"] = "1 hour",
            ["MailUpdatesNotificationsTitle"] = "Notifications",
            ["MailUpdatesNotificationsDescription"] = "Show a notification when new mail arrives.",
            ["MailUpdatesForegroundTitle"] = "While the app is open",
            ["MailUpdatesForegroundDescription"] = "Also show alerts while you use the app.",
            ["MailUpdatesDetailsTitle"] = "Show sender and subject",
            ["MailUpdatesDetailsDescription"] = "Used in notifications and on the Live Tile.",
            ["MailUpdatesTimingNote"] = "Windows may delay scheduled checks to save battery. Live delivery uses a separate connection.",
            ["DeliveryCheck"] = "Check mail delivery status",
            ["RepairSync"] = "Reset sync for the active account",
            ["RepairExplanation"] = "The saved sync position is damaged. Resetting skips alerts for mail already in the Inbox at the next check. Your mail stays in Gmail.",
            ["SyncReadFailed"] = "Could not read the sync position. The next check will try again.",
            ["DeliverySlot"] = "Account {0}",
            ["DeliveryNote"] = "Times are UTC. * marks the active account. Submitted means Windows received the request. Check Action Center for delivery.",
            ["SocketNever"] = "Never",
            ["LastMailToast"] = "Last mail notification sent to Windows {0:g}",
            ["SocketHandoffStatus"] = "Last handoff status",
            ["SocketLiveState"] = "Live mail",
            ["LastSocketTransfer"] = "Last socket handoff to Windows {0:g}",
            ["SocketWakeStatus"] = "Last socket task",
            ["LastSocketActivity"] = "Last network wake from Windows {0:g}",
            ["LastTimerCheck"] = "Last successful periodic check {0:g}",
            ["LastRecoveryCheck"] = "Last successful check after network recovery {0}",
            ["DelayedTest"] = "Test notification in 30 seconds",
            ["DelayedTestSent"] = "Close the app now. Windows will send a test in 30 seconds. This checks notification delivery only.",
            ["TimerIncomplete"] = "Check started at {0:g}. No successful mail sync recorded yet.",
            ["TimerOff"] = "Periodic checks are off.",
            ["TimerDenied"] = "Windows blocks background checks. Allow Gmail Mobile to run in the background in battery settings.",
            ["BackgroundAccess"] = "Windows background access",
            ["TimerRegistered"] = "Background checks registered every {0} min. Windows may delay them.",
            ["TimerMissing"] = "Background checks are not registered. Check sign-in and background permissions.",
            ["BrokerAwakeOnly"] = "Live mail can arrive while the phone is awake. This connection cannot wake it from sleep.",
            ["MailUpdatesBrokerAvailable"] = "Socket wake is available; periodic background checks remain the fallback.",
            ["MailUpdatesBrokerFallback"] = "Socket wake is unavailable; use periodic background checks as the fallback.",
            ["MailUpdatesTestButton"] = "Test notification",
            ["MailUpdatesTestDescription"] = "Shows a local test toast. It does not create a message or change unread mail.",
            ["MailUpdatesTestSent"] = "Test notification sent. Check the notification center if the popup was not visible.",
            ["ToastBlockedApp"] = "Notifications for Gmail Mobile are off. Enable them in Windows Settings → System → Notifications.",
            ["ToastBlockedUser"] = "Windows notifications are off for this user. Enable notifications in Windows Settings → System → Notifications.",
            ["ToastBlockedPolicy"] = "A Windows policy blocks notifications. Contact the administrator of this Windows installation.",
            ["ToastBlockedManifest"] = "Windows reports that the installed package cannot send notifications. Rebuild and redeploy Gmail Mobile; its source manifest enables toasts.",
            ["MailUpdatesTestDisabled"] = "Windows is blocking notifications for Gmail Mobile.",
            ["MailUpdatesTestError"] = "Could not show the test notification. Check notification settings and try again.",
            ["AppearanceTitle"] = "Appearance",
            ["AppearanceDescription"] = "Follows your phone's light or dark theme and accent color automatically. High Contrast is supported.",
            ["StorageTitle"] = "Storage",
            ["StorageDescription"] = "Previews and opened originals are stored only on this phone to speed up startup and offline reading.",
            ["StorageDownloadedMessagesLabel"] = "Downloaded messages",
            ["StorageDownloadedMessagesNote"] = "Downloaded-message storage only, not total app storage.",
            ["StorageCalculating"] = "Calculating…",
            ["StorageUnavailable"] = "Unavailable",
            ["StorageKiB"] = "KiB",
            ["StorageMiB"] = "MiB",
            ["StorageClearButton"] = "Clear cached mail",
            ["StorageClearing"] = "Clearing…",
            ["StorageClearDescription"] = "Deletes local preview and opened-message cache only. Gmail server mail, accounts, credentials and settings are not deleted. Cache may rebuild during normal use.",
            ["StorageClearConfirmTitle"] = "Clear cached mail?",
            ["StorageClearConfirmMessage"] = "This deletes local preview and opened-message cache only. It never deletes Gmail server mail, accounts, credentials or settings. The cache may rebuild during normal use.",
            ["StorageClearConfirmAction"] = "Clear cache",
            ["StorageClearSuccess"] = "Local cached mail cleared.",
            ["StorageClearError"] = "Could not clear all cached mail. Some downloaded items may remain. Try again.",
            ["StorageClearConfirmFailed"] = "Could not open the confirmation dialog. Try again.",
            ["NotificationNewMessageTitle"] = "New message",
            ["NotificationNewMessageBody"] = "{0}: {1}",
            ["NotificationPrivateMessageBody"] = "New mail arrived in your inbox.",
            ["NotificationMultipleTitle"] = "{0} new messages",
            ["NotificationTapToOpenInbox"] = "Tap to open your inbox.",
            ["NotificationAccessibilityUnread"] = "{0} unread messages",
            ["TileUnreadLine"] = "{0} unread",
            ["TileNoUnread"] = "No unread mail",
            ["ToastActivationInvalid"] = "This notification link is no longer valid. Opening your inbox.",
            ["ToastActivationAccountUnavailable"] = "This account is no longer available. Opening your inbox.",
            ["ToastActivationMessageUnavailable"] = "This message is no longer available. Opening your inbox.",
            ["English"] = "English",
            ["Russian"] = "Русский"
        };

        private static readonly Dictionary<string, string> RussianStrings = new Dictionary<string, string>
        {
            ["SearchMail"] = "Поиск писем",
            ["AppUpdates"] = "Обновления приложения",
            ["InstalledVersion"] = "Установлена версия {0}",
            ["CheckRelease"] = "Проверить обновления",
            ["CheckingRelease"] = "Проверяем GitHub…",
            ["ReleaseCurrent"] = "Более новой версии для Lumia нет.",
            ["ReleaseAvailable"] = "Доступна версия {0}. Откройте скачанный пакет и подтвердите установку в Windows.",
            ["ReleaseUnavailable"] = "Не удалось проверить обновления для Lumia. Повторите попытку позже или откройте релизы на GitHub.",
            ["DownloadRelease"] = "Скачать для Lumia",
            ["ReleaseHistory"] = "Релизы на GitHub",
            ["SearchHint"] = "Поиск в загруженных",
            ["SearchCount"] = "Найдено {0} из {1} загруженных",
            ["SearchNone"] = "Среди загруженных писем совпадений нет",
            ["SearchHelp"] = "Ищите по имени, адресу, теме или тексту предпросмотра.",
            ["UnreadOnly"] = "Непрочитанные",
            ["CloseSearch"] = "Закрыть поиск",
            ["FromLabel"] = "От",
            ["ReaderDetails"] = "Сведения о письме",
            ["ReaderWhen"] = "Дата",
            ["DiscardDraft"] = "Удалить черновик",
            ["DiscardPrompt"] = "Удалить этот черновик с устройства и закрыть редактор? Исходные файлы и письма в Gmail сохранятся.",
            ["DiscardFailed"] = "Не удалось удалить черновик. Письмо по-прежнему открыто.",
            ["DraftSavedLocal"] = "Черновик сохранён на устройстве",
            ["DraftRestoredLocal"] = "Черновик восстановлен",
            ["DraftEditing"] = "Есть несохранённые изменения",
            ["ComposeFiles"] = "Вложения · {0} из {1} · {2:0.##} МБ из 10 МБ",
            ["DeliveryTools"] = "Состояние доставки и тесты",
            ["DeliveryHide"] = "Скрыть сведения о доставке",
            ["AlertSettings"] = "Уведомления и конфиденциальность",
            ["AccountPickerHint"] = "Выберите почтовый ящик для переключения.",
            ["ReaderProgress"] = "{0:0}% · {1} из {2} КиБ",
            ["MailboxLoadMore"] = "Загрузить ещё письма",
            ["ReaderReadableView"] = "Режим чтения",
            ["ReaderOriginalView"] = "Исходный вид",
            ["ReaderBackToTop"] = "В начало списка",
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
            ["ReaderNoReadableText"] = "Нет текста письма.",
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
            ["Account"] = "Аккаунт",
            ["AccountCurrent"] = "Текущий аккаунт",
            ["AddAccount"] = "Добавить аккаунт",
            ["SignOutConfirmTitle"] = "Выйти из аккаунта?",
            ["SignOutConfirmMessage"] = "Выйти из аккаунта {0} на этом устройстве?",
            ["SignOutFallbackConfirmMessage"] = "Выйти из аккаунта {0}? Другой сохранённый аккаунт станет активным, если он доступен.",
            ["SignInButton"] = "Войти",
            ["Settings"] = "Параметры",
            ["Inbox"] = "Входящие",
            ["Sent"] = "Отправленные",
            ["Drafts"] = "Черновики",
            ["NewMailNotice"] = "Получено новое письмо",
            ["Spam"] = "Спам",
            ["MarkSpam"] = "В спам",
            ["Reply"] = "Ответить",
            ["SpamFailed"] = "Не удалось переместить письмо в спам. Повторите попытку.",
            ["Trash"] = "Корзина",
            ["Primary"] = "Основные",
            ["Social"] = "Соцсети",
            ["Promotions"] = "Акции",
            ["Updates"] = "Обновления",
            ["Forums"] = "Форумы",
            ["SignInToGmail"] = "Войдите в Gmail",
            ["SignInPrompt"] = "Используйте команду «Войти» ниже, чтобы подключить аккаунт Gmail.",
            ["CredentialStoreUnavailable"] = "Windows не смогла прочитать сохранённые аккаунты Gmail. Нажмите «Обновить», чтобы повторить.",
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
            ["NoReadableText"] = "Нет текста письма.",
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
            ["SendingOutcomeUnknown"] = "Письмо могло быть отправлено. Проверьте папку «Отправленные» перед повторной попыткой.",
            ["Attach"] = "Прикрепить",
            ["Attachments"] = "Вложения",
            ["RemoveAttachment"] = "Удалить вложение",
            ["AttachmentLimit"] = "Можно прикрепить не более 5 файлов.",
            ["AttachmentTooLarge"] = "Общий размер вложений не должен превышать 10 МБ.",
            ["AttachmentReadFailed"] = "Не удалось прочитать вложение.",
            ["AttachmentsDraftNote"] = "Вложения не сохраняются в черновиках.",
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
            ["ImapUnreachable"] = "Не удалось подключиться к imap.gmail.com через порт 993. Смените сеть и нажмите «Обновить».",
            ["SavedMail"] = "Нет связи · Сохранено {0:g}",
            ["MailTimedOut"] = "Gmail не ответил вовремя. Проверьте подключение.",
            ["MessageMoved"] = "Письмо перемещено или удалено. Обновите почту.",
            ["SettingsTitle"] = "Параметры",
            ["SettingsSubtitle"] = "Настройте Gmail Mobile",
            ["LanguageTitle"] = "Язык",
            ["LanguageDescription"] = "Выберите язык интерфейса. Содержимое писем не переводится.",
            ["MailUpdatesTitle"] = "Обновления почты",
            ["MailUpdatesDescription"] = "Настройте проверку всех аккаунтов.",
            ["MailUpdatesBackgroundTitle"] = "Фоновые проверки",
            ["MailUpdatesBackgroundDescription"] = "По расписанию и при восстановлении сети, даже если приложение закрыто.",
            ["MailUpdatesLiveTitle"] = "Живое подключение",
            ["MailUpdatesLiveDescription"] = "При поддержке устройства письма приходят сразу. Иначе открытое приложение проверяет почту каждые 30 секунд.",
            ["MailUpdatesIntervalTitle"] = "Проверять каждые",
            ["MailUpdatesIntervalDescription"] = "Резервный интервал фоновой проверки.",
            ["MailUpdatesInterval15"] = "15 минут",
            ["MailUpdatesInterval30"] = "30 минут",
            ["MailUpdatesInterval60"] = "1 час",
            ["MailUpdatesNotificationsTitle"] = "Уведомления",
            ["MailUpdatesNotificationsDescription"] = "Показывать уведомление о новом письме.",
            ["MailUpdatesForegroundTitle"] = "В открытом приложении",
            ["MailUpdatesForegroundDescription"] = "Показывать уведомления и во время работы с почтой.",
            ["MailUpdatesDetailsTitle"] = "Показывать отправителя и тему",
            ["MailUpdatesDetailsDescription"] = "Используется в уведомлениях и на плитке.",
            ["MailUpdatesTimingNote"] = "Для экономии заряда Windows может отложить проверку. Для мгновенной доставки используется отдельное соединение.",
            ["DeliveryCheck"] = "Проверить доставку почты",
            ["RepairSync"] = "Сбросить синхронизацию текущего аккаунта",
            ["RepairExplanation"] = "Данные синхронизации повреждены. После сброса при следующей проверке уведомления об уже полученных письмах не поступят. Письма останутся в Gmail.",
            ["SyncReadFailed"] = "Не удалось прочитать данные синхронизации. Повторим при следующей проверке.",
            ["DeliverySlot"] = "Аккаунт {0}",
            ["DeliveryNote"] = "Время указано в UTC. * — текущий аккаунт. Submitted означает, что запрос передан Windows. Проверьте центр уведомлений.",
            ["SocketNever"] = "Ещё не было",
            ["LastMailToast"] = "Последнее уведомление о письме передано Windows {0:g}",
            ["SocketHandoffStatus"] = "Статус последней передачи",
            ["SocketLiveState"] = "Соединение с почтой",
            ["LastSocketTransfer"] = "Последняя передача соединения Windows {0:g}",
            ["SocketWakeStatus"] = "Последняя задача сокета",
            ["LastSocketActivity"] = "Последняя сетевая активация Windows {0:g}",
            ["LastTimerCheck"] = "Последняя успешная фоновая проверка {0:g}",
            ["LastRecoveryCheck"] = "Последняя успешная проверка после восстановления сети {0}",
            ["DelayedTest"] = "Проверить уведомление через 30 секунд",
            ["DelayedTestSent"] = "Закройте приложение. Через 30 секунд Windows отправит тестовое уведомление. Это проверяет только доставку уведомлений.",
            ["TimerIncomplete"] = "Проверка началась в {0:g}. Успешная синхронизация пока не зарегистрирована.",
            ["TimerOff"] = "Периодические проверки отключены.",
            ["TimerDenied"] = "Windows запрещает фоновые проверки. Разрешите Gmail Mobile работу в фоне в параметрах батареи.",
            ["BackgroundAccess"] = "Фоновый доступ Windows",
            ["TimerRegistered"] = "Фоновые проверки каждые {0} мин. Windows может отложить проверку.",
            ["TimerMissing"] = "Фоновые проверки не зарегистрированы. Проверьте вход и разрешения на работу в фоне.",
            ["BrokerAwakeOnly"] = "Почта может поступать, пока телефон активен. Это соединение не может вывести телефон из спящего режима.",
            ["MailUpdatesBrokerAvailable"] = "Пробуждение по сокету доступно; периодические фоновые проверки остаются резервными.",
            ["MailUpdatesBrokerFallback"] = "Пробуждение по сокету недоступно; используйте периодические фоновые проверки как резервные.",
            ["MailUpdatesTestButton"] = "Проверить уведомление",
            ["MailUpdatesTestDescription"] = "Показывает локальное тестовое уведомление. Оно не создаёт письмо и не меняет непрочитанные письма.",
            ["MailUpdatesTestSent"] = "Тестовое уведомление отправлено. Проверьте центр уведомлений, если всплывающее окно не появилось.",
            ["ToastBlockedApp"] = "Уведомления Gmail Mobile отключены. Включите их в параметрах Windows → Система → Уведомления.",
            ["ToastBlockedUser"] = "Уведомления Windows отключены для этого пользователя. Включите их в параметрах Windows → Система → Уведомления.",
            ["ToastBlockedPolicy"] = "Политика Windows блокирует уведомления. Обратитесь к администратору этой системы Windows.",
            ["ToastBlockedManifest"] = "Windows сообщает, что установленный пакет не поддерживает уведомления. Пересоберите и разверните Gmail Mobile: в исходном манифесте уведомления включены.",
            ["MailUpdatesTestDisabled"] = "Windows блокирует уведомления для Gmail Mobile.",
            ["MailUpdatesTestError"] = "Не удалось показать тестовое уведомление. Проверьте параметры уведомлений и повторите попытку.",
            ["AppearanceTitle"] = "Оформление",
            ["AppearanceDescription"] = "Автоматически использует светлую или тёмную тему телефона и цвет акцента. Поддерживается режим высокой контрастности.",
            ["StorageTitle"] = "Хранилище",
            ["StorageDescription"] = "Предпросмотр и открытые оригиналы писем хранятся только на этом телефоне, чтобы ускорить запуск и чтение без подключения к сети.",
            ["StorageDownloadedMessagesLabel"] = "Загруженные письма",
            ["StorageDownloadedMessagesNote"] = "Размер хранилища загруженных писем, а не всего приложения.",
            ["StorageCalculating"] = "Подсчёт…",
            ["StorageUnavailable"] = "Недоступно",
            ["StorageKiB"] = "КиБ",
            ["StorageMiB"] = "МиБ",
            ["StorageClearButton"] = "Очистить кэш писем",
            ["StorageClearing"] = "Очистка…",
            ["StorageClearDescription"] = "Удаляется только локальный кэш предпросмотра и открытых писем. Письма на сервере Gmail, аккаунты, учётные данные и настройки не удаляются. Кэш может снова заполниться при обычной работе.",
            ["StorageClearConfirmTitle"] = "Очистить кэш писем?",
            ["StorageClearConfirmMessage"] = "Будут удалены только локальный кэш предпросмотра и открытых писем. Письма на сервере Gmail, аккаунты, учётные данные и настройки не удаляются. Кэш может снова заполниться при обычной работе.",
            ["StorageClearConfirmAction"] = "Очистить кэш",
            ["StorageClearSuccess"] = "Локальный кэш писем очищен.",
            ["StorageClearError"] = "Не удалось полностью очистить кэш писем. Часть загруженных данных могла остаться. Попробуйте снова.",
            ["StorageClearConfirmFailed"] = "Не удалось открыть окно подтверждения. Попробуйте снова.",
            ["NotificationNewMessageTitle"] = "Новое письмо",
            ["NotificationNewMessageBody"] = "{0}: {1}",
            ["NotificationPrivateMessageBody"] = "Новое письмо во входящих.",
            ["NotificationMultipleTitle"] = "{0} новых писем",
            ["NotificationTapToOpenInbox"] = "Нажмите, чтобы открыть входящие.",
            ["NotificationAccessibilityUnread"] = "Непрочитанных писем: {0}",
            ["TileUnreadLine"] = "Непрочитанных: {0}",
            ["TileNoUnread"] = "Нет непрочитанных писем",
            ["ToastActivationInvalid"] = "Ссылка из уведомления больше не работает. Открываю входящие.",
            ["ToastActivationAccountUnavailable"] = "Этот аккаунт больше не доступен. Открываю входящие.",
            ["ToastActivationMessageUnavailable"] = "Это письмо больше не доступно. Открываю входящие.",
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

        public string SearchMail => T(nameof(SearchMail));
        public string AppUpdates => T(nameof(AppUpdates));
        public string InstalledVersion => T(nameof(InstalledVersion));
        public string CheckRelease => T(nameof(CheckRelease));
        public string CheckingRelease => T(nameof(CheckingRelease));
        public string ReleaseCurrent => T(nameof(ReleaseCurrent));
        public string ReleaseAvailable => T(nameof(ReleaseAvailable));
        public string ReleaseUnavailable => T(nameof(ReleaseUnavailable));
        public string DownloadRelease => T(nameof(DownloadRelease));
        public string ReleaseHistory => T(nameof(ReleaseHistory));
        public string SearchHint => T(nameof(SearchHint));
        public string SearchCount => T(nameof(SearchCount));
        public string SearchNone => T(nameof(SearchNone));
        public string SearchHelp => T(nameof(SearchHelp));
        public string UnreadOnly => T(nameof(UnreadOnly));
        public string CloseSearch => T(nameof(CloseSearch));
        public string FromLabel => T(nameof(FromLabel));
        public string ReaderDetails => T(nameof(ReaderDetails));
        public string ReaderWhen => T(nameof(ReaderWhen));
        public string DiscardDraft => T(nameof(DiscardDraft));
        public string DiscardPrompt => T(nameof(DiscardPrompt));
        public string DiscardFailed => T(nameof(DiscardFailed));
        public string DraftSavedLocal => T(nameof(DraftSavedLocal));
        public string DraftRestoredLocal => T(nameof(DraftRestoredLocal));
        public string DraftEditing => T(nameof(DraftEditing));
        public string ComposeFiles => T(nameof(ComposeFiles));
        public string DeliveryTools => T(nameof(DeliveryTools));
        public string DeliveryHide => T(nameof(DeliveryHide));
        public string AlertSettings => T(nameof(AlertSettings));
        public string AccountPickerHint => T(nameof(AccountPickerHint));
        public string ReaderProgress => T(nameof(ReaderProgress));
        public string AppSubtitle => T("AppSubtitle");
        public string Back => T("Back");
        public string MailboxLoadMore => T(nameof(MailboxLoadMore));
        public string Refresh => T("Refresh");
        public string Compose => T("Compose");
        public string SignIn => T("SignIn");
        public string SignOutConfirmTitle => T(nameof(SignOutConfirmTitle));
        public string SignOutConfirmMessage => T(nameof(SignOutConfirmMessage));
        public string SignOutFallbackConfirmMessage => T(nameof(SignOutFallbackConfirmMessage));
        public string SignOut => T("SignOut");
        public string Account => T("Account");
        public string AccountCurrent => T("AccountCurrent");
        public string AddAccount => T(nameof(AddAccount));
        public string SignInButton => T("SignInButton");
        public string Settings => T("Settings");
        public string Inbox => T("Inbox");
        public string Sent => T("Sent");
        public string Drafts => T("Drafts");
        public string NewMailNotice => T("NewMailNotice");
        public string Spam => T("Spam");
        public string MarkSpam => T("MarkSpam");
        public string Reply => T("Reply");
        public string SpamFailed => T("SpamFailed");
        public string Trash => T("Trash");
        public string Primary => T("Primary");
        public string Social => T("Social");
        public string Promotions => T("Promotions");
        public string Updates => T("Updates");
        public string Forums => T("Forums");
        public string SignInToGmail => T("SignInToGmail");
        public string SignInPrompt => T("SignInPrompt");
        public string CredentialStoreUnavailable => T(nameof(CredentialStoreUnavailable));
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
        public string SendingOutcomeUnknown => T("SendingOutcomeUnknown");
        public string Attach => T("Attach");
        public string Attachments => T("Attachments");
        public string RemoveAttachment => T("RemoveAttachment");
        public string AttachmentLimit => T("AttachmentLimit");
        public string AttachmentTooLarge => T("AttachmentTooLarge");
        public string AttachmentReadFailed => T("AttachmentReadFailed");
        public string AttachmentsDraftNote => T("AttachmentsDraftNote");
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
        public string ImapUnreachable => T(nameof(ImapUnreachable));
        public string SavedMail => T(nameof(SavedMail));
        public string MailTimedOut => T("MailTimedOut");
        public string MessageMoved => T("MessageMoved");
        public string SettingsTitle => T("SettingsTitle");
        public string SettingsSubtitle => T("SettingsSubtitle");
        public string LanguageTitle => T("LanguageTitle");
        public string LanguageDescription => T("LanguageDescription");
        public string MailUpdatesTitle => T("MailUpdatesTitle");
        public string MailUpdatesDescription => T("MailUpdatesDescription");
        public string MailUpdatesBackgroundTitle => T("MailUpdatesBackgroundTitle");
        public string MailUpdatesBackgroundDescription => T("MailUpdatesBackgroundDescription");
        public string MailUpdatesLiveTitle => T("MailUpdatesLiveTitle");
        public string MailUpdatesLiveDescription => T("MailUpdatesLiveDescription");
        public string MailUpdatesIntervalTitle => T("MailUpdatesIntervalTitle");
        public string MailUpdatesIntervalDescription => T("MailUpdatesIntervalDescription");
        public string MailUpdatesInterval15 => T("MailUpdatesInterval15");
        public string MailUpdatesInterval30 => T("MailUpdatesInterval30");
        public string MailUpdatesInterval60 => T("MailUpdatesInterval60");
        public string MailUpdatesNotificationsTitle => T("MailUpdatesNotificationsTitle");
        public string MailUpdatesNotificationsDescription => T("MailUpdatesNotificationsDescription");
        public string MailUpdatesForegroundTitle => T("MailUpdatesForegroundTitle");
        public string MailUpdatesForegroundDescription => T("MailUpdatesForegroundDescription");
        public string MailUpdatesDetailsTitle => T("MailUpdatesDetailsTitle");
        public string MailUpdatesDetailsDescription => T("MailUpdatesDetailsDescription");
        public string MailUpdatesTimingNote => T("MailUpdatesTimingNote");
        public string DeliveryCheck => T(nameof(DeliveryCheck));
        public string RepairSync => T(nameof(RepairSync));
        public string RepairExplanation => T(nameof(RepairExplanation));
        public string SyncReadFailed => T(nameof(SyncReadFailed));
        public string DeliverySlot => T(nameof(DeliverySlot));
        public string DeliveryNote => T(nameof(DeliveryNote));
        public string LastMailToast => T(nameof(LastMailToast));
        public string SocketNever => T(nameof(SocketNever));
        public string SocketHandoffStatus => T(nameof(SocketHandoffStatus));
        public string SocketLiveState => T(nameof(SocketLiveState));
        public string LastSocketTransfer => T(nameof(LastSocketTransfer));
        public string SocketWakeStatus => T(nameof(SocketWakeStatus));
        public string LastSocketActivity => T(nameof(LastSocketActivity));
        public string LastTimerCheck => T(nameof(LastTimerCheck));
        public string LastRecoveryCheck => T(nameof(LastRecoveryCheck));
        public string DelayedTest => T(nameof(DelayedTest));
        public string DelayedTestSent => T(nameof(DelayedTestSent));
        public string TimerIncomplete => T(nameof(TimerIncomplete));
        public string TimerOff => T(nameof(TimerOff));
        public string TimerDenied => T(nameof(TimerDenied));
        public string BackgroundAccess => T(nameof(BackgroundAccess));
        public string TimerRegistered => T(nameof(TimerRegistered));
        public string TimerMissing => T(nameof(TimerMissing));
        public string BrokerAwakeOnly => T(nameof(BrokerAwakeOnly));
        public string MailUpdatesBrokerAvailable => T(nameof(MailUpdatesBrokerAvailable));
        public string MailUpdatesBrokerFallback => T(nameof(MailUpdatesBrokerFallback));
        public string MailUpdatesTestButton => T(nameof(MailUpdatesTestButton));
        public string MailUpdatesTestDescription => T(nameof(MailUpdatesTestDescription));
        public string MailUpdatesTestSent => T(nameof(MailUpdatesTestSent));
        public string ToastBlockedApp => T(nameof(ToastBlockedApp));
        public string ToastBlockedUser => T(nameof(ToastBlockedUser));
        public string ToastBlockedPolicy => T(nameof(ToastBlockedPolicy));
        public string ToastBlockedManifest => T(nameof(ToastBlockedManifest));
        public string MailUpdatesTestDisabled => T(nameof(MailUpdatesTestDisabled));
        public string MailUpdatesTestError => T(nameof(MailUpdatesTestError));
        public string AppearanceTitle => T("AppearanceTitle");
        public string AppearanceDescription => T("AppearanceDescription");
        public string StorageTitle => T("StorageTitle");
        public string StorageDescription => T("StorageDescription");
        public string StorageDownloadedMessagesLabel => T("StorageDownloadedMessagesLabel");
        public string StorageDownloadedMessagesNote => T("StorageDownloadedMessagesNote");
        public string StorageCalculating => T("StorageCalculating");
        public string StorageUnavailable => T("StorageUnavailable");
        public string StorageKiB => T("StorageKiB");
        public string StorageMiB => T("StorageMiB");
        public string StorageClearButton => T("StorageClearButton");
        public string StorageClearing => T("StorageClearing");
        public string StorageClearDescription => T("StorageClearDescription");
        public string StorageClearConfirmTitle => T("StorageClearConfirmTitle");
        public string StorageClearConfirmMessage => T("StorageClearConfirmMessage");
        public string StorageClearConfirmAction => T("StorageClearConfirmAction");
        public string StorageClearSuccess => T("StorageClearSuccess");
        public string StorageClearError => T("StorageClearError");
        public string StorageClearConfirmFailed => T("StorageClearConfirmFailed");
        public string NotificationNewMessageTitle => T(nameof(NotificationNewMessageTitle));
        public string NotificationNewMessageBody => T(nameof(NotificationNewMessageBody));
        public string NotificationPrivateMessageBody => T(nameof(NotificationPrivateMessageBody));
        public string NotificationMultipleTitle => T(nameof(NotificationMultipleTitle));
        public string NotificationTapToOpenInbox => T(nameof(NotificationTapToOpenInbox));
        public string NotificationAccessibilityUnread => T(nameof(NotificationAccessibilityUnread));
        public string TileUnreadLine => T(nameof(TileUnreadLine));
        public string TileNoUnread => T(nameof(TileNoUnread));
        public string ToastActivationInvalid => T(nameof(ToastActivationInvalid));
        public string ToastActivationAccountUnavailable => T(nameof(ToastActivationAccountUnavailable));
        public string ToastActivationMessageUnavailable => T(nameof(ToastActivationMessageUnavailable));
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
                case "SPAM": return Spam;
                default: return folder ?? string.Empty;
            }
        }

        public string ReaderReadableView => T(nameof(ReaderReadableView));
        public string ReaderOriginalView => T(nameof(ReaderOriginalView));
        public string ReaderBackToTop => T(nameof(ReaderBackToTop));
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

        internal static bool IsPreviewPlaceholder(string text) => string.IsNullOrWhiteSpace(text) ||
            text == EnglishStrings["NoPreview"] || text == RussianStrings["NoPreview"];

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
            Raise(nameof(ReaderOriginalView));
            Raise(nameof(ReaderBackToTop));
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
            Raise(nameof(SearchMail));
            Raise(nameof(AppUpdates));
            Raise(nameof(InstalledVersion));
            Raise(nameof(CheckRelease));
            Raise(nameof(CheckingRelease));
            Raise(nameof(ReleaseCurrent));
            Raise(nameof(ReleaseAvailable));
            Raise(nameof(ReleaseUnavailable));
            Raise(nameof(DownloadRelease));
            Raise(nameof(ReleaseHistory));
            Raise(nameof(SearchHint));
            Raise(nameof(SearchCount));
            Raise(nameof(SearchNone));
            Raise(nameof(SearchHelp));
            Raise(nameof(UnreadOnly));
            Raise(nameof(CloseSearch));
            Raise(nameof(FromLabel));
            Raise(nameof(ReaderDetails));
            Raise(nameof(ReaderWhen));
            Raise(nameof(DiscardDraft));
            Raise(nameof(DiscardPrompt));
            Raise(nameof(DiscardFailed));
            Raise(nameof(DraftSavedLocal));
            Raise(nameof(DraftRestoredLocal));
            Raise(nameof(DraftEditing));
            Raise(nameof(ComposeFiles));
            Raise(nameof(DeliveryTools));
            Raise(nameof(DeliveryHide));
            Raise(nameof(AlertSettings));
            Raise(nameof(AccountPickerHint));
            Raise(nameof(ReaderProgress));
            Raise(nameof(AppSubtitle));
            Raise(nameof(Back));
            Raise(nameof(MailboxLoadMore));
            Raise(nameof(Refresh));
            Raise(nameof(Compose));
            Raise(nameof(SignIn));
            Raise(nameof(SignOut));
            Raise(nameof(Account));
            Raise(nameof(AccountCurrent));
            Raise(nameof(AddAccount));
            Raise(nameof(SignOutConfirmTitle));
            Raise(nameof(SignOutConfirmMessage));
            Raise(nameof(SignOutFallbackConfirmMessage));
            Raise(nameof(SignInButton));
            Raise(nameof(Settings));
            Raise(nameof(Inbox));
            Raise(nameof(Sent));
            Raise(nameof(Drafts));
            Raise(nameof(NewMailNotice));
            Raise(nameof(Spam));
            Raise(nameof(MarkSpam));
            Raise(nameof(Reply));
            Raise(nameof(SpamFailed));
            Raise(nameof(Trash));
            Raise(nameof(Primary));
            Raise(nameof(Social));
            Raise(nameof(Promotions));
            Raise(nameof(Updates));
            Raise(nameof(Forums));
            Raise(nameof(SignInToGmail));
            Raise(nameof(SignInPrompt));
            Raise(nameof(CredentialStoreUnavailable));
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
            Raise(nameof(SendingOutcomeUnknown));
            Raise(nameof(Attach));
            Raise(nameof(Attachments));
            Raise(nameof(RemoveAttachment));
            Raise(nameof(AttachmentLimit));
            Raise(nameof(AttachmentTooLarge));
            Raise(nameof(AttachmentReadFailed));
            Raise(nameof(AttachmentsDraftNote));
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
            Raise(nameof(ImapUnreachable));
            Raise(nameof(SavedMail));
            Raise(nameof(MailTimedOut));
            Raise(nameof(MessageMoved));
            Raise(nameof(SettingsTitle));
            Raise(nameof(SettingsSubtitle));
            Raise(nameof(LanguageTitle));
            Raise(nameof(LanguageDescription));
            Raise(nameof(DeliveryCheck));
            Raise(nameof(RepairSync));
            Raise(nameof(RepairExplanation));
            Raise(nameof(SyncReadFailed));
            Raise(nameof(DeliverySlot));
            Raise(nameof(DeliveryNote));
            Raise(nameof(MailUpdatesTitle));
            Raise(nameof(MailUpdatesDescription));
            Raise(nameof(MailUpdatesBackgroundTitle));
            Raise(nameof(MailUpdatesBackgroundDescription));
            Raise(nameof(MailUpdatesLiveTitle));
            Raise(nameof(MailUpdatesLiveDescription));
            Raise(nameof(MailUpdatesIntervalTitle));
            Raise(nameof(MailUpdatesIntervalDescription));
            Raise(nameof(MailUpdatesInterval15));
            Raise(nameof(MailUpdatesInterval30));
            Raise(nameof(MailUpdatesInterval60));
            Raise(nameof(MailUpdatesNotificationsTitle));
            Raise(nameof(MailUpdatesNotificationsDescription));
            Raise(nameof(MailUpdatesForegroundTitle));
            Raise(nameof(MailUpdatesForegroundDescription));
            Raise(nameof(MailUpdatesDetailsTitle));
            Raise(nameof(MailUpdatesDetailsDescription));
            Raise(nameof(MailUpdatesTimingNote));
            Raise(nameof(DelayedTest));
            Raise(nameof(DelayedTestSent));
            Raise(nameof(TimerIncomplete));
            Raise(nameof(LastRecoveryCheck));
            Raise(nameof(MailUpdatesBrokerAvailable));
            Raise(nameof(MailUpdatesBrokerFallback));
            Raise(nameof(MailUpdatesTestButton));
            Raise(nameof(MailUpdatesTestDescription));
            Raise(nameof(MailUpdatesTestSent));
            Raise(nameof(ToastBlockedApp));
            Raise(nameof(ToastBlockedUser));
            Raise(nameof(ToastBlockedPolicy));
            Raise(nameof(ToastBlockedManifest));
            Raise(nameof(MailUpdatesTestDisabled));
            Raise(nameof(MailUpdatesTestError));
            Raise(nameof(AppearanceTitle));
            Raise(nameof(AppearanceDescription));
            Raise(nameof(StorageTitle));
            Raise(nameof(StorageDescription));
            Raise(nameof(StorageDownloadedMessagesLabel));
            Raise(nameof(StorageDownloadedMessagesNote));
            Raise(nameof(StorageCalculating));
            Raise(nameof(StorageUnavailable));
            Raise(nameof(StorageKiB));
            Raise(nameof(StorageMiB));
            Raise(nameof(StorageClearButton));
            Raise(nameof(StorageClearing));
            Raise(nameof(StorageClearDescription));
            Raise(nameof(StorageClearConfirmTitle));
            Raise(nameof(StorageClearConfirmMessage));
            Raise(nameof(StorageClearConfirmAction));
            Raise(nameof(StorageClearSuccess));
            Raise(nameof(StorageClearError));
            Raise(nameof(StorageClearConfirmFailed));
            Raise(nameof(NotificationNewMessageTitle));
            Raise(nameof(NotificationNewMessageBody));
            Raise(nameof(NotificationPrivateMessageBody));
            Raise(nameof(NotificationMultipleTitle));
            Raise(nameof(NotificationTapToOpenInbox));
            Raise(nameof(NotificationAccessibilityUnread));
            Raise(nameof(TileUnreadLine));
            Raise(nameof(TileNoUnread));
            Raise(nameof(ToastActivationInvalid));
            Raise(nameof(ToastActivationAccountUnavailable));
            Raise(nameof(ToastActivationMessageUnavailable));
            Raise(nameof(English));
            Raise(nameof(Russian));
        }

        private void Raise(string propertyName) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
