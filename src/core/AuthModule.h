#pragma once

#ifdef __cplusplus
extern "C" {
#endif

// Initialize authentication (e.g., OAuth2 flow). Returns 0 on success.
__declspec(dllexport) int AuthModule_Initialize();

// Check if authenticated.
__declspec(dllexport) int AuthModule_IsAuthenticated();

// Sign out and clear tokens.
__declspec(dllexport) void AuthModule_SignOut();

// Set current access token.
__declspec(dllexport) void AuthModule_SetToken(const char* token);

// Retrieve current access token. Caller must free returned string.
__declspec(dllexport) const char* AuthModule_GetToken();

#ifdef __cplusplus
}
#endif