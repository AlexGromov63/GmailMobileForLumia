#pragma once

#ifdef __cplusplus
extern "C" {
#endif

// Fetch emails as a JSON array of objects:
// [{"id","threadId","subject","from","to","date","snippet","body","isRead","internalDate"}, ...]
// accountId: usually "me". labelId: e.g. "INBOX", "SENT", "DRAFTS", "TRASH" (NULL/empty = all).
// outJson receives a CoTaskMemAlloc'd UTF-8 buffer; free with EmailFetcher_FreeString.
// Returns 0 on success, -401 on HTTP 401 (token expired), negative otherwise.
__declspec(dllexport) int EmailFetcher_Fetch(const char* accountId, const char* labelId, int maxResults, char** outJson);

// Fetch a single message (format=full) with decoded body, same JSON shape as above (one object).
__declspec(dllexport) int EmailFetcher_GetMessage(const char* accountId, const char* messageId, char** outJson);

// Move an email to Trash by ID. Returns 0 on success, -401 on HTTP 401, negative otherwise.
__declspec(dllexport) int EmailFetcher_MoveToTrash(const char* emailId);

// Free a string buffer returned by this module (wraps CoTaskMemFree).
__declspec(dllexport) void EmailFetcher_FreeString(char* ptr);

#ifdef __cplusplus
}
#endif
