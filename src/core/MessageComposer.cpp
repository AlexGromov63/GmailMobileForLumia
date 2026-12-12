#include "MessageComposer.h"
#include "AuthModule.h"
#include <windows.h>
#include <winhttp.h>
#include <string>
#pragma comment(lib, "WinHttp.lib")

// Simple base64url encode (RFC 4648) for raw MIME message
static std::string Base64UrlEncode(const std::string &input)
{
    static const char* base64_chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
    std::string ret;
    int val=0, valb=-6; 
    for (unsigned char c : input) {
        val = (val<<8)+c;
        valb += 8;
        while (valb>=0) {
            ret.push_back(base64_chars[(val>>valb)&0x3F]);
            valb-=6;
        }
    }
    if (valb>-6) ret.push_back(base64_chars[((val<<8)>>(valb+8))&0x3F]);
    return ret;
}

extern "C" __declspec(dllexport) int MessageComposer_Send(const char* to, const char* subject, const char* body)
{
    if (!to || !subject || !body) return -1;
    const char* token = AuthModule_GetToken();
    if (!token) return -2;

    // Build MIME message
    std::string mime = "Content-Type: text/plain; charset=utf-8\r\n";
    mime += "MIME-Version: 1.0\r\n";
    mime += std::string("Content-Transfer-Encoding: 7bit\r\n") +
             std::string("To: ") + to + "\r\n" +
             std::string("Subject: ") + subject + "\r\n" +
             "\r\n" + body + "\r\n";
    std::string raw = Base64UrlEncode(mime);

    HINTERNET hSession = WinHttpOpen(L"GmailClient/1.0", WINHTTP_ACCESS_TYPE_DEFAULT_PROXY, NULL, NULL, 0);
    if (!hSession) return -3;

    HINTERNET hConnect = WinHttpConnect(hSession, L"gmail.googleapis.com", INTERNET_DEFAULT_HTTPS_PORT, 0);
    if (!hConnect) { WinHttpCloseHandle(hSession); return -4; }

    HINTERNET hRequest = WinHttpOpenRequest(hConnect, L"POST", L"/gmail/v1/users/me/messages/send?alt=json", NULL,
                                            WINHTTP_NO_REFERER, WINHTTP_DEFAULT_ACCEPT_TYPES, WINHTTP_FLAG_SECURE);
    if (!hRequest) { WinHttpCloseHandle(hConnect); WinHttpCloseHandle(hSession); return -5; }

    std::wstring authHeader = L"Authorization: Bearer " + std::wstring(token, token + strlen(token));
    WinHttpAddRequestHeaders(hRequest, authHeader.c_str(), (DWORD)authHeader.length(), WINHTTP_ADDREQ_FLAG_ADD);

    std::string payload = "{\"raw\":\"" + raw + "\"}";
    DWORD dwPayloadLen = (DWORD)payload.size();

    if (!WinHttpSendRequest(hRequest, NULL, 0, (LPVOID)payload.c_str(), dwPayloadLen, dwPayloadLen, 0)) {
        WinHttpCloseHandle(hRequest); WinHttpCloseHandle(hConnect); WinHttpCloseHandle(hSession);
        return -6;
    }

    if (!WinHttpReceiveResponse(hRequest, NULL)) {
        WinHttpCloseHandle(hRequest); WinHttpCloseHandle(hConnect); WinHttpCloseHandle(hSession);
        return -7;
    }

    // Response not parsed; assume success if HTTP 200-299
    DWORD statusCode = 0;
    DWORD dwSize = sizeof(statusCode);
    WinHttpQueryHeaders(hRequest, WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER,
                        NULL, &statusCode, &dwSize, NULL);

    WinHttpCloseHandle(hRequest); WinHttpCloseHandle(hConnect); WinHttpCloseHandle(hSession);

    return (statusCode >= 200 && statusCode < 300) ? 0 : -8;
}
