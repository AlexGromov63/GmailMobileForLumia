#include "MessageComposer.h"
#include "AuthModule.h"
#include <windows.h>
#include <winhttp.h>
#include <string>
#include <vector>
#pragma comment(lib, "WinHttp.lib")

// ---------------------------------------------------------------------------
// Encoding helpers
// ---------------------------------------------------------------------------

static const char* kBase64Chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";

// Standard base64 (for MIME body / RFC 2047 encoded words).
static std::string Base64Encode(const std::string& input)
{
    std::string ret;
    unsigned int val = 0;
    int valb = -6;
    for (unsigned char c : input)
    {
        val = (val << 8) + c;
        valb += 8;
        while (valb >= 0)
        {
            ret.push_back(kBase64Chars[(val >> valb) & 0x3F]);
            valb -= 6;
        }
    }
    if (valb > -6) ret.push_back(kBase64Chars[((val << 8) >> (valb + 8)) & 0x3F]);
    while (ret.size() % 4) ret.push_back('=');
    return ret;
}

// Base64URL without padding (for the Gmail API "raw" field).
static std::string Base64UrlEncode(const std::string& input)
{
    std::string ret = Base64Encode(input);
    for (auto& c : ret)
    {
        if (c == '+') c = '-';
        else if (c == '/') c = '_';
    }
    while (!ret.empty() && ret.back() == '=') ret.pop_back();
    return ret;
}

static std::wstring Utf8ToWide(const std::string& s)
{
    if (s.empty()) return std::wstring();
    int len = MultiByteToWideChar(CP_UTF8, 0, s.data(), static_cast<int>(s.size()), NULL, 0);
    if (len <= 0) return std::wstring();
    std::wstring w(static_cast<size_t>(len), L'\0');
    MultiByteToWideChar(CP_UTF8, 0, s.data(), static_cast<int>(s.size()), &w[0], len);
    return w;
}

// Remove CR/LF so user input can never inject extra MIME headers.
static std::string StripCrlf(const char* s)
{
    std::string out;
    if (!s) return out;
    for (const char* p = s; *p; ++p)
        if (*p != '\r' && *p != '\n') out += *p;
    return out;
}

static bool IsAscii(const std::string& s)
{
    for (unsigned char c : s)
        if (c >= 0x80) return false;
    return true;
}

// RFC 2047 encoded-word for non-ASCII subjects: =?UTF-8?B?...?=
static std::string EncodeSubject(const std::string& subject)
{
    if (IsAscii(subject)) return subject;
    return "=?UTF-8?B?" + Base64Encode(subject) + "?=";
}

static bool ReadResponse(HINTERNET hRequest, std::string& out)
{
    DWORD available = 0;
    if (!WinHttpQueryDataAvailable(hRequest, &available)) return false;
    out.clear();
    while (available > 0)
    {
        std::vector<char> buffer(available + 1, 0);
        DWORD downloaded = 0;
        if (!WinHttpReadData(hRequest, buffer.data(), available, &downloaded)) return false;
        out.append(buffer.data(), downloaded);
        if (!WinHttpQueryDataAvailable(hRequest, &available)) return false;
    }
    return true;
}

static void SetError(char** outError, const std::string& message)
{
    if (!outError) return;
    *outError = static_cast<char*>(CoTaskMemAlloc(message.size() + 1));
    if (*outError)
        strcpy_s(*outError, message.size() + 1, message.c_str());
}

// ---------------------------------------------------------------------------
// Exported API
// ---------------------------------------------------------------------------

