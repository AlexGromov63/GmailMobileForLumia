# Portable functionality checks

Run from the source checkout with the .NET 8 SDK:

```sh
dotnet run --project tests/ReleaseChecks/ReleaseChecks.csproj
```

After the first restore, `--no-restore` can be added. The latest run passed all **19 groups**. Failures produce a nonzero exit code.

This standalone console program has no test-framework or NuGet package dependencies. It compiles the shipping mail services, reader, models, localization, commands, view models and both native/HTML body presenters with C# 7.3 enabled. Roslyn from the installed SDK also parses every application C# file, including the Windows-only pages.

The checks cover:

- Streaming MIME across seven chunk sizes, exact attachment bytes, character sets, alternate-body recovery, buffered Base64 and malformed padding.
- Unicode paging, progressive reading, retry/cancellation, original preservation, temporary-file cleanup and stale-folder removal.
- HTML layout/dimension retention, filtering, print/template/noscript handling, progressive CID resources, local-stream origin restrictions, readable image previews and safe links.
- Deferred WebView navigation, both Loaded/Load request orders, initial about:blank suppression, readiness notifications and readable fallback. The substitutes intentionally omit IsLoaded to catch the reported SDK mismatch.
- Scripted IMAP/SMTP operations, folder discovery, UID/UIDVALIDITY pagination, load-more retries, category cycling and independent bounded Pivot data.
- Account restoration/rejection, the account subtitle, sign-out confirmation/cancellation, credential retention/removal, compose state and offline localization.
- Source/project inclusion, XAML resources/string bindings, native Pivot markup, qualified asset-family references and the dimensions of all 44 PNG variants.

`PlatformSubstitutes.cs` supplies local storage, a credential locker, scripted sockets and small XAML/WebView/dialog substitutes. No real Gmail account or network is used. Dialog choices and lifecycle events are simulated; the tests do not render HTML or animate a real Pivot.

A passing portable run does not prove target-SDK API compatibility. The substitutes are deliberately small and may miss a Windows-only API mismatch; Windows restore/build is still required. TLS/certificate negotiation, EdgeHTML visual output, image latency, native file pickers/launchers, PRI asset selection, signing and .NET Native execution are not emulated. Verify those on Windows and the Lumia before distribution.

The .NET 8 host supplies its own code-page provider. These checks do not restore the UWP dependency graph. The app uses the CodePages 4.0.1 dependency supplied by Microsoft.NETCore.UniversalWindowsPlatform 6.2.14 for minimum OS 15063, without a separate version override.

The checks remain separate from the UWP build and add no dependencies to the app. TASK.md and PROGRESS.md are local ignored notes; public build and device acceptance steps are in [README](../../README.md) and [release notes](../../RELEASE.md).
