# Gmail Mobile for Lumia

A lightweight UWP email client for Windows 10 Mobile that talks to Gmail directly over [IMAP and SMTP](https://developers.google.com/workspace/gmail/imap/imap-smtp). No Google Cloud project, script or hosted service is involved.

**Build status** — source checks are complete. The Windows ARM build and live Gmail access on a Lumia are still pending.

## Sign in on the phone

1. Enable [2-Step Verification](https://myaccount.google.com/security) on your Google account.
2. Create an app password at [Google App Passwords](https://myaccount.google.com/apppasswords). The sign-in dialog links to the same page. Never enter your normal Google password here.
3. In the app tap **Sign In**, enter your Gmail address and the 16-character app password. Spaces between groups are accepted. The credential is stored only in Windows PasswordVault; **Sign Out** removes it.

Google blocks app passwords for some managed, Advanced Protection or security-key-only accounts, and changing your Google password revokes existing app passwords. See [Google's app password guidance](https://support.google.com/accounts/answer/185833).

## What the app handles

- The latest 25 messages per folder with 8 KiB previews. Opening a message shows text as soon as it arrives and pages the full decoded message; there is no fixed 4 MiB truncation, only a 64 MiB safety limit.
- Inbox, Sent, Drafts and Trash, plus the Gmail split inbox: Primary, Social, Promotions, Updates and Forums tabs backed by real Gmail category search.
- Plain-text reading and sending, reliable HTML-to-text conversion and Move to Trash. Plain/HTML alternatives are not shown twice.
- Attachments can be opened with an installed app or saved. The complete original message can also be exported.
- Opening a message asks Gmail to mark it as read; a network failure does not block reading.
- An English or Russian interface, switched in Settings without a restart. Message content is never translated.
- Colors follow the phone's Light or Dark theme and accent color automatically; High Contrast is supported.
- Account-specific local compose drafts, saved on Back and suspension. They stay in the app and are separate from Gmail's Drafts folder.
- Refresh only on demand or when data is stale — no background polling, no idle data use.

## Project structure

The entry point is [App.xaml.cs](src/UwpApp/App.xaml.cs); the [UWP project file](src/UwpApp/GmailMobile.csproj) lists everything that ships. Release builds use the .NET Native toolchain for low memory use.

| Location | Responsibility |
| --- | --- |
| [Views](src/UwpApp/Views/) | Mailbox, message detail, compose, settings and sign-in dialog |
| [Themes/AppResources.xaml](src/UwpApp/Themes/AppResources.xaml) | Light, Dark and High Contrast brushes, typography and control styles |
| [ViewModels](src/UwpApp/ViewModels/) | Page state, commands, category switching, refresh policy and errors |
| [Localization/AppStrings.cs](src/UwpApp/Localization/AppStrings.cs) | English and Russian strings, saved language, change notifications |
| [Models](src/UwpApp/Models/) | Message data, split-inbox tabs, localized folders |
| [Services/AuthService.cs](src/UwpApp/Services/AuthService.cs) | Sign-in dialog, IMAP credential check, Windows PasswordVault |
| [Services/EmailService.cs](src/UwpApp/Services/EmailService.cs) | Mail operations called by the view models |
| [Services/GmailImap.cs](src/UwpApp/Services/GmailImap.cs) | Folders, category search, message retrieval, Move to Trash |
| [Services/GmailSmtp.cs](src/UwpApp/Services/GmailSmtp.cs) | Outgoing message formatting and delivery |
| [Services/MailConnection.cs](src/UwpApp/Services/MailConnection.cs) | Shared TLS socket, timeouts, byte-level reads |
| [Services/MailMime.cs](src/UwpApp/Services/MailMime.cs) | MIME headers, multipart bodies, HTML-to-text conversion |
| [Helpers](src/UwpApp/Helpers/) | RelayCommand and value converters |
| [Package.appxmanifest](src/UwpApp/Package.appxmanifest), [Assets](src/UwpApp/Assets/) | Device requirements, network capability, package images |

### Legacy components

The [native core](src/core/) and OAuth sample remain for reference only; the app builds without them. The [test project](tests/GmailMobile.Tests/) covers the earlier helper parsers, not the current mail transport.

## Building the package

Build on Windows with the UWP workload (SDK 10.0.19041.0; VS 2017 needs SDK 17763 instead). From a Developer Command Prompt:

```bat
cd src\UwpApp
msbuild GmailMobile.csproj /t:Restore /p:Configuration=Release /p:Platform=ARM
msbuild GmailMobile.csproj /p:Configuration=Release /p:Platform=ARM
```

Then create a signed ARM sideload package in Visual Studio and install it with its dependencies on the phone. The phone needs Windows 10 Mobile build 15063 or newer.

## Troubleshooting

- Sign-in rejected: create a fresh app password and check organizational IMAP restrictions.
- Connection fails: check the clock, network and access to imap.gmail.com:993 and smtp.gmail.com:465.
- Sending times out: check Sent before retrying to avoid duplicate delivery.
- A folder is missing: enable "Show in IMAP" for it in Gmail settings.
- Large message stops loading: use Retry, or Save original and inspect it in another reader.

## Reading large messages

The reader downloads 64 KiB chunks and shows decoded text as it arrives, in pages of 16,000 characters. Attachments are decoded to temporary files. Leaving the reader cancels loading and removes its working files; stale temporary files are cleaned at the next launch. Network speed and available storage still constrain very large messages.

## Credits

Made with support from GPT-OSS-20B, Mistral Large 4, DeepSeek 4.1 Flash and Kimi k3.1 pro, and polished with GPT 6.3 Astra.
