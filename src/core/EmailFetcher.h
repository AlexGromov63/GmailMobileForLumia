#pragma once

#ifdef __cplusplus
extern "C" {
#endif

// Fetch emails into a JSON string. Returns 0 on success.
__declspec(dllexport) int EmailFetcher_Fetch(const char* accountId, char** outJson);

// Delete an email by ID. Returns 0 on success.
__declspec(dllexport) int EmailFetcher_Delete(const char* emailId);

#ifdef __cplusplus
}
#endif
