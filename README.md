# Gmail Mobile for Lumia

**Current source release candidate:** 1.1.0 (package version 1.1.0.0; first source release 1.0.0).

A lightweight UWP email client for Windows 10 Mobile that talks to Gmail directly over [IMAP and SMTP](https://developers.google.com/workspace/gmail/imap/imap-smtp). No Google Cloud project, server, script or hosted OAuth service is involved.

**Current status** — version 1.1.0 adds multiple saved Gmail accounts, Mail updates settings, layered live/background delivery, live tile and unread badge, notifications with activation, bounded preview and opened-message caches with offline replay, and native Pivot scroll restoration/prefetch. The final account-dialog and mailbox-load fixes add a bottom Account dialog with one-shot actions and no nested `ContentDialog`, account operations that preserve or restart in-flight mailbox loads with errors resolving on a later successful refresh, UI-captured dispatcher live updates reaching the visible or hidden cached `MainPage`, native WinRT WebView streams fixing white-reader interop, sanitize-first Base64 decoding, durable vault tombstones, and safe visual-tree guards. The current portable/source run passes **109/109** groups against the shipping `1.1.0.0` manifest version. The checks use local platform substitutes and scripted servers, not live Gmail, Windows background/socket infrastructure, XAML rendering or .NET Native. The user confirmed **Debug x86** and **DesktopDiagnostic x86** work in VMware Fusion on an Apple M4 Mac (target SDK 16299, minimum OS 15063). The 1.1.0 package has not been built or signed here; Windows VS 2017 Release ARM build/sign/install and Lumia device validation remain, including real Gmail IDLE, TimeTrigger/SocketActivity, toast/tile cold/warm activation, account-dialog cancellation/failure during active loads, reader HTML/images, category scrolling, English/Russian layout, and memory/battery checks. Native Release x86 still has a separate unresolved startup issue in that VM and is not claimed fixed; the working desktop configuration does not verify Release ARM on the Lumia.

## Sign in on the phone

1. Enable [2-Step Verification](https://myaccount.google.com/security) on your Google account.
2. Create an app password at [Google App Passwords](https://myaccount.google.com/apppasswords). The sign-in dialog links to the same page. Never enter your normal Google password here.
3. In the app tap **Sign In**, enter your Gmail address and the 16-character app password. Spaces between groups are accepted. Credentials are stored only in Windows PasswordVault. Multiple accounts can be saved, added through the bottom Account dialog and Settings, and switched. Removing/signing out of the current account requires confirmation and falls back to another saved account, or to the signed-out state when none remain. Durable vault tombstones prevent removed, rejected or signed-out credentials from returning; explicit verification may reactivate the same password after an ordinary sign-out but never a server-rejected secret. Caches, sync state, notifications and launch targets are isolated per account.

Google blocks app passwords for some managed, Advanced Protection or security-key-only accounts, and changing your Google password revokes existing app passwords. See [Google's app password guidance](https://support.google.com/accounts/answer/185833).

## What the app handles

The heading shows the active account’s email address. The single bottom Account button opens a bottom Account dialog listing saved accounts with Switch, Add and Sign out choices; each tap captures exactly one action, dispatched only after the dialog has closed, so no nested `ContentDialog` is opened. Signed out, the button starts normal sign-in directly. Signing out or removing the current account requires confirmation in the selected interface language, with Cancel as the default. Cancelling or failing an account operation preserves the current account, mailbox rows and any in-flight mailbox load; a successful switch/removal restarts the mailbox work. Account errors stay visible until a later successful refresh.

- Mailbox pages of 25 messages, with Load more to fetch older mail. Each preview downloads at most 8 KiB and retains only a compact snippet. The preview cache persists exactly the newest 25 previews per account/folder/category in Gmail-returned order; older pages remain session-only, and inactive in-memory caches retain at most 100 rows. Startup shows cached rows immediately, then reconciles stale/dirty categories sequentially without clearing visible cache before success; inserts preserve scroll anchors. Opening a message shows text as soon as it arrives; HTML uses a continuous document and plain text uses pages; there is no fixed 4 MiB truncation, only a 64 MiB safety limit.
- Inbox, Sent, Drafts and Trash, plus the Gmail split inbox: Primary, Social, Promotions, Updates and Forums in the native UWP Pivot control, backed by real Gmail category search. Windows handles animated left/right swipes and carousel navigation. All five compact headers fit the phone viewport, and each category keeps its own virtualized list with native Pivot scroll restoration across swipes, back navigation and account switches. Scroll and layout lookups use safe visual-tree guards so Pivot recycling, detached native presenters or invalidated visuals return a retryable result instead of crashing. Sequential bounded prefetch fills idle categories after the active first page is visible and is cancelled by a newer selection; inactive caches retain at most 100 messages each.
- Plain-text and HTML reading, plain-text sending and Move to Trash. HTML mail keeps its tables, CSS, responsive rules, backgrounds, fonts and authored image sizes and positions; links show a readable label and open in the browser or mail app. Rendering is inert: scripts never run and embedded CID and HTTP(S) images render in place after download. Remote images contact the sender’s image server. Plain/HTML alternatives are not shown twice.
- Attachments can be opened with an installed app or saved. The complete original message can also be exported. Successfully opened messages are cached as complete originals up to 25 MiB each and 100 MiB globally with LRU eviction, integrity checks and Trash/account/UIDVALIDITY purge; cached messages replay offline and eviction never removes previews.
- Opening a message asks Gmail to mark it as read; a network failure does not block reading.
- An English or Russian interface, switched in Settings without a restart. Message content is never translated.
- Colors follow the phone's Light or Dark theme and accent color automatically; High Contrast is supported.
- Account-isolated local compose drafts, saved on Back and suspension. They stay in the app and are separate from Gmail's Drafts folder. Failed or oversized restores never overwrite the original draft.
- Sending plain text with up to **five attachments, 10 MB total**. Attachments use multipart MIME with Base64-encoded content and encoded filenames, remain available after a failed send, and can be removed before sending. **Attachments are not saved in drafts.** If the final SMTP acknowledgment is lost, the composer asks you to check Sent before retrying instead of assuming delivery failed.
- **Mail updates** in Settings: independent **Live connection** (default on) for the active account, **background fallback checks** at 15/30/60 minutes (default 15), notifications (default on), foreground popups (default off), and sender+subject details versus private mode. The live layer is foreground IMAP IDLE while the app is open, with an app-open 30-second status fallback when IDLE is unavailable; there are no fake 5/10-minute background timers. Live sync completions marshal through a `CoreDispatcher` captured on the UI thread and update the visible page or the hidden cached `MainPage` instance; a hidden page records dirty state without starting I/O until it is activated again. While suspended, an optional single Windows `SocketActivityTrigger` brokered socket transfers and reclaims the exact IDLE session and downgrades cleanly on power/network limits. The `TimeTrigger` fallback sequentially checks all saved accounts. No server/hosted OAuth service, `ControlChannelTrigger` or persistent background process is used; socket support is progressive and actual device behavior remains unverified.
- **Live tile, unread badge and notifications:** aggregate unread counts and the newest message across saved accounts, with private count-only mode. Single-message and summary toasts use per-account grouping and UID deduplication; disabled foreground popups use `SuppressPopup` while tile/badge and inbox state still update. Toast taps route correctly on cold and warm activation to the account/message or Inbox summary, with safe fallback for stale/malformed/removed accounts. Removing an account purges its tile, notification, launch and sync state.
- **Storage:** Settings shows downloaded-message cache size and can clear local preview and opened-message caches only, without removing Gmail mail, accounts, credentials or settings; partial/failed clears are reported accurately.

## HTML email and links

The MIME reader retains the selected decoded HTML as well as a paged native readable fallback. A single Windows 10 Mobile WebView renders the HTML document without translating images into separate XAML blocks. Sender widths, heights, tables, inline styles, stylesheets (including media restrictions), responsive rules and image links are retained in a single HTML/head/body document. Inert template content stays hidden, and noscript fallbacks remain readable with scripts disabled. The email viewport has no app-imposed side padding or maximum width; the compact native header has a full-width divider. HTML scrolls continuously inside the WebView, while plain text retains its existing selectable pages.

The HTML document starts loading when its MIME part finishes, before subsequent attachments have necessarily downloaded. The WebView resource resolver returns native WinRT `IInputStream` streams from native random-access/in-memory streams instead of managed wrappers, avoiding the marshalling failure that produced white-reader interop. Navigation waits for the WebView to enter the visual tree. The readable body remains visible until the requested email DOM is ready; initial about:blank events do not switch the display. Failures or a 20-second DOM timeout retain readable mode, and the Readable view command can recover a visually blank/unsupported layout. Readable mode shows bounded remote/CID image previews, retaining numeric image width/height attributes. CID images resolve directly to the current message's decoded files as each becomes ready. Relative Content-Location image parts and CID backgrounds are supported. Remote HTTP(S) images use the WebView's normal loading/cache behavior; progress and language changes do not recreate the view or restart requests. HTML loading allocates a small growing buffer rather than a fixed 4 MiB array per message. Base64 decoding is sanitize-first: whitespace is removed and only complete alphabet-valid quartets reach `Convert.FromBase64String`, so truncated previews never raise/log format exceptions while valid bytes and padding stay exact; attachments decode into a reusable byte buffer, and message fetches use an initial 64 KiB preview followed by 256 KiB batches to reduce round trips.

Scripts, event attributes, frames, forms, active objects, refresh redirects and local-file URLs are filtered out. JavaScript is disabled in the WebView and a content security policy restricts resources. Links open only HTTP(S) or mailto targets through the system launcher. Remote images and stylesheets contact their hosts.

Known limitations:

- Rendering follows the phone's EdgeHTML engine, so CSS unsupported by that engine cannot match a modern desktop mail client exactly. Fixed-width emails retain their sender-defined layout and may require panning/zooming on a narrow screen.
- HTML sources over 2 Mi characters, multiple readable HTML sections, flattened forwarded messages, or WebView failures use the paged native text fallback. Save original retains the complete source.
- Embedded image previews are limited to 10 MiB each. Missing/unsupported images use the HTML image's alt text. Inline MIME resources are omitted from the attachment picker once HTML is visible; the Attach command opens the file tray only when needed.
- Plain/fallback text selection works per line. Its presentation records preserve readable formatting rather than full HTML/CSS layout.
- Real sender-message comparisons, image latency and memory use still need verification on the Lumia. Portable checks validate markup, MIME bytes and lifecycle behavior using local platform substitutes.

## Project structure

The entry point is [App.xaml.cs](src/UwpApp/App.xaml.cs); the [UWP project file](src/UwpApp/GmailMobile.csproj) lists everything that ships. Release builds use the .NET Native toolchain for low memory use.

| Location | Responsibility |
| --- | --- |
| [Views](src/UwpApp/Views/) | Mailbox, message detail, compose, settings, bottom Account dialog and sign-in dialog |
| [Themes/AppResources.xaml](src/UwpApp/Themes/AppResources.xaml) | Light, Dark and High Contrast brushes, typography and control styles |
| [ViewModels](src/UwpApp/ViewModels/) | Page state, commands, category switching, refresh policy and errors |
| [Localization/AppStrings.cs](src/UwpApp/Localization/AppStrings.cs) | English and Russian strings, saved language, change notifications |
| [Models](src/UwpApp/Models/) | Message data, split-inbox tabs, localized folders |
| [Services/AuthService.cs](src/UwpApp/Services/AuthService.cs) | Sign-in dialog, IMAP credential check, Windows PasswordVault |
| [Services/EmailService.cs](src/UwpApp/Services/EmailService.cs) | Mail operations called by the view models |
| [Services/AccountStore.cs](src/UwpApp/Services/AccountStore.cs) | Multiple saved accounts, PasswordVault migration and durable credential tombstones, active-account switch/remove fallback and account-scoped state |
| [Services/MailUpdateSettings.cs](src/UwpApp/Services/MailUpdateSettings.cs), [BackgroundSyncService.cs](src/UwpApp/Services/BackgroundSyncService.cs), [GmailIdleSession.cs](src/UwpApp/Services/GmailIdleSession.cs), [InboxLiveService.cs](src/UwpApp/Services/InboxLiveService.cs), [SocketBrokerService.cs](src/UwpApp/Services/SocketBrokerService.cs) | Mail-update settings, foreground IMAP IDLE, optional single brokered socket transfer/reclaim with downgrade, and all-account TimeTrigger fallback |
| [Services/MailSyncService.cs](src/UwpApp/Services/MailSyncService.cs), [SyncStateStore.cs](src/UwpApp/Services/SyncStateStore.cs), [PreviewCacheService.cs](src/UwpApp/Services/PreviewCacheService.cs), [MessageCacheService.cs](src/UwpApp/Services/MessageCacheService.cs) | Shared gated incremental sync, persisted high-water state, newest-25 preview cache and bounded opened-message cache with offline replay |
| [Services/LiveTileService.cs](src/UwpApp/Services/LiveTileService.cs), [MailNotificationService.cs](src/UwpApp/Services/MailNotificationService.cs), [NotificationLaunchStore.cs](src/UwpApp/Services/NotificationLaunchStore.cs), [ActivationRouter.cs](src/UwpApp/Services/ActivationRouter.cs) | Aggregate tile/badge, single/summary toasts, launch payload storage, cold/warm activation routing and per-account purge |
| [Services/GmailImap.cs](src/UwpApp/Services/GmailImap.cs) | Folders, category/status sync, IDLE events, message retrieval, Move to Trash |
| [Services/GmailSmtp.cs](src/UwpApp/Services/GmailSmtp.cs) | Outgoing message formatting and delivery |
| [Services/MailConnection.cs](src/UwpApp/Services/MailConnection.cs) | Shared TLS socket, timeouts, IDLE read path, byte-level reads |
| [Services/MailMime.cs](src/UwpApp/Services/MailMime.cs) | MIME headers, multipart bodies, sanitize-first Base64 and plain-text preview extraction |
| [Services/HtmlEmailDocument.cs](src/UwpApp/Services/HtmlEmailDocument.cs), [Views/EmailHtmlPresenter.cs](src/UwpApp/Views/EmailHtmlPresenter.cs) | Inert HTML layout and streamed image resources |
| [Services/HtmlBodyConverter.cs](src/UwpApp/Services/HtmlBodyConverter.cs), [TextBodyConverter.cs](src/UwpApp/Services/TextBodyConverter.cs) | HTML/plain body to inert styled line records |
| [Services/EmailBodyDecoder.cs](src/UwpApp/Services/EmailBodyDecoder.cs) | Record-page decoding with cross-page holdback |
| [Helpers](src/UwpApp/Helpers/) | RelayCommand and value converters |
| [Package.appxmanifest](src/UwpApp/Package.appxmanifest), [Assets](src/UwpApp/Assets/) | Device requirements, network capability, scale/targetsize-qualified icons, splash and tile families |

### Legacy components

The [native core](src/core/) and OAuth sample remain for reference only; the app builds without them. The [legacy test project](tests/GmailMobile.Tests/) covers the earlier helper parsers. The standalone [final checks](tests/ReleaseChecks/README.md) pass 109/109 groups exercising the shipping managed services and view models with local platform substitutes and scripted mail-server replies; they add no dependencies to the UWP app.

## Building the package

Use Windows and **Visual Studio 2017 15.9** with the UWP workload, Windows SDK **10.0.16299.0**, C# 7.3 and the ARM .NET Native tools. This is the phone development toolchain listed in [Microsoft's compatibility guidance](https://learn.microsoft.com/en-us/visualstudio/releases/2017/vs2017-compatibility-vs). VS Code can edit the sources and invoke MSBuild, but does not supply these Windows build tools. The project defaults to SDK 16299 and keeps its phone minimum at build 15063.

The sideload publisher is `CN=GmailMobile Lumia`, with display name `Gmail Mobile Lumia`. Keep the manifest **Name and Publisher** unchanged for updates; the 1.1.0.0 Version is set in the manifest. Packaging and signing must still be performed on Windows; no package was built or signed in this macOS workspace. If you already installed a package with a different Publisher, this identity is a separate app and will not update that installation in place. A self-signed certificate works for sideloading when the receiving device trusts it; the complete certificate Subject must match the manifest Publisher. See [Microsoft's signing requirements](https://learn.microsoft.com/en-us/windows/win32/appxpkg/how-to-sign-a-package-using-signtool).

For minimum OS 15063, let `Microsoft.NETCore.UniversalWindowsPlatform` **6.2.14** supply its own code-page provider (**4.0.1**). The project intentionally has no separate CodePages package reference. An explicit 8.0.0 override causes NU1202; 4.3.0 passes framework compatibility but pulls newer runtime packages into the legacy UWP dependency graph and causes NU1605 downgrades. Keep startup provider registration in `App.xaml.cs`. See the [UWP package dependency groups](https://www.nuget.org/packages/Microsoft.NETCore.UniversalWindowsPlatform/6.2.14) and [provider dependency baseline](https://www.nuget.org/packages/System.Text.Encoding.CodePages/4.0.1).

`Properties\Default.rd.xml` must be included as **Content**, so .NET Native can discover it in the app payload. Changing it to None or merely adding the XML file produces ILT0027.

### Build in Visual Studio 2017

1. In **Visual Studio Installer**, install/update **VS 2017 15.9**, select **Universal Windows Platform development**, and include **Windows 10 SDK 10.0.16299.0** plus the UWP **C++/ARM tools** used by .NET Native. Leave C# language version 7.3 and the project's minimum OS at 15063.
2. In VS choose **File → Open → Project/Solution** and open `src\UwpApp\GmailMobile.csproj`. Restore NuGet packages when prompted (or right-click the project/solution and choose **Restore NuGet Packages**). The legacy native core and the .NET 8 check program are separate; do not add them to the UWP build.
3. Select **Release** and **ARM** in the toolbar. If ARM is missing from the toolbar, select it in **Build → Configuration Manager**. Use ARM, not ARM64, for the Lumia.
4. Open **Package.appxmanifest → Packaging → Choose Certificate**. Reuse your existing certificate with Subject `CN=GmailMobile Lumia`, or choose **Create test certificate** and enter `GmailMobile Lumia` in **Publisher common name** (the dialog supplies `CN=`). Use a password when saving a PFX and keep it private. Confirm the manifest Publisher remains `CN=GmailMobile Lumia`; VS may change it when you select another certificate. Do this explicitly for this checkout rather than relying on an automatically generated certificate.
5. Right-click the UWP project → **Store → Create App Packages**. Choose **No** when asked about building for the Microsoft Store (sideloading). Select only **ARM / Release**, choose **Generate app bundle: Always**, set the desired version, then **Create**. Keep .NET Native enabled.
6. Open the output folder shown by the wizard, normally under `src\UwpApp\AppPackages`. Keep the **`.appxbundle`**, its public **`.cer`**, and the **ARM dependencies** together. A normal Build creates binaries; **Create App Packages** produces the distributable bundle.

The certificate selection and package wizard are described in [Microsoft's packaging guide](https://learn.microsoft.com/en-us/windows/msix/package/packaging-uwp-apps); the pre-2019 menu is named **Store**. No Store account is needed for this sideload workflow.

### Build from the command line

Alternatively, open **Developer Command Prompt for VS 2017**, change to the repository root, and run:

```bat
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Build-Release.ps1
```

`Bypass` applies only to this PowerShell process. From a Windows PowerShell session already using the VS 2017 developer environment, the equivalent command is `.\scripts\Build-Release.ps1`.

The script selects a valid certificate with the **complete matching Subject**, a private key, and compatible signing usage from `Cert:\CurrentUser\My`. It creates a self-signed RSA/SHA256 certificate with code-signing usage and non-CA constraints only when no certificate with that Subject exists. If matching certificates exist but none is usable, it stops with an error rather than silently replacing your signing key. If several are valid, it chooses the one with the latest expiry (thumbprint breaks ties).

To choose a specific certificate, pass its thumbprint:

```bat
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Build-Release.ps1 -CertificateThumbprint YOUR_40_HEX_CHARACTER_THUMBPRINT
```

The script restores packages and rebuilds a signed Release ARM sideload bundle. It exports the **public certificate only** as `src\UwpApp\AppPackages\GmailMobile-<thumbprint>.cer`, prints the chosen thumbprint and expiry, and stops on restore/build failure. It clears any project PFX path for that invocation so the selected certificate store entry is used; the project file is not modified. Packaging properties follow [Microsoft's MSBuild guidance](https://learn.microsoft.com/en-us/windows/uwp/packaging/auto-build-package-uwp-apps).

Back up the private key as a password-protected PFX outside the repository using Windows Certificate Manager (`certmgr.msc`, **Personal → Certificates → All Tasks → Export**, including the private key). Reuse it for future builds and on another build PC. The automatically created certificate lasts one year; renew before expiry and deploy the renewed public certificate to receiving devices. Never distribute the PFX or commit it, its password, or app passwords. `.pfx`, `.cer` and package output are already git-ignored.

### Install on the Lumia

The phone needs **Windows 10 Mobile build 15063 or newer**; check the actual OS build. Enable **Settings → Update & security → For developers → Developer mode**. Install/trust the package's public `.cer` on the phone, then install the ARM dependencies and `.appxbundle`. For deployment from the PC, enable and pair **Device Portal**, open its **Apps/App Manager** page and upload the bundle with its ARM dependencies; see [Microsoft's Mobile Device Portal instructions](https://learn.microsoft.com/en-us/previous-versions/windows/uwp/debug-test-perf/device-portal-mobile). The generated `Add-AppDevPackage.ps1` is a Windows PC installer, not a script to run on the phone. A certificate installed only on your build PC does not establish trust on the phone.

The PowerShell certificate/store operations and Windows packaging have not been executed in this macOS workspace.

## Troubleshooting

- **NU1202 / NU1605:** remove any separate `System.Text.Encoding.CodePages` reference (8.0.0 or 4.3.0) and use the checked-in project, which references only `Microsoft.NETCore.UniversalWindowsPlatform` 6.2.14. Its legacy dependency group supplies CodePages 4.0.1. Do not suppress downgrade warnings or upgrade individual framework packages to silence them. Close VS, delete only `src\UwpApp\bin` and `src\UwpApp\obj`, reopen, restore NuGet packages, and rebuild Release ARM. Keep minimum OS 15063 and startup provider registration.
- **CS1061 `WebView` has no `IsLoaded`:** use the current `EmailHtmlPresenter`, which records readiness from `Loaded` in a private field. It handles both event/request orders without the unsupported property. The portable substitute also omits `IsLoaded` so it cannot hide this mismatch again.
- **CS1503 `cannot convert from 'string' to 'System.IO.Stream'`:** UWP has no string-path `StreamReader`/`StreamWriter` constructor, even though .NET accepts one. The HTML-alternative spool in `MimeStreamReader` therefore opens a `FileStream` and wraps it. The source checks reject string-path readers/writers, so keep that pattern.
- **`Your project file doesn't list 'win10' as a RuntimeIdentifier` and IDE0006 project-load warnings:** these come from PackageReference restore, not from the C# code. `GmailMobile.csproj` declares `win10`, `win10-arm`, `win10-x86`, `win10-x64` and their `-aot` variants. After changing or updating that list, close VS, delete only `src\UwpApp\obj`, reopen, run **Restore NuGet packages**, and rebuild; the identifiers are also asserted by the source checks.
- **ILT0027:** confirm `Properties\Default.rd.xml` exists and its **Build Action is Content**. In the project XML it must be `<Content Include="Properties\Default.rd.xml" />`, not None. Include this file when copying the source to Windows. The directives preserve application metadata for runtime XAML bindings.
- **Missing `Microsoft.UI.Xaml.Markup`:** this checkout uses `Windows.UI.Xaml` and contains no WinUI package or explicit reference to the missing component. After a clean restore, check that the selected **10.0.16299.0 SDK** is installed. Repair/install that SDK and the UWP workload using the VS 2017 installer if needed; restart VS and rebuild. Do not add modern WinUI packages or a random DLL to this Windows Mobile project. If it persists, run `msbuild src\UwpApp\GmailMobile.csproj /p:Configuration=Release /p:Platform=ARM /v:diag /fl /flp:logfile=uwp-build.log` in the VS 2017 Developer Command Prompt to identify which SDK/target injects the unresolved reference. Its origin has not been reproduced on this macOS host.

- Sign-in rejected: create a fresh app password and check organizational IMAP restrictions.
- Connection fails: check the clock, network and access to imap.gmail.com:993 and smtp.gmail.com:465.
- Sending times out: check Sent before retrying to avoid duplicate delivery.
- A folder is missing: enable "Show in IMAP" for it in Gmail settings.
- Large message stops loading: use Retry, or Save original and inspect it in another reader.

### Native crash diagnosis in VS 2017

`0xC0000005` in `ntdll.dll` identifies an access violation, not the app method that caused it. The reported **Release x86** crash remains undiagnosed without a call stack. The user confirmed **minimum OS 15063, target SDK 16299**, with **Debug x86 starting successfully**. This narrows the failure to differences in Release; it does not yet distinguish .NET Native from optimization, deployment or other build differences. Keep that known Debug configuration for comparison. The checked-in SDK default now matches the confirmed local target, 16299; the minimum remains 15063.

1. The reported local settings are **Target version 16299 / Min version 15063**. Also record the PC's OS build (`winver`); an SDK version is separate from the installed OS build. Keep the same SDK/minimum for both Debug and Release while collecting the comparison.
2. After applying the dependency/directives fixes above, close VS, remove only this project's `bin` and `obj`, reopen and restore. Try **Debug | x86** on **Local Machine**. In **Debug → Windows → Output**, select **Debug** output and look for `GmailMobile startup:` messages. Breakpoints in the App constructor, OnLaunched and MainPage constructor distinguish activation failure from app initialization. If no App-constructor breakpoint is reached, say so.
3. In **Debug → Windows → Exception Settings**, enable breaking on thrown CLR exceptions and Win32 access violation **0xC0000005**. In project **Debug** settings enable the native debugger (or mixed managed/native debugging, as offered by the installed VS version). Reproduce with **Release | x86** and leave the process paused at the failure.
4. Open **Debug → Windows → Call Stack**, right-click and enable **Show External Code**. Copy the frames, the module containing the first relevant frame, and the exception details. Debug x86 is already confirmed to start. Report whether Release x86 still crashes after the current dependency/directives fixes and a clean restore, when it crashes, and whether the earlier missing-XAML/downgrade/directive warnings are gone. Load matching symbols through the Modules window if needed.

Release configurations now generate PDB symbols while keeping optimization and .NET Native enabled. Keep those symbols with the exact build being debugged. Debug-only startup messages and managed-exception logging do not handle or suppress a native access violation. The navigation error handler retains the underlying page/XAML exception as InnerException. These are diagnostic changes, not a confirmed fix for the native crash. [Microsoft's .NET Native diagnostic guidance](https://learn.microsoft.com/en-us/windows/uwp/dotnet-native/getting-started-with-net-native).

### Release x86 on Windows on ARM

The user confirmed **VMware Fusion on an Apple M4 Mac** and an empty Call Stack window. The reported Output log loads `C:\Windows\SyChpe32\ntdll.dll`. This path is associated with Windows on ARM's x86 compatibility components, making the host's architecture/emulation relevant to this investigation. It does not prove the emulator caused the access violation. The log contains module loads and exception notifications, **not a call stack**; exit code 0 after debugging also does not clear the earlier access violations.

The `.NET Native` executable is a launcher for the compiled app DLL, so a missing-PDB notice on `GmailMobile.exe` alone does not establish that application symbols are missing. At the first failure, use **Debug → Windows → Call Stack** (`Ctrl+Alt+C`), enable **Show External Code**, and copy the frames **before continuing or stopping**. In **Modules**, check whether `GmailMobile.dll` loaded and whether its matching symbols loaded. Note whether the App-constructor breakpoint was reached. [Microsoft's native output description](https://learn.microsoft.com/en-us/windows/uwp/dotnet-native/net-native-and-compilation).

For a focused PC comparison, the project includes **DesktopDiagnostic | x86**. Select it in **Build → Configuration Manager**, keep the same SDK 16299/minimum 15063 as your current Windows checkout, select **Local Machine**, then rebuild/deploy using VS. If it is not shown after reloading the project, add the configuration name **DesktopDiagnostic**, copy settings from Release, and select x86. This configuration keeps the Release constants and optimization but sets `UseDotNetNativeToolchain=false`, generates symbols, and writes to its own `bin\x86\DesktopDiagnostic` folder. It intentionally does not define DEBUG, so the debug-only startup messages are absent; use breakpoints to observe entry.

**Confirmed result:** Debug x86 and DesktopDiagnostic x86 both work in the user's VMware Fusion/M4 environment; native Release x86 still fails there. The failure is associated with the native build/launcher/runtime path, but this does not identify its exact cause. Use DesktopDiagnostic x86 for the current desktop workflow; it does not replace native Release ARM validation on the phone.

This is a **desktop diagnosis configuration**, not the Lumia release artifact. All Release architectures, including **Release ARM**, still use .NET Native. The Lumia is a separate ARM32 target; an emulated x86 failure on an ARM64 Windows PC does not establish whether the phone package works. Do not change the minimum to 16299 just to select another native runtime, since that excludes the supported 15063 phone target. Record the host architecture and OS version; [Microsoft documents Windows on ARM's x86/x64 emulation](https://learn.microsoft.com/en-us/windows/arm/apps-on-arm-x86-emulation). No emulator setting or system DLL was changed by this update.

## Qualified assets

The package includes all PNGs recursively under Assets. The manifest references logical base names without scale suffixes so Windows selects the matching scale or targetsize variant. SmallTile and LargeTile are mapped to the 71- and 310-pixel square tile slots; the existing square, wide, splash and StoreLogo references use the new qualified families. All 44 provided PNGs are preserved, including unplated targetsize icons; the portable checks validate their dimensions and manifest family references.

## Reading large messages

The reader downloads an initial 64 KiB chunk, then batches up to 256 KiB. Decoded text appears progressively; plain/fallback text uses 16,000-character pages and supported HTML uses a continuous layout. Attachments are decoded to temporary files. Leaving the reader cancels loading and removes its working files; stale temporary files are cleaned at the next launch. Network speed and available storage still constrain very large messages.

## Credits

Made with support from GPT-OSS-20B, Mistral Large 4, DeepSeek 4.1 Flash and Kimi k3.1 pro, and polished with GPT 6.3 Astra.

The sign-in password link uses a nonnegative margin and wrapped text within the dialog's viewport. The earlier negative left margin could clip the beginning of the label, particularly with the older XAML control templates.

## Reader, scroll and notification fixes

Settings notification errors now use a declarative themed brush, avoiding the missing-resource exception. Reader brush lookups also tolerate missing resources. **Original view** returns from readable mode without reopening the app. A small round arrow button on the mailbox list appears after roughly three rows of scrolling and returns to its beginning.

Mailbox positions survive category changes and returning from a message, including Sent/Trash. Account changes, folder changes and explicit Refresh reset positions; old disk scroll positions are not restored. Hidden-page layout cannot overwrite the saved anchor. Refresh also removes messages deleted elsewhere within the server's newest result window.

Foreground delivery establishes a notification baseline at startup and retries failed synchronization. Silent IDLE sessions receive a foreground safety reconciliation after one minute without a successful sync (checked every 30 seconds); unavailable IDLE uses a 30-second foreground fallback. Windows background checks remain 15/30/60 minutes. Popup visibility uses UI-captured window state. To see banners while debugging, enable **Mail updates → Notify while app is open**; this preference remains off by default. Windows notification settings can still suppress banners. Real Gmail latency and Windows notification presentation need device confirmation.

Release review also corrected the English/Russian fallback interval text and protected queued live-sync work from disposed cancellation sources during shutdown/account switching. The source is a release candidate for the Windows build; this is not a claim that Release ARM or Windows notification/UI behavior has been verified here.

The reader offers **Reply** on the bottom bar and **Mark as spam** in the **⋯** menu. Reply fills the sender address and `Re:` subject, keeping its draft separate from the ordinary account draft. The **Spam** folder is available alongside Inbox, Sent, Drafts and Trash; its localized Gmail folder name is discovered using special-use attributes. Marking spam returns to the mailbox after server success; it does not permanently delete the message.

If opening a message breaks at the generated `App.g.i.cs` unhandled-exception handler, use the current reader XAML: Reply uses a simple vector arrow (UWP has no `Reply` symbol). Keep generated files unchanged. Copy `e.Message` and `e.Exception` or the `GmailMobile unhandled exception` Output lines if it still fails; the generated breakpoint alone does not identify the cause.

## Testing mail notifications in Visual Studio

Run Debug x86 or DesktopDiagnostic x86 on Local Machine and keep execution running (not paused at a breakpoint). In Settings enable Live connection, Notifications, and Notify while app is open. Tap Test notification first: this tests Windows toast presentation independently of Gmail, sign-in and mail synchronization. Windows notification permissions and Focus assist/Do not disturb may hide banners; also check Windows notification center.

Wait for the live connection, then send a new message from another account to the active account's Inbox. Initial synchronization deliberately does not announce existing history. Inbox refresh and toast presentation are separate: disabling notifications or foreground popups does not disable foreground inbox synchronization. IDLE uses immediate event-driven sync, reconnect SELECT metadata triggers catch-up, and silent connections have a bounded foreground safety sync. Safety/fallback checks stop on suspension or when Live connection is off. Debug and DesktopDiagnostic Output includes `GmailMobile startup: mail live:` state/retry/sync-result diagnostics without account identity or message content.

VS changes normal UWP suspension behavior while debugging. Use Debug Location → Lifecycle Events → Suspend/Resume to test lifecycle handling and the registered timer task entry to exercise background sync; then test natural scheduling outside the debugger. Socket-activity wake needs actual socket data, not an ordinary timer simulation. See [Microsoft's UWP debugging guide](https://learn.microsoft.com/en-us/visualstudio/debugger/how-to-trigger-suspend-resume-and-background-events-for-windows-store-apps-in-visual-studio).

New-mail visibility across categories: fresh arrivals temporarily replace the account address with **New message received** for six seconds, then restore the email address, independently of Windows toast settings. This is informational text, not a navigation button or unread total. It leaves the selected folder/category and scroll position unchanged. Account changes and leaving the mailbox clear it. Notification retries do not announce old arrivals again. The header stays one identity line tall, without a banner, category dots or added dividers. A small rounded underline slides to the selected category on swipes or header taps; category headers keep a fixed order. Empty message bodies/previews use the short label **No message text.** The underline resolves attached headers by category ID after layout and explicitly resets on mailbox navigation; it does not retain recycled header elements. Actual animation/layout still needs checking in Windows.

Notification troubleshooting: Test notification and the diagnostic log now distinguish `DisabledForApplication` (enable Gmail Mobile in Windows notification settings), `DisabledForUser` (enable system notifications), `DisabledByGroupPolicy` (administrator policy), and `DisabledByManifest` (rebuild/redeploy the installed package). The source manifest already has `ToastCapable="true"`. A successful `sync completed; success=True` confirms mail synchronization, not toast display. A Gmail connection close followed by `IDLE connected` indicates recovery; repeated closures still need investigation. The previous generic “Windows notifications unavailable or disabled” log cannot identify which Windows restriction was returned. Do not disable exception handling or force notifications past a Windows policy. See [Microsoft’s notification status definitions](https://learn.microsoft.com/en-us/uwp/api/windows.ui.notifications.notificationsetting).
