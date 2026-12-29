# Portable functionality checks

Run from the source checkout with the .NET 8 SDK:

```sh
dotnet run --project tests/ReleaseChecks/ReleaseChecks.csproj
```

After the first restore, `--no-restore` can be added. The current run passes all **150/150** groups against the `1.2.0.0` manifest version (publisher `CN=GmailMobile Lumia`), including the Goal D manifest assertion. Failures produce a nonzero exit code.

This standalone console program has no test-framework or NuGet package dependencies. It compiles the shipping mail services, reader, models, localization, commands, view models and the compact Pivot and both native/HTML body presenters with C# 7.3 enabled. Roslyn from the installed SDK also parses every application C# file, including the Windows-only pages.

The checks cover the following areas.

- A fixed unread marker, the focus state of the editor template, the first HTML layout without linked stylesheets, delayed WebView creation, late callbacks after timeout and readable-first handling of large newsletters.

- Search and unread filtering across loaded categories, multilingual names, reply addresses, duplicate removal and account boundaries.
- Header-only preview recovery, stable row reuse, single-page reading, user paging during prefetch, hidden category changes and durable removal after Trash.
- Attachment preparation before Send, refusal to replace a valid draft with an oversized one and source checks for autosave, discard and settings controls.

- Mislabeled or escaped HTML, quoted-printable folds across hex escapes, nested multipart boundary prefixes, attachment exclusion and offline preview repair.
- Gmail font faces and sizes across MIME chunks, nested CSS, links, paged records, line heights and original HTML.
- Themed native text, optional original HTML, tracking pixel handling, subject-first alerts, missing subjects and summaries in descending UID order.
- Streaming MIME across seven chunk sizes, exact attachment bytes, character sets, alternate-body recovery, buffered Base64, sanitize-first malformed/truncated previews and malformed padding.
- Unicode paging, progressive reading, retry/cancellation, original preservation, temporary-file cleanup and stale-folder removal.
- HTML layout/dimension retention, filtering, print/template/noscript handling, progressive CID resources, local-stream origin restrictions, readable image previews, safe links and native WinRT `IInputStream` resources (no managed wrapper that breaks white-reader interop).
- Deferred WebView navigation, both Loaded/Load request orders, initial about:blank suppression, readiness notifications and readable fallback. The substitutes intentionally omit IsLoaded to catch the reported SDK mismatch.
- Scripted IMAP/SMTP operations, folder discovery, streamed multi-megabyte SEARCH responses, UID/UIDVALIDITY pagination, load-more retries, category cycling and independent bounded Pivot data.
- Category header selection on startup, wraparound in both directions, rapid switching, returning from a folder, carousel sizing and compact phone padding. The fixed indicator is checked for centering across viewport widths and rapid wraparound. Release exposes diagnostics on demand. Debug and DesktopDiagnostic also subscribe to automatic updates.
- Cold vault restore without duplicate loads, IMAP refusal with a cached Inbox, automatic recovery and bounded retry after repeated failure. A successful mailbox fetch interrupts the matching foreground listener’s reconnect delay.
- Cursor read failure, invalid data repair, retry after an empty search, sparse batches larger than 25, repeated toast failures across restarts, scoped dismissal and rotating scheduled checks with partial failures.
- SMTP account binding and delivery-unknown handling; attachment count/read checks and multipart MIME with exact binary bytes, encoded filenames and 76-column Base64.
- Mail-update settings defaults, persistence, validation, independent Live-connection/timer toggles and string parity.
- Multiple saved accounts: PasswordVault migration, durable vault tombstones/sign-out markers preventing removed credentials from returning, add/duplicate update, switch, remove/sign-out fallback, wrong-account isolation and account picker/UI flows. Account-scoped caches, sync state, notifications and purge.
- Bottom Account dialog: one-shot action capture after closure, single-dialog rule with no nested `ContentDialog`, in-flight mailbox loads preserved on add cancel/failure and durable sign-out failure, restarted after successful transitions, and account errors remaining until a later successful refresh resolves them.
- Incremental sync: STATUS parsing, first-run baseline, bounded new-UID header fetches, UIDVALIDITY reset, restart dedupe, shared gate, burst coalescing, active-only scope and sequential all-account timer runs.
- Package update access refresh, timer, internet recovery and socket registration replacement, same-version reuse and policy denial after upgrade.
- Background TimeTrigger registration/interval changes/denied access, sign-in re-ensure after account activation and deferral/cancellation; foreground IMAP IDLE capability/protocol, keepalive re-IDLE, reconnect backoff, no-IDLE app-open status fallback and account-switch invalidation. Restoring the window refreshes recent mail even without a queued event, replaces stalled reads, coalesces visibility callbacks, and preserves the selected category. A new first message replaces the old top anchor only when the list was already at the top. Live completions use a UI-captured dispatcher, coalesce/reject stale-account events, and update a hidden cached `MainPage` without I/O until activation.
- Offline startup and recovery through InternetAvailable, independent timer fallback when the recovery trigger is unsupported, recovery timestamps, transient vault and IMAP failures, per-account toast timing, malformed header text and Inbox activation when the preview cache fails.
- Silent or stalled IDLE renewal, arrivals buffered alongside the IDLE prompt, early mailbox activity followed by an empty search, one transient retry within the wake deadline and replay after foreground interruption.
- Notification recovery after a split IMAP response, network loss during suspension, a timed-out Gmail greeting, a timer wake with no listener, overlapping socket activations during a slow fetch, merged callers with different cancellation deadlines, a failed fetch with no further arrivals, repeated traffic before renewal, interruption between saving a UID and submitting the toast, and large multibyte launch previews.
- Optional socket broker: registration retry after cooldown, wake/DoNotWake fallback, trigger-only activation, delayed wakes after reconnect, detached read/write streams, stalled read cancellation on minimize followed by a simulated mail wake, repeated handoff without Gmail renewal replies, simulated RO_E_CLOSED at suspension and after the first of two consecutive arrivals, suspended reconnect through simulated arrival and toast submission, exact IDLE ownership transfer/reclaim, suspension/resume, SocketActivity/KeepAliveTimerExpired/SocketClosed activation handling, foreground handback, concurrent/cold ownership, stale-account discard, disable/sign-out disposal and registration retention across power and network changes.
- Persistent preview cache: exact Gmail-order newest-25 rows, account/folder/category isolation, first-page cursor and stale/offline restart, atomic writes/corruption recovery, dirty-event coalescing/selection priority, UIDVALIDITY/deletion/account purge, global clear failure reporting and scroll/deactivation bounds.
- Opened-message cache: offline hit and progressive raw/attachment replay, integrity/corruption/partial-download rejection, 25 MiB per-message and 100 MiB global LRU limits, eviction preserving previews, Trash/UIDVALIDITY/account purge and index recovery.
- Live tile/badge aggregate and private modes, zero/signed-out clear, XML escaping and account purge; single/summary toast content, foreground `SuppressPopup`, notifications-off/system-disabled behavior; cold/warm activation routing and malformed/stale/wrong-account/missing fallback; shared normal-launch/toast delivery startup and Goal D/E wiring, manifest and source checks.
- Category collection identity, sequential bounded prefetch/cancellation, scroll-anchor lifecycle and safe visual-tree guard checks.
- Account restoration/rejection, the account subtitle, sign-out confirmation/cancellation, credential retention/removal, compose state and offline localization.
- Source/project inclusion, XAML resources/string bindings, native Pivot markup, qualified asset-family references and the dimensions of all 44 PNG variants.

