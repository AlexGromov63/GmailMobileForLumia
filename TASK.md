# GmailMobileForLumia — Implementation Tasks

## Phase 1: Native Core & Build System (`GmailCore`) — COMPLETE
- [x] Update `CMakeLists.txt` and `build_gmailcore.bat` to build `GmailCore.dll` for `ARM`, `x86`, and `x64` (UWP/Windows 10 SDK `10.0.15063.0` compatible) and wire per-platform output paths in `GmailMobile.csproj`.
- [x] Ensure `extern "C" __declspec(dllexport)` is consistent on all exported functions (`AuthModule_*`, `EmailFetcher_*`, `MessageComposer_*`).
- [x] Protect `g_token` in `AuthModule.cpp` with a `std::mutex` and copy tokens safely when used in `WinHttp` requests (`AuthModule_GetTokenCopy`).
- [x] Replace `std::wstring(s.begin(), s.end())` in `EmailFetcher.cpp` with UTF-8 `MultiByteToWideChar(CP_UTF8, ...)`.
- [x] Upgrade `EmailFetcher.cpp` to return structured JSON objects (id, threadId, subject, from, to, date, snippet, decoded body, isRead, internalDate) instead of pipe-delimited strings; added `EmailFetcher_GetMessage` with full payload fetch + Base64URL MIME decoder (text/plain + text/html parts).
- [x] Fix `MessageComposer.cpp`: added `Content-Type: application/json` header, strips `\r`/`\n` from `To` and `Subject`, UTF-8 MIME encoding (`Content-Transfer-Encoding: base64` + RFC 2047 encoded-word subjects), and returns HTTP/API error details via `outError`.

## Phase 2: OAuth 2.0 & Token Persistence (`AuthService.cs` & `App.xaml.cs`) — COMPLETE
- [x] Implement UWP / Windows 10 Mobile compatible Google OAuth 2.0 flow with PKCE (`S256`) and protocol activation (`OnActivated` in `App.xaml.cs` + `Package.appxmanifest` protocol declaration for `gmailmobile://oauth2callback`).
- [x] Parse `access_token`, `refresh_token`, and `expires_in` from the token endpoint response and store them securely in `Windows.Security.Credentials.PasswordVault`.
- [x] Implement automatic token refresh before expiry and on HTTP `401` responses (single refresh + retry in `EmailService`), plus thread-safe initialization gating (`SemaphoreSlim`) in `AuthService.InitializeAsync()`.
- [x] Fix OAuth callback URI parsing to safely handle `?error=` parameters and `=` characters inside parameter values.

## Phase 3: C# Service & Helper Layer (`Services/*`, `Helpers/*`, `Models/*`) — COMPLETE
- [x] Fix `EmailService.cs` P/Invoke signatures: removed the `Cdecl` `CoTaskMemFree` import in favor of `Marshal.FreeCoTaskMem`, decode native buffers as UTF-8, and throw descriptive `GmailCoreException`s when native calls fail.
- [x] Make `SimpleJson.cs` thread-safe (removed the shared static `StringBuilder`; locals only) and added a recursive-descent JSON parser for structured email objects.
- [x] Populate `To`, `Timestamp`, and `IsRead` (plus `ThreadId`/`Snippet`) on `GmailMobile.Models.Email` via `EmailParser`.
- [x] Marshal `EmailService.EmailDeleted` onto the UI thread (`CoreDispatcher` captured at subscription).

## Phase 4: Views, ViewModels & Lumia Mobile UX (`Views/*`, `ViewModels/*`, `App.xaml.cs`) — COMPLETE
- [x] **MainPage / MainPageViewModel:**
  - [x] Fixed `LastError` with `OnPropertyChanged()`, added `IsLoading` (`ProgressRing`), and prevented overlapping timer ticks (`Interlocked` guard).
  - [x] Only replace `Emails` after a successful fetch; cached items stay visible on transient network errors.
  - [x] Added manual Refresh, Sign-In/Sign-Out, and Folder/Label selection (`INBOX`, `SENT`, `DRAFTS`, `TRASH`); removed the unused `EmailListViewModel`.
- [x] **EmailDetailPage / EmailDetailViewModel:**
  - [x] Fixed XAML binding using `<Run>` elements (`From:`, `To:`, date).
  - [x] `DeleteEmailCommand.RaiseCanExecuteChanged()` in the `SelectedEmail` setter, UI disabled while deleting, deletion errors shown, navigate back on success only.
- [x] **ComposeEmailPage / ComposeEmailViewModel:**
  - [x] Implemented `INotifyPropertyChanged` and `SendCommand.RaiseCanExecuteChanged()` on `To`/`Subject` changes.
  - [x] `RichEditBox` body synchronized on `TextChanged`; single send path via `SendCommand`; inputs disabled while sending; send errors displayed; `Frame.GoBack()` only when `SendEmailAsync` returns `true`.
- [x] **App Lifecycle & Lumia Navigation (`App.xaml.cs`):**
  - [x] Registered `SystemNavigationManager.GetForCurrentView().BackRequested` and `AppViewBackButtonVisibility` updates on frame navigation (hardware/on-screen Back works on all pages).
  - [x] Save/restore compose draft state in `OnSuspending` / page load.

## Phase 5: Verification on Windows 10 Mobile — PENDING (requires Windows + device)
- [ ] Build `ARM` Release appxbundle and verify `GmailCore.dll` loads on a Lumia device without `BadImageFormatException` or missing runtime DLLs.
- [ ] Verify end-to-end flow on Lumia: Sign-in -> Token persistence across restart -> Inbox load -> Open full email -> Compose & Send -> Delete -> Back navigation.
