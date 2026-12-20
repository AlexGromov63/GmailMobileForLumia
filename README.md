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

The active account can alert within seconds if Windows accepts the live Gmail connection and can wake the device. When you minimize the window, the app starts the handoff during [EnteredBackground](https://learn.microsoft.com/en-us/windows/uwp/launch-resume/app-lifecycle). Suspension reuses that handoff or starts one if the live connection was still starting. An established IMAP IDLE connection transfers without waiting for Gmail replies. Older connections get an earlier renewal timer. For a reclaimed connection of unknown age the app requests renewal after one minute. This does not delay incoming traffic.

If stopping the old reader stalls for 750 ms, the app abandons that socket and attempts one replacement within the remaining time. Restoring the window waits for the handoff before reclaiming the socket. Force-closing the app can interrupt this path.

Other accounts and disconnected sessions rely on periodic checks. A message arriving one minute before a successful check could appear in one minute. The 15-minute interval is measured between scheduled checks, and Windows can delay them.

Enable **Live connection**, **Background checks** and **Notifications** in Mail updates. Set the interval to 15 minutes for the shortest fallback. Allow Gmail Mobile to run in the background in the phone’s battery settings and enable its notifications in Windows. The foreground popup preference only applies while the app is visible.

Open the Inbox online once to establish a baseline. Return to Start, leave the app suspended and send a new message from another account. Test with the screen awake and again with it locked. Mail updates shows whether socket activity can wake the phone, whether periodic checks are registered and the time of the last successful periodic check when available. The test toast checks Windows presentation only. Windows controls when checks actually run and can delay them during battery saver or network loss.

## Testing after closing the window

Deploy once and launch from Start outside the debugger. Wait for the first successful Inbox sync. The first sync establishes a baseline and does not alert for existing messages.

For a live connection test, note the times in **Settings → Mail updates**. Leave the Inbox open online until the initial sync completes, then minimize the window. Repeat separately with a normal window close. Keep the VM awake and send a new Inbox message to the active account from another address. After a minute, reopen Mail updates and compare the times.

- **Last socket handoff to Windows** should advance when Windows accepts a connection during suspension. The diagnostic rows display **Never** until the first event. **Last handoff status** shows `OK` for success, `NoSession` when the live reader was absent, `Unavailable` with the registration state when Windows could not take the connection, or the failed step and an error code when available. A `Timeout.` prefix identifies the step that ran out of time, such as `Timeout.Reconnecting`. An earlier successful handoff time can remain visible after a failed attempt.
- **Last network wake from Windows** records incoming socket activity, including traffic unrelated to new mail. A fresh handoff with no later wake means the app saw no incoming socket event during the test. A wake alone does not confirm Gmail sync or toast delivery.
- **Last socket task** shows the Windows trigger and its latest stage or result. `SocketActivity / Processed` means the app returned the connection to Windows. `Reconnected` means it replaced a lost connection. Neither confirms a toast. `ReconnectFailed` means periodic checks or a later foreground session must restore delivery. A closed socket (`0x80000013`) during transfer now leaves the registration intact and allows one replacement attempt within the task deadline.
- **Last mail notification sent to Windows** advances when the app submits a real mail toast, including a silent foreground toast. The test button does not update it. Compare the timestamp with the arrival time and the time you reopened the window. A submission after reopening can be a foreground catch-up.
- A missing process between events is normal. [Windows can hold the socket and reactivate the app](https://learn.microsoft.com/en-us/windows/uwp/networking/network-communications-in-the-background). If a registration attempt fails, the app can retry at the next launch or resume after a one-minute cooldown.

To check recovery, send two separate Inbox messages a minute apart from another account while Gmail Mobile stays suspended. Keep the VM awake and leave the app closed between arrivals. Compare the times with the last socket task and mail notification after reopening. The live reader and Windows registration have separate states. For example, `Idle / Failed` means the foreground connection is listening while Windows background registration is unavailable.

To test Windows notifications and the slower periodic check separately:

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
