# First release — 1.0.0

Source release; package manifest version 1.0.0.0.

All 19 portable/source check groups pass. The user confirmed Debug x86 and DesktopDiagnostic x86 work in VMware Fusion on Apple M4. The source now includes HTML-first email rendering with readable recovery, native Pivot navigation, mailbox pagination, qualified assets and account confirmation controls. These are source changes; a new Windows package has not been built or verified on the Lumia. Native Release x86 still has a separate unresolved failure in the VM.

## Latest source changes

- The heading shows the signed-in email address. English/Russian sign-out confirmation names the account, defaults to Cancel and preserves credentials and cached mail when dismissed.
- HTML uses one document wrapper and keeps sender layout, dimensions, CSS and stylesheet media restrictions. Readable content stays visible until the requested DOM is ready; initial blank-document events cannot switch the display. Navigation failures and a 20-second DOM timeout retain readable mode, which is also available from the command bar.
- Readable mode renders bounded image previews with retained numeric dimensions. Normal HTML serves embedded CID/Content-Location images as their MIME files finish decoding and uses the WebView's remote image loading/cache behavior.
- Native UWP Pivot handles category swipe animations and carousel navigation. Each category has its own virtualized list; inactive snapshots retain up to 100 compact previews. Load more uses batches of 25 with UID/UIDVALIDITY cursors and retry support.
- All 44 replacement PNG assets are packaged by resource family, including scale, targetsize and unplated variants. The manifest now maps SmallTile and LargeTile as well as the square, wide, splash and StoreLogo families.
- Base64 decoding uses a reusable byte buffer. Message downloads retain an initial 64 KiB preview and then fetch 256 KiB batches. HTML reads grow from a small buffer rather than allocating a fixed 4 MiB array.
- WebView readiness is recorded through the Loaded event rather than the unsupported IsLoaded property. Portable substitutes omit that property and exercise both Loaded/Load request orders. No Windows SDK, minimum OS or dependency upgrade was introduced.

