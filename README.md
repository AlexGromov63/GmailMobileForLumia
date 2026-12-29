# Gmail Mobile for Lumia

Bringing lightweight, fast Gmail back to Windows 10 Mobile! Gmail Mobile is a native UWP email client that connects directly to Gmail over IMAP/SMTP—no Google Cloud project, no third-party proxy, and no hosted service required. Just your Lumia and your inbox.

**Version** 1.2.0.0

## Status and requirements

- **Phone:** Windows 10 Mobile build **15063 or later**.
- **Build:** Windows, **Visual Studio 2017 15.9**, UWP workload, Windows SDK **10.0.16299.0**, and ARM .NET Native tools. **Release ARM** is the Lumia target.
- **Validation** — Earlier Release ARM builds were tested on a Lumia 830. Version 1.2 still needs a Windows build and device testing. The separate Release x86 startup issue in VMware remains open.

## Changes in 1.2

- **Find mail offline.** Tap Search on the bottom bar. Search matches names, addresses, subjects and previews across loaded Inbox tabs or within the selected folder. Combine terms with **Unread**. The app keeps the query in memory and clears it on a folder or account switch. Close search or press Back to return to the list.
- **Scan the list.** Read and unread rows share a fixed left edge. A slim accent line and bold text identify unread messages. Sender names use the space previously reserved for initials. Sent and Drafts show recipients. Missing previews no longer take up a line.
- **Read and review.** Tap the arrow beside the sender to copy the sender, recipients, subject or date. Page controls appear only for long text. Find **Save original** under **…**. Opening a message can fill in a preview when long headers used up the initial 8 KiB.
- **Compose safely.** Search and compose fields keep the phone theme during editing. An accent line marks the focused field. The editor shows the sending account and saves draft text locally after a short pause. Check the draft status before leaving. Attachments must be added again when reopening a draft. Use **… → Discard draft** to confirm removal of the local draft. Send waits for the selected files to finish loading.
- **Faster mailbox updates.** Load more takes priority over background tabs. Unchanged rows survive refresh. A mail event during reading queues a selected-first pass across categories on return. Confirmed read and move actions also update matching search results.
- **Manage accounts and alerts.** The active account has a text label. Find **Settings** under **…** on the mailbox toolbar. Notification privacy has its own section, with delivery status and notification tests available on demand.

- The themed reader preserves common Gmail composer fonts and sizes in text, links and nested formatting. Windows may substitute a font missing from the phone. For more complex typography, use **Original view**.
- Opening HTML mail avoids repeated scans of the rest of the document and copies fewer temporary strings. List previews skip font processing.

- Plain text and simple HTML open in the native reader with Segoe UI and the phone theme. Use **Original view** to see the sender’s HTML formatting. For most tables and images, the reader first shows text and then lays out the message with embedded styles. Automatic layout skips external stylesheets and web fonts. Scroll the text to stay in readable view. If the layout stalls for five seconds or the HTML exceeds 192 Ki characters, the reader keeps the native view. Select **Original view** to allow external stylesheet and font requests with a longer timeout. Normal image loading is unchanged.
- Detailed single-message notifications lead with the subject, followed by the sender and receiving account. If the subject is missing, the sender moves to the top. Grouped alerts show the count and newest message. Private mode keeps details hidden.
- Previews and the reader share character-set aliases and quoted-printable decoding. Preview selection skips named attachments and recognizes nested boundaries and LF-only mail.

- A refused IMAP connection keeps cached rows readable with an offline timestamp. The visible mailbox retries once after five seconds. IMAP connection setup has an eight-second budget. Refresh remains available while other tabs prefetch. A successful refresh wakes the active account’s waiting listener immediately.
- A temporary failure reading the saved sync position leaves the original state intact. The next successful check can still find new mail.
- Failed notifications retry from the earliest matching Inbox UID. Summaries count every matching message, even when only the newest 25 previews fit in the batch. One empty retry search gets a follow-up check before the pending batch is dropped.
- Scheduled checks rotate the first account so each gets a turn with the full time budget. A partial pass no longer advances the last fully successful check. Live socket checks still prioritize the active account.
- Confirmed read, Trash and Spam actions clear the matching single-message notification for that account.
- The mailbox uses a shorter title area, compact category buttons and closer message rows. The hidden carousel header takes one pixel on the standard Pivot template.
- Switching accounts or replacing the live listener gives Windows up to half a second to finish a canceled read before forcing the old socket closed.
- The five Inbox tabs stay in fixed positions. A single underline slides between them and snaps to the selected tab after resizing or navigating back. Swiping the message list still wraps between the first and last categories.

