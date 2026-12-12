# GmailMobileForLumia — Project Audit & Progress Tracker

## Current Status
- **Architecture:** UWP C# frontend (`TargetPlatformMinVersion` `10.0.15063.0`, `TargetPlatformVersion` `10.0.19041.0`) calling a native C++ Win32 DLL (`GmailCore.dll`) over P/Invoke (`WinHttp`).
- **Overall State:** Feature-complete implementation. All previously known blockers (ARM packaging, OAuth persistence/refresh, UTF-8/MIME handling, JSON serialization, UI command bindings, mobile lifecycle) have been fixed. Remaining work is on-device verification (Phase 5 in TASK.md).

## Completed / Working Baseline
- [x] Basic UWP project structure (`Views`, `ViewModels`, `Services`, `Helpers`, `Models`) and MVVM scaffolding.
- [x] Native C++ `WinHttp` wrappers for listing/fetching Gmail messages, deleting messages, and sending MIME messages.
- [x] PKCE (`S256`) authorization code exchange in `AuthService.cs`.
- [x] Custom `SimpleJson` helper for `uap10.0.15063` compatibility without `System.Text.Json`.

## Fixes Completed

### 1. Native Build & Lumia ARM Packaging
- [x] `build_gmailcore.bat` now builds **ARM**, **x86**, and **x64** (default: all three, Release) with per-arch build/output directories (`src/core/bin/<Arch>/<Config>/GmailCore.dll`).
- [x] `CMakeLists.txt` targets Windows 10 SDK `10.0.15063.0`, links `WinHttp`, and outputs per-platform binaries for the VS generator.
- [x] `GmailMobile.csproj` packages the `$(Platform)`-matching `GmailCore.dll` (ARM/x86/x64) so there are no `BadImageFormatException` / missing-DLL errors on device.
- [x] `EmailFetcher_Delete` (and every other export) now has explicit `extern "C" __declspec(dllexport)` on both declaration and definition.
- [x] `g_token` in `AuthModule.cpp` is protected by `std::mutex`; new `AuthModule_GetTokenCopy` API copies the token under the lock so `EmailFetcher` / `MessageComposer` never hold an unsynchronized `g_token.c_str()` pointer. `AuthModule_GetToken` returns a `CoTaskMemAlloc`'d copy.

### 2. Authentication & Token Lifecycle (`AuthService.cs` / `App.xaml.cs`)
- [x] Replaced `http://localhost` with the custom protocol redirect `gmailmobile://oauth2callback`, declared in `Package.appxmanifest` (`windows.protocol` extension) and handled in `App.xaml.cs` `OnActivated` (also works via `WebAuthenticationBroker` with the same callback URI).
- [x] `access_token`, `refresh_token`, and `expires_in` are parsed; credentials (incl. absolute expiry) are stored in `Windows.Security.Credentials.PasswordVault` (resource `GmailMobile`), never in `LocalSettings`.
- [x] Automatic refresh before expiry (60s skew) via `GetValidAccessTokenAsync`/`InitializeAsync`, plus one refresh-and-retry on HTTP 401 (`EmailService.WithAuthRetry`, native code `-401`).
- [x] `InitializeAsync()` and all token mutations are guarded by a `SemaphoreSlim`; `SignOut()` clears all vault entries and the native token.
- [x] Callback parsing (`ParseCallbackParameters`) handles `?error=`/`error_description`, empty values, and values containing `=` (`Split('=', 2)`) without `IndexOutOfRangeException`.

