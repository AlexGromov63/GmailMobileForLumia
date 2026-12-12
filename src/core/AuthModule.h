#pragma once

#ifdef __cplusplus
extern "C" {
#endif

// Initialize authentication (e.g., OAuth2 flow). Returns 0 on success.
__declspec(dllexport) int AuthModule_Initialize();

// Check if authenticated (1 = token present, 0 = no token).
__declspec(dllexport) int AuthModule_IsAuthenticated();

// Sign out and clear tokens.
__declspec(dllexport) void AuthModule_SignOut();

// Set current access token (UTF-8). Pass NULL to clear.
__declspec(dllexport) void AuthModule_SetToken(const char* token);

// Retrieve a copy of the current access token.
// The returned buffer is allocated with CoTaskMemAlloc; the caller frees it
// with CoTaskMemFree (or Marshal.FreeCoTaskMem from C#). Returns NULL if no token.
__declspec(dllexport) const char* AuthModule_GetToken();

// Copy the current token into a caller supplied buffer (thread-safe).
// Returns the required buffer size including the null terminator,
// or 0 when no token is set. Call with buffer=NULL to query the size.
__declspec(dllexport) int AuthModule_GetTokenCopy(char* buffer, int bufferSize);

#ifdef __cplusplus
}
#endif
