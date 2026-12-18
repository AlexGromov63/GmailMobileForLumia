# Gmail Mobile for Lumia

Lightweight UWP email for Windows 10 Mobile. Connects directly to Gmail over IMAP/SMTP; no Google Cloud project or hosted service is used.

**Source release candidate:** 1.1.0 · **Package version:** 1.1.0.0

## Requirements and status

- Phone: Windows 10 Mobile build **15063 or later**.
- Build: Windows, **Visual Studio 2017 15.9**, UWP workload, Windows SDK **10.0.16299.0**, and ARM .NET Native tools. Release ARM is the Lumia target.
- Debug x86 and DesktopDiagnostic x86 are confirmed working in the reported VMware setup. **Release ARM has not yet been built, signed, installed or verified on a Lumia.** Native Release x86 has a separate unresolved startup issue in that setup.

## Sign in

Enable [2-Step Verification](https://myaccount.google.com/security), then create a [Google app password](https://myaccount.google.com/apppasswords). Sign in with your Gmail address and app password—**never use your normal Google password**. Credentials are stored in Windows PasswordVault. Some managed, Advanced Protection and security-key-only accounts cannot use app passwords.

## Features and limits

- Multiple accounts; Inbox, Sent, Drafts, Trash, Spam and Gmail category tabs.
- Read plain-text and HTML mail; send plain-text mail; reply, mark read, move to Trash and mark as spam.
- Open or save received attachments. Send up to **5 attachments / 10 MB total**. Attachments are **not** included in local compose drafts.
- Live foreground updates, optional background checks, notifications, unread badge and live tile. Settings control notification details and foreground popups.
- Per-account previews and opened-message cache support offline viewing. Opened messages are limited to 25 MiB each / 100 MiB total; downloads have a 64 MiB safety limit.
- HTML scripts are disabled. Remote images and stylesheets may contact their sender's servers. Rendering uses the phone's EdgeHTML engine; some layouts may differ or need panning.

## Build and install

1. On Windows, open `src\UwpApp\GmailMobile.csproj` in VS 2017, restore packages, and select **Release | ARM**.
2. Keep the manifest identity and publisher (`CN=GmailMobile Lumia`) unchanged for updates. Create/reuse a matching signing certificate and package a **sideload** ARM bundle. Or run from a VS 2017 Developer Command Prompt:

   ```bat
   powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Build-Release.ps1
   ```

   The script builds and signs the bundle and exports the public certificate under `src\UwpApp\AppPackages`. Keep the private signing key out of the repository; the target device must trust the public certificate.
3. On the phone, enable Developer Mode, install/trust the `.cer`, then install the ARM dependencies and `.appxbundle`.

The project targets SDK 16299 and keeps minimum OS 15063. It uses `Microsoft.NETCore.UniversalWindowsPlatform` 6.2.14; do not add a separate CodePages package. `Properties\Default.rd.xml` must remain a **Content** item for .NET Native. Do not add the obsolete `ToastCapable` attribute to `uap:VisualElements`; it is not part of the UAP manifest schema.

## Checks

Run the portable service and source checks with .NET 8:

```sh
dotnet run --project tests/ReleaseChecks/ReleaseChecks.csproj
```

These use scripted servers and local Windows-platform substitutes—not live Gmail, Windows background/socket infrastructure, XAML rendering or .NET Native. Complete the Release ARM build and test real mail receiving, attachments, notifications, toast activation, scrolling, localization, memory and battery on Windows/the phone before distribution.

## Credits

Made with support from GLM 5.3 Flash, MiniMax M3.1 Flash, DeepSeek 4.1 Flash and Kimi k3.1 pro, and polished with GPT 6.3 Astra.