`PlatformSubstitutes.cs` supplies local storage, a credential locker, scripted sockets and small XAML/WebView/dialog/background/socket-activity/notification substitutes. No real Gmail account, network, Windows shell, Windows background/socket infrastructure, XAML rendering or .NET Native execution is used. Dialog choices and lifecycle events are simulated; the tests do not render HTML or animate a real Pivot.

A passing portable run does not prove target-SDK API compatibility. The substitutes are deliberately small and may miss a Windows-only API mismatch; a clean Windows VS 2017 SDK 16299/minimum 15063 Release ARM .NET Native restore/build/sign/install is still mandatory. TLS/certificate negotiation, EdgeHTML visual output, reader HTML/remote/CID images, native file pickers/launchers, PRI asset selection, signing and .NET Native execution are not emulated. Verify those on Windows and the Lumia before distribution; Release ARM build/sign/install, real Gmail IDLE, TimeTrigger, InternetAvailable and SocketActivity, toast/tile cold/warm activation, account dialog cancellation/failure during an active load, reader HTML/images, category scrolling, English/Russian layout, memory and battery remain unverified gates. No Windows build, signed package, live Gmail session or Lumia verification is claimed here.

The .NET 8 host supplies its own code-page provider. These checks do not restore the UWP dependency graph. The app uses the CodePages 4.0.1 dependency supplied by Microsoft.NETCore.UniversalWindowsPlatform 6.2.14 for minimum OS 15063, without a separate version override.

The checks remain separate from the UWP build and add no dependencies to the app. TASK.md and PROGRESS.md are local ignored notes; public build and device acceptance steps are in [README](../../README.md).

## Category and Settings checks on Windows

1. Start in the Inbox. Confirm the underline appears under Primary immediately. Swipe back to Forums, then forward to Primary. Tap another category, swipe several times and return from Settings. Check that the tabs stay fixed, the line slides to the visible category and the selected tab survives rotation. Repeat with animations disabled and with Russian labels.
2. On a narrow Lumia screen, compare read and unread rows in the Inbox and Sent. Check that the unread marker stays visible and the text has more room. Resize the desktop window across 480 effective pixels and check that the text stays aligned with the header. Confirm the separator stays still when hovering over or pressing a row.
3. In Release, open … → Settings → Delivery status and tests. Check that both notification test buttons work. Tap Check mail delivery status and verify the redacted snapshot, then return after a sync and check again. Repeat in Debug or DesktopDiagnostic and check that registration details and timestamps appear.
