#pragma once

#ifdef __cplusplus
extern "C" {
#endif

// Compose and send an email. Returns 0 on success.
__declspec(dllexport) int MessageComposer_Send(const char* to, const char* subject, const char* body);

#ifdef __cplusplus
}
#endif
