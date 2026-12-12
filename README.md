# Gmail Mobile for Lumia

This UWP app connects directly to Gmail using [IMAP and SMTP over TLS](https://developers.google.com/workspace/gmail/imap/imap-smtp). Once installed, the app runs entirely on the phone. Setup does not require Google Cloud, a Python script, a PC callback or a hosted service.

**Build status** — Source checks are complete. The Windows ARM build and live Gmail access on a Lumia are still pending. See [verification status](PROGRESS.md) and [remaining tasks](TASK.md).

## Sign in on the phone

1. Enable [2-Step Verification](https://myaccount.google.com/security) on your Google account.
2. Open [Google App Passwords](https://myaccount.google.com/apppasswords) in a supported browser. Create a password named Gmail Mobile. The sign-in dialog links to the same page.
3. In Gmail Mobile, tap **Sign In**. Enter your full Gmail address and the 16-character app password. Spaces between groups are accepted. Never type your usual Google password into this app.
4. After Gmail accepts the IMAP login, the app saves the credential in Windows PasswordVault. **Sign Out** removes the saved credential. Revoke the app password in your Google account if the phone is lost or you stop using the app.

Google may block app passwords for managed accounts, Advanced Protection or security-key-only verification. Changing your Google password also revokes existing app passwords. See [Google’s app password guidance](https://support.google.com/accounts/answer/185833). If the Lumia browser cannot open Google's account page, create the password once in a supported browser on another trusted phone. No browser is involved in ongoing mail access.

## What the app handles

- The latest 25 messages per folder, with 32 KiB previews and a 4 MiB download limit per opened message. Larger messages can appear incomplete.
- Inbox, Sent, Drafts and Trash. The app uses Gmail’s [special folder attributes](https://developers.google.com/workspace/gmail/imap/imap-extensions) to resolve localized names.
- Plain-text reading and sending, basic HTML-to-text conversion and Move to Trash. Attachments are skipped.
- An account-specific local compose draft saved on suspension. Local drafts remain in the app folder after sign-out and are separate from Gmail's Drafts folder.

## Project structure

The application entry point is [App.xaml.cs](src/UwpApp/App.xaml.cs). The [UWP project file](src/UwpApp/GmailMobile.csproj) lists the sources and assets that ship in the package.

| Location | Responsibility |
| --- | --- |
| [Views](src/UwpApp/Views/) | XAML and code-behind for the mailbox, message detail and compose pages |
| [ViewModels](src/UwpApp/ViewModels/) | Page state, refresh scheduling, commands and error messages |
| [Models/Email.cs](src/UwpApp/Models/Email.cs) | Message identity, headers, body, preview and flags |
| [Services/AuthService.cs](src/UwpApp/Services/AuthService.cs) | Sign-in dialog, IMAP credential validation and Windows PasswordVault |
| [Services/EmailService.cs](src/UwpApp/Services/EmailService.cs) | Mail operations called by the view models |
| [Services/GmailImap.cs](src/UwpApp/Services/GmailImap.cs) | Folder discovery, message retrieval and Move to Trash |
| [Services/GmailSmtp.cs](src/UwpApp/Services/GmailSmtp.cs) | Outgoing message formatting and delivery |
| [Services/MailConnection.cs](src/UwpApp/Services/MailConnection.cs) | Shared TLS socket, timeouts and byte-level reads |
| [Services/MailMime.cs](src/UwpApp/Services/MailMime.cs) | MIME headers, multipart bodies and HTML-to-text conversion |
| [Helpers](src/UwpApp/Helpers/) | RelayCommand and earlier JSON parsing utilities |
| [Package.appxmanifest](src/UwpApp/Package.appxmanifest) and [Assets](src/UwpApp/Assets/) | Device requirements, network capability and package images |

### Legacy components

The [native core](src/core/) and OAuth sample remain for reference. The standalone app builds without them. Keep any local OAuth credentials out of Git.

The [existing test project](tests/GmailMobile.Tests/) covers the earlier EmailParser and SimpleJson helpers. It does not exercise the current mail transport, MIME decoder or UWP pages.

## Building the package

A developer needs Windows to build and sign the ARM package. The app targets SDK 10.0.19041.0 and requires Windows 10 Mobile build 15063 or newer. Check **Settings → System → About** on the phone before installing.

Use the UWP workload and an ARM-capable MSBuild toolchain. From a Visual Studio Developer Command Prompt at the repository root, run

```bat
cd src\UwpApp
msbuild GmailMobile.csproj /t:Restore /p:Configuration=Release /p:Platform=ARM
msbuild GmailMobile.csproj /p:Configuration=Release /p:Platform=ARM
```

Create a signed ARM sideload package in Visual Studio. Install the trusted signing certificate if required, package dependencies and app bundle on the phone.

## Troubleshooting

- If Google rejects sign-in, confirm the account, create a fresh app password and check organizational IMAP restrictions.
- If the connection fails, check the device clock, network, trusted roots and access to imap.gmail.com on port 993 and smtp.gmail.com on port 465. Certificate verification is required.
- If sending times out, check Sent before retrying to avoid duplicate delivery.
- A missing special folder may be hidden from IMAP in Gmail settings.
