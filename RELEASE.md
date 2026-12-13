# Release handoff

The managed UWP source and final functionality review is complete; all 14 executable check groups pass. This is a release candidate in source; a signed, device-verified package is still pending.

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
- The build defaults to Windows SDK 17763 and VS 2017 XAML targets for the documented phone toolchain.

Existing workspace edits were preserved, including code-page registration, the corrected IMAP call, MIME boundary detection and legacy test isolation.

## Release gates

1. Set the real Publisher and PublisherDisplayName in `src/UwpApp/Package.appxmanifest`. Keep the package identity stable for updates.
2. Install the matching signing certificate, including its private key, in the build user's certificate store. Do not commit the private key.
3. On Windows with the VS 2017 15.9 UWP/ARM tools and SDK 17763, invoke `scripts/Build-Release.ps1` with the certificate thumbprint. Resolve all build and .NET Native errors before distribution.
4. Install the resulting signed ARM bundle and dependencies on a Lumia running build 15063 or newer.
5. Verify saved sign-in, sign-out, revoked-password recovery, folder/category navigation, reading, attachment byte integrity, cancellation/retry/Back, local drafts, sending, recoverable Trash, localization, and low-memory operation. The detailed local checklist is in TASK.md.

## Validation limits

The final check program compiles actual services, models, localization and view models under C# 7.3 and executes 14 groups against local Windows substitutes and scripted IMAP/SMTP replies. All groups passed. It also checks source syntax, project references, XAML resources and localization. Attachment checks compare exact output bytes across seven chunk sizes. Reader checks cover Unicode page reconstruction, progress, retry, cancellation and cleanup.

Run it with `dotnet run --project tests/ReleaseChecks/ReleaseChecks.csproj`; see [check scope](tests/ReleaseChecks/README.md). It adds no test-framework or NuGet package dependencies. The final checks supersede the initial static-only review.

Windows XAML rendering, TLS negotiation, native file pickers/launchers, live Gmail and .NET Native execution are not simulated. Windows build, signing and device acceptance remain the release builder's responsibility.

Build and packaging instructions: [README](README.md#building-the-package).
