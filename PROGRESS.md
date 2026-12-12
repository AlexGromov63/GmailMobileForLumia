# Project Progress – GmailMobile

| Date       | Milestone                                              | Status | Notes |
|------------|--------------------------------------------------------|--------|-------|
| 2026‑11‑26 | Removed C++ placeholders and duplicates                | ✅     | Cleaned up repo structure |
| 2026‑11‑27 | Implemented EmailService with Gmail REST               | ✅     | OAuth + message retrieval |
| 2026‑11‑28 | Integrated AuthService & EmailService in ViewModels     | ✅     | Emails load after login |
| 2026‑11‑29 | EmailDetailPage shows full message                      | ✅     | Detail view wired |
| 2026‑12‑01 | Navigation: list → detail, compose page                | ✅     | MainPage buttons working |
| 2026‑12‑03 | Compose & send email                                   | ✅     | PKCE code flow, MIME send via native DLL |
| 2026‑12‑07 | Delete email                                           | ✅     | Native delete + list auto-remove via event |
| 2026‑12‑12 | VS2017-compatible classic UWP csproj                   | ✅     | Replaced SDK-style project; fixed XML/manifest schema issues |
| 2026‑12‑12 | Native DLL builds on VS2017 (plain Win32 DLL)          | ✅     | `VS_WINRT_COMPONENT FALSE`; WinHTTP fetch/delete/send |
| 2026‑12‑12 | Real message data (id/subject/from/snippet)            | ✅     | Per-message metadata fetch, JSON-escaped output |
| 2026‑12‑12 | OAuth2 authorization code + PKCE (desktop client)      | ✅     | Client `...n55jvt6o8h83l49m2md5u5k73g4t2kch...`, `http://localhost` loopback |
| 2026‑12‑12 | Unit tests (xUnit, net8.0)                             | ✅     | 10/10 passing — EmailParser + SimpleJson |
| 2026‑12‑12 | Dropped System.Text.Json (uap15063 incompatible)       | ✅     | Replaced with built-in SimpleJson parser |
| 2026‑12‑12 | MinVersion lowered to 10.0.15063 (Lumia 830)           | ✅     | Signed ARM appx installs on phone |
| 2026‑12‑12 | Phone optimizations                                    | ✅     | 10 msgs/refresh, 60s auto-refresh, single StringBuilder parser |
| 2026‑12‑12 | .gitignore (macOS/IDE/build/outputs/secrets)           | ✅     | Repo hygiene |
| 2026‑12‑12 | Release ARM build + appx packaging                      | ✅     | Build succeeds; install .cer then .appx on device |
| —          | On-device smoke test (login, list, open, delete, send) | ☐     | Requires phone; watch for 401 token expiry (no auto-refresh yet) |
| —          | Token refresh via refresh_token                        | ☐     | `access_type=offline` already requested |
| —          | Full message body (not just snippet) in detail view    | ☐     | Needs `format=full` + payload parsing in C++ |
