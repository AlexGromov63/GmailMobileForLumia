# Gmail Mobile – Development Task List

## 1. Project & Build Setup
- [x] `CMakeLists.txt` in `src/core/` builds **GmailCore.dll** as a plain Win32 DLL (`VS_WINRT_COMPONENT FALSE`) — VS2017 compatible.
- [x] `src/UwpApp/GmailMobile.csproj` is a classic VS2017 UWP project (UAP, x86/x64/ARM, LangVersion 7.3, `Microsoft.NETCore.UniversalWindowsPlatform` 6.2.14).
- [x] Native DLL copied to output (`..\core\GmailCore.dll`).
- [x] MinVersion `10.0.15063.0` so Lumia 830 can install.
- [x] `.gitignore` for macOS/IDE/build outputs/secrets.

## 2. OAuth2 (C#) — Authorization Code + PKCE
- [x] `AuthService.InitializeAsync()` uses `WebAuthenticationBroker` with `response_type=code`, `code_challenge_method=S256`, `redirect_uri=http://localhost`.
- [x] Client ID: `73450510011-n55jvt6o8h83l49m2md5u5k73g4t2kch.apps.googleusercontent.com` (Desktop app; loopback allowed, no redirect-URI field needed).
- [x] Code exchanged at `https://oauth2.googleapis.com/token` with `code_verifier` (no client secret).
- [x] Access token stored in `ApplicationData.Current.LocalSettings`; set into native core via `AuthModule_SetToken`.
- [x] Sign-out clears token.
- [ ] Token refresh via `refresh_token` (`access_type=offline` requested).

## 3. Native API (C++ / WinHTTP)
- [x] `AuthModule_*` token functions.
- [x] `EmailFetcher_Fetch` — lists 10 messages, fetches each `format=metadata`, extracts **id/subject/from/snippet**, JSON-escaped array output.
- [x] `EmailFetcher_Delete` — DELETE `/messages/{id}`, expects 204.
- [x] `MessageComposer_Send` — builds MIME, base64url, POST `/messages/send`.
- [x] 401 detection returns `-10`.
- [ ] Full body fetch (`format=full` + payload decode) for detail view.

## 4. P/Invoke Layer (C#)
- [x] DllImports for all native functions + `CoTaskMemFree`.
- [x] Calls wrapped in `Task.Run` (no UI blocking, no CS1998).
- [x] JSON parsing via built-in `SimpleJson` (no System.Text.Json — incompatible with uap10.0.15063).

## 5. Models / Helpers
- [x] `Email` model (Id, From, To, Subject, Body, Timestamp, IsRead).
- [x] `EmailParser` — parses `id|subject|from|snippet` (legacy 2-field supported).
- [x] `SimpleJson` — string-array parser + `GetString`, full escape handling incl. `\uXXXX`.
- [x] `RelayCommand`.

## 6. ViewModels & Views
- [x] `MainPageViewModel` — inbox list, 60s auto-refresh, `LastError` display, delete-removal via `EmailDeleted` event.
- [x] `EmailDetailViewModel` — `SelectedEmail`, `DeleteEmailCommand`.
- [x] `ComposeEmailViewModel` — To/Subject/Body, `SendCommand`.
- [x] Navigation: MainPage select → EmailDetailPage (param), Compose button → ComposeEmailPage.
- [x] XAML bindings for list, detail (+Delete button), compose (+Send command).

## 7. Unit Tests
- [x] `tests/GmailMobile.Tests` (xUnit, net8.0): 10 tests — EmailParser (5) + SimpleJson (5). **All passing.**
- Run: `dotnet test tests/GmailMobile.Tests`

## 8. Packaging / Manifest
- [x] Valid UWP manifest: `mp:PhoneIdentity`, `Windows.Universal` 15063–19041, `Resources/x-generate`, `Logo`, capabilities `internetClient` + `privateNetworkClientServer`, `uap:VisualElements` with correctly-sized logos (50/150/44/310x150/620x300 splash).
- [x] Signed ARM package via VS **Project → Store → Create App Packages** (`src\UwpApp\AppPackages\...` → `.cer` then `.appx`).

## 9. Google Cloud Console checklist
- [x] Desktop OAuth client (new ID), Gmail API enabled, both test accounts added as Test users, `http://localhost` loopback auto-allowed.

## 10. Remaining / known gaps
- [ ] On-device smoke test (login → list → open → delete → send).
- [ ] Automatic re-auth on 401 / token refresh.
- [ ] Full message body in detail view.
- [ ] Real logo artwork (placeholders are valid-size solid color).
