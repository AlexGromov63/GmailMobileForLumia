# First release — 1.0.0

Source release; package manifest version 1.0.0.0.

All 15 portable/source check groups pass. The user confirmed Debug x86 and DesktopDiagnostic x86 work in VMware Fusion on Apple M4. HTML email rendering, inert link display, plain-text preference in alternatives and the phone-oriented body pipeline are implemented. Native Release x86 still fails in that VM; phone Release ARM verification remains separate.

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
5. Verify saved sign-in, sign-out, revoked-password recovery, folder/category navigation, reading, attachment byte integrity, cancellation/retry/Back, local drafts, sending, recoverable Trash, localization, and low-memory operation. The detailed local checklist is in TASK.md.

## Validation limits

The final check program compiles actual services, models, localization, view models and the body presenter under C# 7.3 and executes 15 groups against local Windows substitutes and scripted IMAP/SMTP replies. All groups passed. The presenter is compiled against XAML substitutes rather than only syntax-parsed, which caught a real scope error that a syntax pass cannot see. It also checks source syntax, both directions of project inclusion, XAML resources and localization. Attachment checks compare exact output bytes across seven chunk sizes. Reader checks cover Unicode page reconstruction, progress, retry, cancellation, cleanup, localized image placeholders, link grouping and the pathological-page fallback.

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

Validation: NuGet's framework reducer confirmed the legacy dependency-group selection, project/static checks passed, and the updated 15-group functionality/source suite passed. A complete dependency-only restore could not finish here because NuGet access failed/stalled, including after an approved retry. Windows restore, .NET Native execution and SDK reference resolution remain unverified.

## Reported native crash — unresolved

A Release x86 access violation in ntdll.dll has been reported on Windows, with an unspecified 150xx SDK used locally. Root cause is not identified. Debug-only startup traces, original navigation exceptions and Release PDBs now support diagnosis; these changes do not claim to fix the native fault. README contains the VS 2017 comparison and stack-collection steps. Debug x86 behavior, exact SDK/OS versions and the native call stack are needed before resolving this issue.

Debug comparison update: the user confirmed Debug x86 starts with minimum OS 15063 and target SDK 16299. The Release x86 crash still requires a native call stack and a clean-build confirmation. The clipped sign-in password link was independently corrected by removing its negative margin and wrapping its label; Windows rendering of the change remains to be checked.

Latest crash evidence includes `SyChpe32\ntdll.dll`, which makes x86 emulation on an ARM Windows host relevant, but does not establish causality. The Output log is not a call stack. Added **DesktopDiagnostic x86** as an optimized managed-runtime PC comparison with separate output; it does not change Release ARM or constitute a native-crash fix. The native EXE is a launcher, so its missing-symbol notice alone is inconclusive. Host details, actual native frames and the diagnostic run remain pending.

The user confirmed VMware Fusion on an Apple M4 Mac and reported that the Call Stack window is empty. The host therefore runs Windows on ARM with x86 emulation. The DesktopDiagnostic comparison is the next actionable test; the precise native fault and phone Release ARM behavior remain unresolved.

The checked-in default SDK target and manifest maximum are aligned with the user's confirmed 16299 target, while the minimum stays 15063. This avoids reintroducing an uninstalled 17763 SDK when transferring the diagnostic project to Windows; it is not claimed as a native-crash fix. Static XML checks confirmed the diagnostic/native configuration split and unchanged Release ARM packaging.

## Confirmed desktop workflow and remaining device verification

The user confirmed **DesktopDiagnostic x86 works**. Use that configuration for the current Windows-on-ARM VM workflow; it does not establish native Release ARM behavior on the Lumia or resolve the native x86 crash.

HTML mail or link presentation is implemented, not queued: [TASK.md](TASK.md#html-email-rendering-and-link-display) records the completed reader work and the remaining phone acceptance criteria. The reader converts plain and HTML bodies while the message streams, prefers a plain alternative when one exists, keeps ordinary `<angle-bracketed>` text intact, and makes only `http(s)`/`mailto` targets clickable. Treatment as release-verified still requires opening real plain, HTML, multipart and long messages on the Lumia in Release ARM.