### 3. Gmail API, Serialization & Marshaling
- [x] `EmailService.cs` no longer P/Invokes `CoTaskMemFree`; uses `Marshal.FreeCoTaskMem`. Native strings are decoded as UTF-8 (byte-wise read + `Encoding.UTF8`), and all string arguments are marshaled as null-terminated UTF-8 byte arrays.
- [x] Non-zero native return codes surface as descriptive `GmailCoreException`s (including HTTP status mapping); no silent empty lists. Send failures expose details via `EmailService.LastSendError`.
- [x] `EmailFetcher.cpp` uses `MultiByteToWideChar(CP_UTF8)` for UTF-8→UTF-16 and fetches `format=full` payloads with recursive MIME part walking and Base64URL decoding (`text/plain` preferred, `text/html` fallback).
- [x] Pipe-delimited serialization replaced with structured JSON objects: `id`, `threadId`, `subject`, `from`, `to`, `date`, `snippet`, `body`, `isRead`, `internalDate`. Added `EmailFetcher_GetMessage` and label-filtered listing (`INBOX`/`SENT`/`DRAFTS`/`TRASH`).
- [x] `SimpleJson.cs` shared static `StringBuilder` removed (all state is local → thread-safe under `Task.Run`); added a recursive-descent parser (`ParseValue`/`ParseObject`/`ParseArray`) and `GetInt`. Legacy `ParseStringArray`/`GetString` behavior preserved (unit tests still apply).
- [x] `EmailParser.cs` parses the JSON objects into `Email` (`Id`, `ThreadId`, `From`, `To`, `Subject`, `Snippet`, `Body`, `Timestamp` from `internalDate`/`Date`, `IsRead`); legacy pipe format still supported.
- [x] `MessageComposer.cpp` sends `Content-Type: application/json`, strips `\r`/`\n` from `To`/`Subject` (header-injection fix), RFC 2047 encodes non-ASCII subjects (`=?UTF-8?B?...?=`), base64-encodes the UTF-8 body (76-column wrap) instead of invalid `7bit`, and returns HTTP status + API error details via `outError`.

### 4. UI & ViewModel Wiring (`Views/*`, `ViewModels/*`)
- [x] `ComposeEmailViewModel` implements `INotifyPropertyChanged`; `SendCommand.RaiseCanExecuteChanged()` fires on `To`/`Subject`/`IsSending` changes; `RichEditBox` body is synced on `TextChanged`; single send path via `SendCommand`; inputs disabled while sending; errors shown in UI; `Frame.GoBack()` only after `SendEmailAsync` returns `true` (`SendSucceeded` event).
- [x] `EmailDetailPage.xaml` uses `<Run Text="From: " /><Run Text="{Binding SelectedEmail.From}" />`; `DeleteEmailCommand.RaiseCanExecuteChanged()` fires when `SelectedEmail` is set and while deleting; deletion errors displayed; navigates back on success only.
- [x] `MainPageViewModel` has full `INotifyPropertyChanged` `LastError`/`IsLoading` (with `ProgressRing`), `Interlocked` guard against overlapping `DispatcherTimer` refreshes, and only replaces `Emails` after a successful fetch.
- [x] `MainPage` adds Refresh, Sign-In/Sign-Out, Compose (`CommandBar`) and Folder filtering (`INBOX`, `SENT`, `DRAFTS`, `TRASH`); `EmailService.EmailDeleted` subscribe/unsubscribe in `OnNavigatedTo`/`OnNavigatedFrom`; unused `EmailListViewModel` removed; `EmailDeleted` marshaled to the UI thread via `CoreDispatcher`.
- [x] `App.xaml.cs` wires `SystemNavigationManager.BackRequested` + `AppViewBackButtonVisibility` on `Navigated` (Lumia Back button works on all pages) and saves/restores the compose draft (`OnSuspending` / `ComposeEmailPage` draft keys in `LocalSettings`).

## Remaining
- [ ] Phase 5 (TASK.md): on-device verification — build the ARM Release `.appxbundle`, sideload to a Lumia, and run the end-to-end flow (Sign-in → token persistence across restart → Inbox → open email → compose/send → delete → Back navigation).
- [x] OAuth Desktop-app client configured in `Services/OAuthCredentials.cs` (git-ignored; template in `OAuthCredentials.sample.cs`, consumed by `AuthService.cs`; secret included in token exchange/refresh). Redirect `gmailmobile://oauth2callback`, scope `https://mail.google.com/`, Gmail address added to test users.
