# Final functionality checks

Run from the source checkout with the .NET 8 SDK:

```sh
dotnet run --project tests/ReleaseChecks/ReleaseChecks.csproj
```

This standalone console program has no test-framework or NuGet package dependencies. It links the actual shipping mail services, reader, models, localization, commands and view models with C# 7.3 enabled. Roslyn from the installed SDK also parses every application C# file, including the Windows-only pages.

The checks exercise MIME over seven chunk sizes, exact attachment bytes, alternate-body recovery, Unicode paging, reader progress/cancellation/retry/cleanup, scripted IMAP and SMTP conversations, credentials, compose state, mailbox navigation and offline localization. Failures produce a nonzero exit code.

`PlatformSubstitutes.cs` supplies local storage, a credential locker and scripted sockets. No real Gmail account or network is used. The checks do not emulate Windows XAML rendering, TLS/certificate negotiation, .NET Native compilation or Windows pickers/launchers. They are separate from the UWP build and do not change its dependencies.

The .NET 8 host supplies its own code-page provider. These checks do not restore the UWP dependency graph or establish compatibility of app package versions with the UWP minimum OS. The shipping project uses the CodePages 4.0.1 dependency supplied by the UWP package for its 15063 minimum, without a separate version override.
