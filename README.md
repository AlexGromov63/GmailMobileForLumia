# GmailMobileForLumia

A lightweight Gmail client for **Windows 10 Mobile (Lumia)** and UWP desktop.
C# UWP frontend (`TargetPlatformMinVersion 10.0.15063.0`) + native C++ Win32 DLL
(`GmailCore.dll`, WinHttp) invoked via P/Invoke.

Features: Google sign-in (OAuth 2.0 + PKCE, tokens in PasswordVault with auto-refresh),
inbox/sent/drafts/trash listing with full decoded bodies, compose/send, delete,
hardware Back navigation, compose draft persistence.

## API credentials (required)

You need a **Google Cloud Console "Desktop app" OAuth 2.0 client** (client ID + client secret),
with the **Gmail API enabled**, scope `https://mail.google.com/`, redirect URI
`gmailmobile://oauth2callback`, and your Gmail address added to **Test users**.

Store the credentials in **`src/UwpApp/Services/OAuthCredentials.cs`**
(copy `OAuthCredentials.sample.cs` and fill in your values):

```csharp
internal static class OAuthCredentials
{
    public const string ClientId = "YOUR_CLIENT_ID.apps.googleusercontent.com";
    public const string ClientSecret = "YOUR_CLIENT_SECRET";
}
```

This file is **git-ignored — never commit it**. The csproj compiles it when present
and falls back to the sample otherwise. No other API keys are used.

## Build (Visual Studio 2017)

Prerequisites: VS 2017 15.7+ (15.9 recommended), C++ + UWP workloads, Windows 10 SDK.

```bat
:: 1. Native core -> src/core/bin/<Arch>/<Config>/GmailCore.dll (ARM, x86, x64)
cd src\core
build_gmailcore.bat

:: 2. Restore + build the app (or open the csproj in VS, Release | ARM)
cd ..\UwpApp
msbuild GmailMobile.csproj /t:Restore /p:Platform=ARM
msbuild GmailMobile.csproj /p:Configuration=Release /p:Platform=ARM
```

Then **Project → Store → Create App Packages… → sideloading → ARM** to produce the
`.appxbundle` in `AppPackages\`.

## Sideload to a Lumia

1. Phone: *Settings → Update & Security → For developers →* **Developer Mode**.
2. Install the generated `.cer` (if self-signed), then install the `.appxbundle`
   via **Device Portal** (*Apps → Install*, include dependencies) or
   `WinAppDeployCmd install -file <bundle> -ip <phone-ip>`.
3. Launch → **Sign In** with your test-user Gmail.

## Tests

```bat
dotnet test tests\GmailMobile.Tests
```