extern "C" __declspec(dllexport) int MessageComposer_Send(const char* to, const char* subject, const char* body, char** outError)
{
    if (outError) *outError = nullptr;
    if (!to || !subject || !body) { SetError(outError, "Invalid argument (null)."); return -1; }

    // Allocation and copying are atomic under the AuthModule mutex, avoiding
    // a rotation/removal race between separate sizing and copy calls.
    const char* rawToken = AuthModule_GetToken();
    if (!rawToken) { SetError(outError, "Not authenticated."); return -2; }
    std::string token(rawToken);
    CoTaskMemFree(reinterpret_cast<void*>(const_cast<char*>(rawToken)));

    std::string cleanTo = StripCrlf(to);
    std::string cleanSubject = StripCrlf(subject);
    if (cleanTo.empty()) { SetError(outError, "Recipient (To) is empty."); return -1; }

    // Build a proper UTF-8 MIME message: base64 transfer encoding for the body
    // (7bit is invalid for UTF-8 content) and RFC 2047 for the subject.
    std::string mime;
    mime += "To: " + cleanTo + "\r\n";
    mime += "Subject: " + EncodeSubject(cleanSubject) + "\r\n";
    mime += "MIME-Version: 1.0\r\n";
    mime += "Content-Type: text/plain; charset=\"UTF-8\"\r\n";
    mime += "Content-Transfer-Encoding: base64\r\n";
    mime += "\r\n";

    std::string encodedBody = Base64Encode(body);
    // Wrap base64 body at 76 columns per RFC 2045.
    for (size_t i = 0; i < encodedBody.size(); i += 76)
    {
        mime += encodedBody.substr(i, 76);
        mime += "\r\n";
    }

    std::string payload = "{\"raw\":\"" + Base64UrlEncode(mime) + "\"}";

    HINTERNET hSession = WinHttpOpen(L"GmailClient/1.0", WINHTTP_ACCESS_TYPE_DEFAULT_PROXY, NULL, NULL, 0);
    if (!hSession) { SetError(outError, "WinHttpOpen failed."); return -3; }

    HINTERNET hConnect = WinHttpConnect(hSession, L"gmail.googleapis.com", INTERNET_DEFAULT_HTTPS_PORT, 0);
    if (!hConnect) { WinHttpCloseHandle(hSession); SetError(outError, "WinHttpConnect failed."); return -4; }

    HINTERNET hRequest = WinHttpOpenRequest(hConnect, L"POST", L"/gmail/v1/users/me/messages/send?alt=json", NULL,
                                            WINHTTP_NO_REFERER, WINHTTP_DEFAULT_ACCEPT_TYPES, WINHTTP_FLAG_SECURE);
    if (!hRequest)
    {
        WinHttpCloseHandle(hConnect); WinHttpCloseHandle(hSession);
        SetError(outError, "WinHttpOpenRequest failed.");
        return -5;
    }

    std::wstring authHeader = L"Authorization: Bearer " + Utf8ToWide(token);
    WinHttpAddRequestHeaders(hRequest, authHeader.c_str(), (DWORD)authHeader.length(), WINHTTP_ADDREQ_FLAG_ADD);

    // Required JSON content type for the Gmail send endpoint.
    WinHttpAddRequestHeaders(hRequest, L"Content-Type: application/json", (DWORD)-1L, WINHTTP_ADDREQ_FLAG_ADD);

    DWORD dwPayloadLen = static_cast<DWORD>(payload.size());
    if (!WinHttpSendRequest(hRequest, NULL, 0, (LPVOID)payload.c_str(), dwPayloadLen, dwPayloadLen, 0))
    {
        WinHttpCloseHandle(hRequest); WinHttpCloseHandle(hConnect); WinHttpCloseHandle(hSession);
        SetError(outError, "WinHttpSendRequest failed (network error).");
        return -6;
    }
    if (!WinHttpReceiveResponse(hRequest, NULL))
    {
        WinHttpCloseHandle(hRequest); WinHttpCloseHandle(hConnect); WinHttpCloseHandle(hSession);
        SetError(outError, "WinHttpReceiveResponse failed (network error).");
        return -7;
    }

    DWORD statusCode = 0;
    DWORD dwSize = sizeof(statusCode);
    WinHttpQueryHeaders(hRequest, WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER,
                        NULL, &statusCode, &dwSize, NULL);

    std::string response;
    ReadResponse(hRequest, response);

    WinHttpCloseHandle(hRequest);
    WinHttpCloseHandle(hConnect);
    WinHttpCloseHandle(hSession);

    if (statusCode >= 200 && statusCode < 300) return 0;

    SetError(outError, response.empty()
        ? ("Gmail API returned HTTP " + std::to_string(statusCode))
        : response);
    if (statusCode == 401) return -401;
    return statusCode ? -static_cast<int>(statusCode) : -8;
}
