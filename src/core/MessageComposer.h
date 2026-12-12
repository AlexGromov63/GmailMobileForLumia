#pragma once

#ifdef __cplusplus
extern "C" {
#endif

// Compose and send an email via Gmail API (users.messages.send).
// to/subject/body are UTF-8. CRLF is stripped from to/subject to prevent header
// injection; non-ASCII subjects are RFC 2047 encoded and bodies are sent as
// base64 UTF-8. outError optionally receives a CoTaskMemAlloc'd UTF-8 error
// description (free with CoTaskMemFree / Marshal.FreeCoTaskMem); may be NULL.
// Returns 0 on success, -401 on HTTP 401, negative HTTP status or transport code otherwise.
__declspec(dllexport) int MessageComposer_Send(const char* to, const char* subject, const char* body, char** outError);

#ifdef __cplusplus
}
#endif