See [reader behavior and limits](README.md#html-email-and-links) and [check scope](tests/ReleaseChecks/README.md). TASK.md and PROGRESS.md are ignored local working notes and are not distributed.

## Fixes from the review

- Sign-out and rejected credentials handle the Windows credential locker's empty-vault exception.
- Message pages use fixed UTF-16 ranges, preventing overlapping text after emoji cross a page boundary.
- MIME decoders exclude the delimiter's CRLF from attachments and validate transfer encodings before selecting an alternative.
- Temporary reader cleanup finishes before initial navigation and runs once per process.
- Returning to the mailbox after credential rejection refreshes authentication state immediately.
- Send stays disabled until draft restoration finishes; unauthenticated compose navigation is guarded.
- Mark-as-read reports missing authentication rather than falsely updating local read state.
- Explicit .NET Native runtime directives preserve application metadata for runtime XAML bindings.
- Empty, whitespace-only and malformed MIME alternatives leave later readable content available.
- IMAP folder discovery supports names returned as literals.
- Commands enforce their execution predicates.
- Cached message subjects, senders and dates update language locally without a mailbox download.
- The build defaults to Windows SDK 16299 and VS 2017 XAML targets for the documented phone toolchain.

Existing workspace edits were preserved, including code-page registration, the corrected IMAP call, MIME boundary detection and legacy test isolation.

## Release gates

1. Keep the chosen sideload identity `CN=GmailMobile Lumia` stable in `src/UwpApp/Package.appxmanifest`. Increment Version for updates. This publisher does not update installations with the earlier placeholder publisher.
2. In VS 2017, explicitly choose/create the matching certificate on the manifest Packaging tab. Keep its private key and password private and retain a protected backup.
3. Use VS 2017 15.9 with UWP/ARM tools and SDK 16299 to create a Release ARM sideload bundle. Alternatively run `scripts/Build-Release.ps1`: it reuses a valid full-subject match or creates a self-signed certificate on first setup; a thumbprint can pin the selection. It exports a public CER and never exports the private key. Resolve all build and .NET Native errors before distribution.
4. Install the resulting signed ARM bundle and dependencies on a Lumia running build 15063 or newer.
5. Verify saved sign-in, sign-out, revoked-password recovery, folder/category navigation, reading, attachment byte integrity, cancellation/retry/Back, local drafts, sending, recoverable Trash, localization, and low-memory operation. Also check the device acceptance cases below.

## Validation limits

The check program compiles actual services, models, localization, view models and both reader presenters under C# 7.3, then executes 19 groups against local Windows substitutes and scripted IMAP/SMTP replies. All groups passed. It also checks source syntax, project inclusion, XAML resources and localization. Coverage includes exact attachment bytes over seven chunk sizes, Unicode paging, reader progress/retry/cancellation/cleanup, HTML filtering and dimensions, streamed CID resources, blank-document readiness, both Loaded event orders, fallback image controls, UID pagination, separate Pivot data, asset dimensions, account subtitle and confirmed/cancelled sign-out.

The Windows substitutes make these checks portable; they do not establish that every API is available in the target SDK or that XAML will render correctly. A Windows build remains mandatory.
Run it with `dotnet run --project tests/ReleaseChecks/ReleaseChecks.csproj`; see [check scope](tests/ReleaseChecks/README.md). It adds no test-framework or NuGet package dependencies. The final checks supersede the initial static-only review.

Windows XAML rendering, TLS negotiation, native file pickers/launchers, live Gmail and .NET Native execution are not simulated. Windows build, signing and device acceptance remain the release builder's responsibility.

Build and packaging instructions: [README](README.md#building-the-package).

## Signing/build review

Retained the chosen publisher and automatic first-time certificate setup for sideloading. Fixed CN-only matching, selection of expired/unusable certificates, missing non-CA constraints in generated certificates, and absence of an explicit public-certificate export. The CLI now checks signing usages, prints the thumbprint, and overrides stale project PFX paths only for its invocation. It does not install trust certificates or export private keys.

README now includes the exact VS 2017 certificate, ARM packaging and phone deployment steps. This review checked script/configuration consistency and whitespace on macOS; Windows certificate operations, PowerShell execution and packaging were not run here.

## UAP dependency correction

Windows restore exposed that CodePages 8.0.0 is incompatible with the 15063 minimum. The first fix selected CodePages 4.3.0 (.NET Standard 1.3 assets); the downgrade warning follow-up below supersedes that selection. NuGet's compatibility engine confirmed the framework match. The .NET 8 functionality program uses its host provider and did not validate this dependency previously.

For a checkout with stale 8.0.0 restore data, close VS, delete the UWP project's `bin` and `obj` folders, reopen, restore NuGet packages, and rebuild Release ARM. Do not raise the minimum OS or remove code-page registration to bypass the errors.

## Build-warning follow-up

The CodePages 4.3.0 override introduced newer runtime dependencies into the pre-15138 UWP dependency group, producing the reported NU1605 warnings. Removed that override: Microsoft.NETCore.UniversalWindowsPlatform 6.2.14 already supplies CodePages 4.0.1 for the 15063 minimum. Startup registration stays enabled. No warning suppression or individual framework-package upgrades were added.

Changed the existing `Properties/Default.rd.xml` project item from None to Content so it reaches the package payload and is discovered by .NET Native. The source check now verifies the required Content item.

The project contains no Microsoft.UI.Xaml.Markup/WinUI reference. Its reported unresolved reference still needs verification in the Windows SDK/build environment. README documents SDK 16299/UWP workload repair and diagnostic logging; no modern WinUI dependency was added as a workaround.

At the dependency-review stage, NuGet's framework reducer confirmed the legacy dependency-group selection, project/static checks passed, and the then-current 15-group functionality/source suite passed. A complete dependency-only restore could not finish here because NuGet access failed/stalled, including after an approved retry. Windows restore, .NET Native execution and SDK reference resolution remain unverified.

## Reported native crash — unresolved

A Release x86 access violation in ntdll.dll has been reported on Windows, with an unspecified 150xx SDK used locally. Root cause is not identified. Debug-only startup traces, original navigation exceptions and Release PDBs now support diagnosis; these changes do not claim to fix the native fault. README contains the VS 2017 comparison and stack-collection steps. Debug x86 behavior, exact SDK/OS versions and the native call stack are needed before resolving this issue.

Debug comparison update: the user confirmed Debug x86 starts with minimum OS 15063 and target SDK 16299. The Release x86 crash still requires a native call stack and a clean-build confirmation. The clipped sign-in password link was independently corrected by removing its negative margin and wrapping its label; Windows rendering of the change remains to be checked.

Latest crash evidence includes `SyChpe32\ntdll.dll`, which makes x86 emulation on an ARM Windows host relevant, but does not establish causality. The Output log is not a call stack. Added **DesktopDiagnostic x86** as an optimized managed-runtime PC comparison with separate output; it does not change Release ARM or constitute a native-crash fix. The native EXE is a launcher, so its missing-symbol notice alone is inconclusive. Host details, actual native frames and the diagnostic run remain pending.

The user confirmed VMware Fusion on an Apple M4 Mac and reported that the Call Stack window is empty. The host therefore runs Windows on ARM with x86 emulation. The DesktopDiagnostic comparison is the next actionable test; the precise native fault and phone Release ARM behavior remain unresolved.

The checked-in default SDK target and manifest maximum are aligned with the user's confirmed 16299 target, while the minimum stays 15063. This avoids reintroducing an uninstalled 17763 SDK when transferring the diagnostic project to Windows; it is not claimed as a native-crash fix. Static XML checks confirmed the diagnostic/native configuration split and unchanged Release ARM packaging.

## Confirmed desktop workflow and remaining device verification

The user confirmed **DesktopDiagnostic x86 works**. Use that configuration for the current Windows-on-ARM VM workflow; it does not establish native Release ARM behavior on the Lumia or resolve the native x86 crash.

The reader prefers a readable HTML alternative, with native paging for plain text, oversized HTML, multiple readable sections and flattened forwarded messages. Only HTTP(S)/mailto links open externally. Unsupported CSS and resources can still differ from desktop clients; real-message acceptance remains pending.

Before distributing a new package, verify on Windows/Lumia:

- Restore and build with SDK 16299/minimum 15063, confirming the WebView Loaded compatibility fix compiles. Build and install a signed Release ARM bundle.
- Open previously blank emails and verify readable content remains visible during loading, HTML appears when ready, and Readable view recovers unsupported layouts with image previews.
- Compare real HTML newsletters, inline CID images, remote images, plain text, forwarded mail and long messages. Check image sizes, positions, failures, full-width divider, cancellation and file cleanup.
- Exercise native Pivot animations, taps, category wraparound, cached revisits and Load more beyond 25 messages. Check folder switching and back navigation.
- Check the account email after restore, sign-in and rejection. Dismiss sign-out using Cancel/Back and confirm mail remains; confirm sign-out and verify credentials are removed. Repeat in Russian.
- Inspect small, medium, wide and large tiles where supported, launcher/taskbar icons and the splash screen at the device's scale.
- Measure loading time, memory and temporary storage on the phone. Portable checks do not prove a device performance improvement.
