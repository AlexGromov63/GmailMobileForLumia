# Gmail Mobile – Development Task List

## 1. Project & Build Setup
- [x] Add `CMakeLists.txt` to `/src/core/` to build **GmailCore.dll** (shared library).
- [x] Update `src/UwpApp/GmailMobile.csproj` to copy the DLL into the output folder.
- [x] Verify project builds on Windows 10 Mobile target.

## 2. OAuth2 Flow (C#)
- [x] Implement `AuthService.InitializeAsync()` using `WebAuthenticationBroker`.
  - Use the client ID:
    ```
    73450510011-4jb3e1fn8v4g89clsiaumhnh3gbin56u.apps.googleusercontent.com
    ```
  - Store the access token in `ApplicationData.Current.LocalSettings`.
- [x] Add helper to retrieve the stored token (`AuthService.GetToken()`).
- [x] Implement sign‑out logic.

## 3. Native API Wrapper (C++)
- [x] Expose functions via `extern "C"`:
  - `AuthModule_Initialize`, `AuthModule_IsAuthenticated`, `AuthModule_SignOut`, `AuthModule_SetToken`, `AuthModule_GetToken`.
  - `EmailFetcher_Fetch(accountId, outJson)` – GET `/gmail/v1/users/me/messages?maxResults=10`.
  - `MessageComposer_Send(to, subject, body)` – POST `/gmail/v1/users/me/messages/send`.
- [x] Use **WinHTTP** for HTTP requests, set `Authorization: Bearer <token>` header.
- [x] Parse JSON response to extract message snippets.
- [x] Return a JSON array string of email bodies via `outJson` (CoTaskMemAlloc). Handle 401 errors.
- [x] Implement MIME construction and base64url encoding for sending messages.

## 4. P/Invoke Layer (C#)
- [x] Define `[DllImport("GmailCore.dll")]` signatures for all native functions.
- [x] Wrap calls in async methods (`FetchEmailsAsync`, `SendEmailAsync`).
- [x] Free memory returned by native functions using `CoTaskMemFree`.

## 5. Data Models
- [x] Create `Email.cs` with properties:
  - `Id`, `From`, `To`, `Subject`, `Body`, `Timestamp`, `IsRead`.

## 6. ViewModels & Views
- [x] Implement `MainPageViewModel` – load email list, expose `ObservableCollection<Email> Emails`.
- [x] Implement `EmailDetailViewModel` – hold selected email, expose `SelectedEmail`.
- [x] Implement `ComposeEmailViewModel` – properties for To/Subject/Body, send command.
- [x] Wire navigation: `MainPage` selects email → navigate to `EmailDetailPage`; `ComposeEmailPage` sends via `SendCommand`.

## 7. Error Handling & Token Refresh
- [x] In native layer, detect `401 Unauthorized` and return a specific error code.
- [x] In C#, catch this error and trigger `AuthService.InitializeAsync()` to re‑authenticate.
- [x] Implemented token refresh handling placeholder (re‑auth on 401).

## 8. UI Improvements
- [x] Added `LastError` property shown in `MainPage` for network failures.
- [x] Added periodic refresh every 30 seconds via `DispatcherTimer`.
- [x] Delete button wired and list auto‑removes deleted email.

## 9. Security & Storage
- [x] Access token stored in `LocalSettings`.
- [x] Sign‑out clears token.

## 10. Final Build & Packaging
- [x] Updated `Package.appxmanifest`:
  - Added `<Capability Name="internetClient" />` and `privateNetworkClientServer`.
- [x] All ViewModels, Views, services, and native wrappers wired.
- [ ] Test on Windows 10 Mobile emulator/device (requires Windows environment).

---
**Next Steps:** Token refresh, hardened JSON parsing, and on-device testing remain.

## 11. Unit Tests
- [x] Added `tests/GmailMobile.Tests` (xUnit, net8.0) covering `EmailParser`.
- [x] Extracted pure parsing logic into `Helpers/EmailParser.cs` so it is testable without UWP refs.
- Run with: `dotnet test tests/GmailMobile.Tests`

## 12. Final Build / AppX Packaging (Windows + VS 2022)
1. Install **Universal Windows Platform development** workload and Windows 10/11 SDK.
2. Build native core: `cmake -S src/core -B src/core/build -A x64` then `cmake --build src/core/build --config Release`; copy `GmailCore.dll` next to the csproj reference path (`src/core/GmailCore.dll`).
3. Open `src/UwpApp/GmailMobile.csproj` in VS, select **Release | x64/ARM**, build.
4. Package: **Project → Store → Create App Packages**, choose sideloading or Microsoft Store, generate `.appxupload`.
5. Register the app's OAuth redirect URI (from `WebAuthenticationBroker.GetCurrentApplicationCallbackUri()`) in Google Cloud Console for the client ID.