## Sign in

1. Turn on [2-Step Verification](https://myaccount.google.com/security) on your Google account.
2. Create a [Google app password](https://myaccount.google.com/apppasswords).
3. Sign in with your Gmail address and that app password—**never use your regular Google password**.

Credentials are stored securely in Windows PasswordVault. Note that some managed, Advanced Protection, and security-key-only accounts cannot use app passwords.

## What it can do (and current limits)

- **Multiple accounts & familiar folders:** Inbox, Sent, Drafts, Trash, Spam, and Gmail category tabs.
- **Smooth category navigation:** Tap an Inbox category or swipe in either direction. The [Pivot carousel](https://learn.microsoft.com/en-us/uwp/api/windows.ui.xaml.controls.pivot.isheaderitemscarouselenabled?view=winrt-26100) wraps between Forums and Primary, with a rounded indicator under the active tab.
- **Phone-friendly layout:** Message text aligns with the header at every window width. Full-width dividers stay separate from the pressed row.
- **Smart scroll restore:** Stepping back from a message returns you to the exact row you tapped (or your saved scroll offset if it disappeared). Manual refresh and account or folder switches reset the position.
- **Read, write & organize:** Read plain-text and HTML mail; send plain-text mail; reply, mark as read, move to Trash, and mark as spam.
- **Attachments:** Open or save received attachments, and send up to **5 attachments / 10 MB total**. Attachments are **not** saved in local compose drafts.
- **Live updates, alerts & tiles:** Near-real-time foreground updates, optional background checks, toast notifications, unread badge, and Live Tiles—with settings to control message previews and foreground popups.
- **Cycling Live Tiles:** Medium, wide, and large Live Tiles cycle through up to **five latest known Inbox messages** across saved accounts, showing subjects and body excerpts (one on medium, two on wide/large when available). Windows 11 Start has no Live Tiles. Unchanged checks leave the rotation running, and Windows controls the timing and order. Read messages stay eligible; the badge counts unread mail, and small tiles keep the app icon/badge.
- **Independent tile previews:** Previews are saved separately from toast delivery using mailbox previews and new-arrival sync (capped at an 8 KiB MIME prefix per message). On first sign-in, open the Inbox and let category previews load; fewer than five known messages means fewer entries. Bodies past the prefix or attachment-only messages may show "No preview." Turning off message details clears queued private previews and shows counts only.
- **Clean HTML previews** use the reader’s text converter for HTML and recognize common mislabeled or escaped markup. Cached rows are cleaned when read so offline mail stays available. A plain-text message that starts with an HTML block can be interpreted as formatted text. Save the original message to preserve the exact source.
- **Offline caching:** Per-account previews and opened messages are cached for offline reading (opened messages are capped at 25 MiB each / 100 MiB total; downloads have a 64 MiB safety limit).
- **Safe HTML rendering:** Scripts are disabled. Remote images and stylesheets may contact the sender's servers. Rendering uses EdgeHTML on the phone, so complex layouts may occasionally differ or need panning.

## Background notifications on Lumia

Gmail Mobile works hard to keep your Lumia alerted within seconds when Windows accepts the Gmail connection and wakes the device:

- During [EnteredBackground](https://learn.microsoft.com/en-us/windows/uwp/launch-resume/app-lifecycle), the app begins handing an established IMAP IDLE connection to Windows without waiting for another reply from Gmail. If Gmail already disconnected, it immediately attempts to reconnect.
- If the live reader takes longer than 750 ms to stop or has an incomplete response, the app replaces that connection. A failed early handoff gets another attempt during suspension within the remaining Windows deadline while drafts and mailbox state are saved. (Force-closing the app can interrupt this work.)
- On socket activity, Gmail Mobile [returns the listener to Windows](https://learn.microsoft.com/en-us/windows/apps/develop/networking/network-communications-in-the-background) before fetching the new mail on a separate connection—so a second arrival can still wake the app while the first fetch runs. Transient fetch errors get one retry after a second if the connection and background budget allow it.
- The listener renews after **10 minutes** of silence and checks for missed mail if no recent sync covered that window. Incoming activity pulls the next renewal forward to about **one minute** to recover interrupted fetches, empty post-arrival results, or pending notifications. Windows ultimately decides when to honor requested wake times.
- Each account submits its own notification before the next account starts syncing. Pending notifications are saved with the mailbox cursor so they can retry if interrupted. If a local message preview cannot be saved, tapping the toast still opens the right account's Inbox.
- Returning to the app refreshes the selected Inbox category even if the cache is recent or a background check already processed the message. If you're in the reader or Settings, the Inbox refreshes when you return. New messages appear at the top if you were already at the top; otherwise your scroll position is preserved.

**Background checks** cover all saved accounts using both periodic checks and a separate [InternetAvailable trigger](https://learn.microsoft.com/en-us/uwp/api/windows.applicationmodel.background.systemtriggertype?view=winrt-26100) to catch up when connectivity returns. If a device rejects that extra trigger, the periodic timer keeps running on its own. After a successful check of the active account, the app can restore a missing listener if Live connection is enabled and the socket task is still registered. Temporary network loss and battery saver leave that registration intact.

Only the active account holds a live connection. The 15-minute interval is the shortest scheduled fallback, and Windows may delay it. Devices that cannot wake for socket activity will pick up mail on the next background check or when the app reopens.

To get the best experience on your Lumia, turn on **Live connection**, **Background checks** (set to 15 minutes), and **Notifications** under **Mail updates**, allow Gmail Mobile to run in the background in battery settings, and enable its notifications in Windows. The foreground popup toggle only applies while the app is visible.

### After installing an update

Open Gmail Mobile once after updating. On the first foreground registration after a package change, the app [refreshes Windows background access](https://learn.microsoft.com/en-us/windows/uwp/launch-resume/create-and-register-an-inproc-background-task) and replaces each enabled mail task from the older package. Existing installs without version markers also refresh once. Later launches reuse matching registrations so timers keep their schedule. Rebuilding with the same identity and version does not count as an update.

In **Debug** or **DesktopDiagnostic** builds, **Settings → Delivery status and tests → Windows background access** shows the current policy (`AlwaysAllowed` and `AllowedSubjectToSystemPolicy` both allow registration). All three tasks—socket, periodic, and internet recovery—use Windows in-process activation.

## Helping test background delivery

In any build, tap **Settings → Delivery status and tests → Check mail delivery status**. The snapshot shows the latest handoff and wake outcomes, Windows notification policy, and each account’s sync and toast status. An asterisk marks the active account. Times are UTC. Tap again to refresh. “Submitted” means the app handed the notification to Windows. Check Action Center to verify display.

If the saved position is damaged, **Reset sync for the active account** appears. Confirming starts a new baseline and skips notifications for messages already present at that check. Mail stays in Gmail. A temporary read failure does not require a reset.

**Debug** and **DesktopDiagnostic** also show detailed registration information automatically.

Deploy once, launch from Start outside the debugger, and wait for the first Inbox sync (this sets your baseline and won't alert for existing mail). Then try:

1. Note the timestamps in **Settings → Delivery status and tests**, leave the Inbox open online, and minimize the window (repeat with a normal close). Send a message to the active account from another address, wait a minute, and reopen the delivery panel.
   - **Last socket handoff to Windows** advances when Windows accepts a connection during minimize, suspend, or recovery (`Never` until the first event). **Last handoff status** reports `OK`, `NoSession`, `Unavailable`, or the failing step and error code (a `Timeout.` prefix shows which step ran out of time, such as `Timeout.Reconnecting.Greeting`).
   - **Last network wake from Windows** logs incoming socket activity (including traffic unrelated to new mail).
   - **Last socket task** shows the trigger and its latest stage (`SocketActivity / Processed`, `Reconnected`, `CheckingMail`, `SyncFailed`, `ReconnectFailed`). A closed socket (`0x80000013`) during transfer keeps the registration intact and allows one replacement attempt.
   - **Last mail notification sent to Windows** advances on real mail toasts, including silent foreground ones (not the test button).
   - It's normal for the process to disappear between events—[Windows holds the socket and reactivates the app](https://learn.microsoft.com/en-us/windows/uwp/networking/network-communications-in-the-background). Failed registrations retry on the next launch or resume after a one-minute cooldown.
2. **Lumia lock-screen & recovery tests:**
   - Return to Start, lock the phone, and send two messages a minute apart. Confirm both alerts arrive before reopening the app (a burst may group into a summary) and that tapping opens the right account.
   - Leave the phone locked for 15+ minutes, then send another message to verify idle renewal.
   - Turn off Wi-Fi and mobile data, send a message from another device, restore internet, and leave the app in the background. *(Not yet tested on the Lumia 830—reports welcome!)* Compare **Last successful check after network recovery**, **Last successful periodic check**, **Last socket task**, and **Last mail notification sent to Windows**.
   - Repeat with the app closed normally, noting your OS build, power mode, connection type, and timestamps for any missed alert.
3. **Separate toast & timer checks:**
   - Use **Test notification in 30 seconds**, close the window, and watch the notification center (tests Windows delivery without contacting Gmail).
   - Enable **Background checks** at 15 minutes, close the app, and send fresh mail. [Windows schedules the first check 15–30 minutes after registration](https://learn.microsoft.com/en-us/windows/uwp/launch-resume/run-a-background-task-on-a-timer-) and may defer it.
   - To trigger a cold timer activation in VS 2017: run the deployed app once to register, stop debugging, enable **Do not launch, but debug my code when it starts** under Project Properties → Debug, press F5, and trigger **Debug Location → Lifecycle Events → GmailMobile.MailCheck** with a breakpoint in `App.OnBackgroundActivated`. Restore the launch setting afterward (see [Microsoft's background debugging guide](https://learn.microsoft.com/en-us/visualstudio/debugger/how-to-trigger-suspend-resume-and-background-events-for-windows-store-apps-in-visual-studio)).

## Get updates from GitHub

In **Settings → App updates**, tap **Check for updates**. This sends a single public request to GitHub when you ask. The app sends no Gmail credentials or message data. It does not poll GitHub on startup or during mail sync.

If a newer ARM bundle is available, tap **Download for Lumia** and open the downloaded file to confirm the update in Windows. **GitHub releases** also opens the release notes and installation files directly. A device running a higher test version such as 1.2.0.2 cannot normally install 1.2.0.0 as an in-place update. Removing the app can erase local drafts and settings.

For maintainers, publish the signed ARM bundle as a stable GitHub release marked latest. Use a simple tag like `v1.2.0.0` and the actual package version in the filename, e.g. `GmailMobile_1.2.0.0_arm.appxbundle`. The checker compares all four numbers in the filename with the installed package version. Keep the package identity and publisher unchanged.

## Test a pull request on a Lumia

After the portable checks pass on a PR to `main`, the Windows job builds **Gmail Mobile Preview** in Release ARM mode. Open the PR's **Checks** tab, follow the link to the GitHub Actions run, and download the **GmailMobile-PR-…-ARM** artifact from the run summary within 14 days.

Extract the archive. Only test code and certificates from a PR you trust. Use a test phone and account. Install the included public test certificate, then any required ARM dependencies, then the preview `.appxbundle`. The preview has a separate app identity and local data. Each build uses a fresh test certificate and keeps the source version, so replacing an older preview may require uninstalling that preview and trusting the new certificate.

The PR job builds a temporary copy with the hosted runner's Windows SDK 19041 and keeps the minimum OS at 15063. It uses no release signing key, creates no GitHub release and leaves the VS 2017 project on SDK 16299. To publish a stable update, build with the production identity and signing certificate using the steps below.

## Build and install

1. On Windows, open `src\UwpApp\GmailMobile.csproj` in VS 2017, restore packages, and select **Release | ARM**.
2. Keep the manifest identity and publisher (`CN=GmailMobile Lumia`) unchanged for updates. Create or reuse a matching signing certificate and package a **sideload** ARM bundle—or run from a VS 2017 Developer Command Prompt:

   ```bat
   powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Build-Release.ps1
   ```

   This builds and signs the bundle and exports the public certificate under `src\UwpApp\AppPackages`. Keep the private signing key out of the repository; the target device only needs the public certificate.
3. On the phone, enable Developer Mode, install/trust the `.cer`, then install the ARM dependencies and `.appxbundle`.

The project targets SDK 16299 with minimum OS 15063 and uses `Microsoft.NETCore.UniversalWindowsPlatform` 6.2.14 (don't add a separate CodePages package). `Properties\Default.rd.xml` must stay a **Content** item for .NET Native, and do not add the obsolete `ToastCapable` attribute to `uap:VisualElements`.

## Checks

Pull requests to `main` run both portable suites with .NET 8. You can also run them locally.

```sh
dotnet test tests/GmailMobile.Tests/GmailMobile.Tests.csproj
dotnet run --project tests/ReleaseChecks/ReleaseChecks.csproj
```

These use scripted servers and local Windows-platform substitutes—not live Gmail, real Windows background/socket infrastructure, XAML rendering, or .NET Native. For 1.2, verify category animation, long locked periods and offline recovery with a Release ARM build on a Lumia.

## Credits

Made with support from GLM 5.3 Flash, MiniMax M3.1 Flash, DeepSeek 4.1 Flash and Kimi k3.1 pro, and polished with GPT 6.3 Astra.
