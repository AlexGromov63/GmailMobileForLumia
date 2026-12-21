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

- Multiple accounts, Inbox, Sent, Drafts, Trash, Spam and Gmail category tabs.
- Tap an Inbox category or swipe in either direction. The [Pivot carousel](https://learn.microsoft.com/en-us/uwp/api/windows.ui.xaml.controls.pivot.isheaderitemscarouselenabled?view=winrt-26100) wraps between Forums and Primary. A rounded line marks the selected category.
- Below 480 effective pixels wide, message rows use an 8-pixel left inset to leave more room for senders and subjects.
- Back from a message restores the tapped row to its previous screen position when available. If the row disappeared, the list uses the saved scroll offset. Manual refresh and account or folder changes reset that position.
- Read plain-text and HTML mail; send plain-text mail; reply, mark read, move to Trash and mark as spam.
- Open or save received attachments. Send up to **5 attachments / 10 MB total**. Attachments are **not** included in local compose drafts.
- Live foreground updates, optional background checks, notifications, unread badge and live tile. Settings control notification details and foreground popups.
- Medium, wide and large Live Tiles cycle through up to **five latest known Inbox messages** across saved accounts, with each message’s subject and body excerpt. Medium tiles show one headline and excerpt. Wide and large tiles show two when available. Windows 11 Start has no Live Tiles. Unchanged mail checks leave the rotation running, and Windows controls its order and timing. Read messages remain available; the badge counts unread messages. Small tiles retain the app icon/badge.
- Tile previews are saved independently of toast delivery, populated from mailbox previews and new-arrival sync (bounded to an 8 KiB MIME prefix per message). On first sign-in, open the Inbox and allow category previews to load; fewer than five known messages means fewer tile entries. A body beyond the fetched prefix or an attachment-only message can show “No preview”. Turning off message details clears queued private previews and shows counts only.
- HTML previews in the tile and message list use the inert reader parser: markup, comments, scripts and styles are excluded, and entities are decoded. Intentional plain-text punctuation, HTML examples and source code are preserved. Existing list-preview caches are rebuilt once to replace older HTML-stripping output.
- Per-account previews and opened-message cache support offline viewing. Opened messages are limited to 25 MiB each / 100 MiB total; downloads have a 64 MiB safety limit.
- HTML scripts are disabled. Remote images and stylesheets may contact their sender's servers. Rendering uses the phone's EdgeHTML engine; some layouts may differ or need panning.

## Background notifications on Lumia

The active account can alert within seconds when Windows accepts the Gmail connection and wakes the device. Gmail Mobile starts handing the connection to Windows during [EnteredBackground](https://learn.microsoft.com/en-us/windows/uwp/launch-resume/app-lifecycle). It transfers an established IMAP IDLE connection without waiting for another Gmail reply. If Gmail has already disconnected, it tries to reconnect immediately.

If the live reader takes longer than 750 ms to stop or has an incomplete response, the app replaces that connection. A failed early handoff gets another chance during suspension, using the remaining Windows deadline while the app saves drafts and mailbox state. Force-closing the app can interrupt this work.

When Windows reports socket activity, Gmail Mobile [returns the listener to Windows](https://learn.microsoft.com/en-us/windows/apps/develop/networking/network-communications-in-the-background) before fetching the mail on a separate connection. A second arrival can then wake the app while that fetch is running. A transient fetch failure gets one retry after a second if the connection and remaining background time allow it.

Gmail Mobile asks Windows to renew the listener after **10 minutes** of silence and checks for missed mail if no recent sync covered that time. Mail activity brings the next renewal forward to about **one minute**. That renewal can recover an interrupted fetch, an empty result immediately after an arrival, or a pending notification. These are requested wake times. Windows can delay or skip a wake.

Each account submits its own notification before the next account starts syncing. The app saves the pending notification with the mailbox position so it can retry after interruption. If the local message preview cannot be saved, tapping the notification opens the correct account’s Inbox.

Restoring the window refreshes the selected Inbox category even if its cache is recent or the background check already processed the message. If the reader or Settings is open, the Inbox refreshes when you return to it. New messages appear at the top when you were already there. If you scrolled down, your position is preserved. Messages filed in another category appear in that category.

**Background checks** cover all saved accounts. They request periodic checks and a separate [InternetAvailable trigger](https://learn.microsoft.com/en-us/uwp/api/windows.applicationmodel.background.systemtriggertype?view=winrt-26100) to catch up when connectivity returns. If the phone rejects this extra trigger, the timer still works independently. After a successful check of the active account, the app can restore a missing listener if Live connection is on and the socket task is still registered. Temporary network loss and battery saver leave that registration in place.

Only the active account has a live connection. The 15-minute interval is measured between scheduled checks. Windows can delay them. A phone that cannot wake for socket activity may receive mail only at the next background check or when Gmail Mobile reopens.

Enable **Live connection**, **Background checks** and **Notifications** in Mail updates. Set the interval to 15 minutes for the shortest fallback. Allow Gmail Mobile to run in the background in the phone’s battery settings and enable its notifications in Windows. The foreground popup preference only applies while the app is visible.

Open the Inbox online once to establish a baseline. Return to Start, leave the app suspended and send a new message from another account. Test with the screen awake and again with it locked. In **Debug** and **DesktopDiagnostic** builds, Mail updates shows whether socket activity can wake the phone, whether periodic checks are registered and the time of the last successful periodic check when available. The test toast checks Windows presentation only. Windows controls when checks actually run and can delay them during battery saver or network loss.

### After installing an update

Open Gmail Mobile once after updating. At the first foreground registration after a package change, the app [refreshes Windows background access](https://learn.microsoft.com/en-us/windows/uwp/launch-resume/create-and-register-an-inproc-background-task) and replaces each enabled mail task registered by an older package. Existing installations without version markers also refresh once. Later launches reuse matching registrations so the timer keeps its schedule. A rebuild with the same package identity and version does not count as an update.

In a **Debug** or **DesktopDiagnostic** build, check **Settings → Mail updates → Windows background access**. `AlwaysAllowed` and `AllowedSubjectToSystemPolicy` both permit registration. Windows controls scheduling. The task status and last successful periodic check indicate whether registration and synchronization succeeded. The socket, periodic and internet recovery tasks use Windows in-process activation.

## Testing after closing the window

Use **Debug** or **DesktopDiagnostic** to see the registration results, socket status and timestamps described below. **Release** hides these details and keeps the notification settings and both test buttons.

Deploy once and launch from Start outside the debugger. Wait for the first successful Inbox sync. The first sync establishes a baseline and does not alert for existing messages.

For a live connection test, note the times in **Settings → Mail updates**. Leave the Inbox open online until the initial sync completes, then minimize the window. Repeat separately with a normal window close. Keep the VM awake and send a new Inbox message to the active account from another address. After a minute, reopen Mail updates and compare the times.

- **Last socket handoff to Windows** should advance when Windows accepts a connection during minimize, suspension or recovery. The diagnostic rows display **Never** until the first event. **Last handoff status** shows `OK` for success, `NoSession` when the live reader was absent, `Unavailable` with the registration state when Windows could not take the connection, or the failed step and an error code when available. A `Timeout.` prefix identifies the step that ran out of time. For example, `Timeout.Reconnecting.Greeting` means the replacement connection opened but Gmail’s greeting did not arrive before the deadline. Other stages include `Connect`, `Login`, `Capability`, `Select` and `Idle`. An earlier successful handoff time can remain visible after a failed attempt.
- **Last network wake from Windows** records incoming socket activity, including traffic unrelated to new mail. A fresh handoff with no later wake means the app saw no incoming socket event during the test. A wake alone does not confirm Gmail sync or toast delivery.
- **Last socket task** shows the Windows trigger and its latest stage or result. `SocketActivity / Processed` means the app returned the connection to Windows. `Reconnected` means it replaced a lost connection. Neither confirms a toast. `CheckingMail` means a fetch is in progress. `SyncFailed` means that check failed. `ReconnectFailed` means a periodic check or a later foreground session must restore delivery. A closed socket (`0x80000013`) during transfer now leaves the registration intact and allows one replacement attempt within the task deadline.
- **Last mail notification sent to Windows** advances when the app submits a real mail toast, including a silent foreground toast. The test button does not update it. Compare the timestamp with the arrival time and the time you reopened the window. A submission after reopening can be a foreground catch-up.
- A missing process between events is normal. [Windows can hold the socket and reactivate the app](https://learn.microsoft.com/en-us/windows/uwp/networking/network-communications-in-the-background). If a registration attempt fails, the app can retry at the next launch or resume after a one-minute cooldown.

To check recovery, send two separate Inbox messages a minute apart from another account while Gmail Mobile stays suspended. Keep the VM awake and leave the app closed between arrivals. Compare the times with the last socket task and mail notification after reopening. The live reader and Windows registration have separate states. For example, `Idle / Failed` means the foreground connection is listening while Windows background registration is unavailable.

### Lumia delivery test

1. With the Inbox synced, return to Start and lock the phone. Send two messages one minute apart from another account. Check for both arrivals before reopening the app. A burst can produce a single summary. Opening the notification should select the right account.
2. Leave the phone locked for at least 15 minutes, then send another message. Record the delivery time and check the notification center before opening Gmail Mobile. This exercises renewal of an idle connection.
3. Repeat with Wi-Fi and mobile data off. Send a message from another device, restore internet access on the phone and leave Gmail Mobile in the background. In a diagnostic build, compare **Last successful check after network recovery**, **Last successful periodic check**, **Last socket task** and **Last mail notification sent to Windows** with the time of reconnection. A recovery check updates its own timestamp independently of the timer.
4. Repeat with the app closed normally. Record the OS build, power mode, connection type and timestamps for any missed alert. Windows accepting a toast does not confirm that a banner appeared on the lock screen.

To test Windows notifications and the slower periodic check separately, follow these steps.

1. In Mail updates, select **Test notification in 30 seconds** and close the window. Keep the VM running. Check Windows notification center. This test exercises scheduled Windows delivery without contacting Gmail.
2. For a separate mail test, enable **Background checks**, select 15 minutes and verify that registration appears in Settings. Close the app and send fresh mail to the Inbox from another account. The process can disappear between checks. [Windows schedules the first check 15–30 minutes after registration](https://learn.microsoft.com/en-us/windows/uwp/launch-resume/run-a-background-task-on-a-timer-) and may defer it. Reopen Mail updates to compare the last successful check with the send time. An incomplete attempt means the timer started but no account successfully synced during that attempt.
3. To force a cold timer activation in VS 2017, first run the deployed app to register the task, then stop debugging. In Project Properties → Debug select **Do not launch, but debug my code when it starts**. Press F5 and use **Debug Location → Lifecycle Events → GmailMobile.MailCheck**. A breakpoint in App.OnBackgroundActivated verifies activation. Continue execution to allow synchronization to finish. Restore the normal launch setting afterward. See [Microsoft’s background debugging guide](https://learn.microsoft.com/en-us/visualstudio/debugger/how-to-trigger-suspend-resume-and-background-events-for-windows-store-apps-in-visual-studio).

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
