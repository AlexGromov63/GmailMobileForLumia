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
- [ ] In C#, catch this error and trigger `AuthService.InitializeAsync()` to re‑authenticate.
- [ ] Implement token refresh logic if a refresh token is available (future work).

## 8. UI Improvements
- [ ] Add loading indicators while fetching emails.
- [ ] Show error toasts on network failures.
- [ ] Allow pull‑to‑refresh in `MainPage`.

## 9. Security & Storage
- [ ] Store refresh token securely (Windows Credential Manager) if obtained.
- [ ] Encrypt stored access token in local settings.

## 10. Final Build & Packaging
- [x] Update `Package.appxmanifest`:
  - Add `<Capability Name="internetClient" />`.
- [ ] Test on Windows 10 Mobile emulator/device.
- [ ] Ensure all UI elements function and data flows correctly.

---
**Next Steps:** Implement token refresh handling in C# and native layers, add UI loading indicators, and secure credential storage.
