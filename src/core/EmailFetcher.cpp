#include "EmailFetcher.h"
#include <windows.h>
#include <winhttp.h>
#include <string>
#include <vector>
#include <sstream>
#pragma comment(lib, "WinHttp.lib")

// ... (previous helper functions remain unchanged)

extern "C" __declspec(dllexport) int EmailFetcher_Fetch(const char* accountId, char** outJson)
{
    UNREFERENCED_PARAMETER(accountId);
    const char* token = AuthModule_GetToken();
    if (!token) return -1;

    HINTERNET hSession = WinHttpOpen(L"GmailClient/1.0", WINHTTP_ACCESS_TYPE_DEFAULT_PROXY, NULL, NULL, 0);
    if (!hSession) return -2;

    HINTERNET hConnect = WinHttpConnect(hSession, L"gmail.googleapis.com", INTERNET_DEFAULT_HTTPS_PORT, 0);
    if (!hConnect) { WinHttpCloseHandle(hSession); return -3; }

    HINTERNET hRequest = WinHttpOpenRequest(hConnect, L"GET", L"/gmail/v1/users/me/messages?maxResults=10", NULL, WINHTTP_NO_REFERER,
                                            WINHTTP_DEFAULT_ACCEPT_TYPES, WINHTTPS_FLAG_SECURE);
    if (!hRequest) { WinHttpCloseHandle(hConnect); WinHttpCloseHandle(hSession); return -4; }

    std::wstring authHeader = L"Authorization: Bearer " + std::wstring(token, token + strlen(token));
    WinHttpAddRequestHeaders(hRequest, authHeader.c_str(), (DWORD)authHeader.length(), WINHTTP_ADDREQ_FLAG_ADD);

    if (!WinHttpSendRequest(hRequest, NULL, 0, NULL, 0, 0, 0)) { WinHttpCloseHandle(hRequest); WinHttpCloseHandle(hConnect); WinHttpCloseHandle(hSession); return -5; }
    if (!WinHttpReceiveResponse(hRequest, NULL)) { WinHttpCloseHandle(hRequest); WinHttpCloseHandle(hConnect); WinHttpCloseHandle(hSession); return -6; }

    // Check status code
    DWORD statusCode = 0;
    DWORD dwSize = sizeof(statusCode);
    WinHttpQueryHeaders(hRequest, WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER,
                        NULL, &statusCode, &dwSize, NULL);
    if (statusCode == 401) { WinHttpCloseHandle(hRequest); WinHttpCloseHandle(hConnect); WinHttpCloseHandle(hSession); return -10; }

    std::string response;
    if (!ReadResponse(hRequest, response)) { WinHttpCloseHandle(hRequest); WinHttpCloseHandle(hConnect); WinHttpCloseHandle(hSession); return -7; }

    auto snippets = ParseSnippets(response);
    std::ostringstream oss;
    oss << "[";
    for (size_t i = 0; i < snippets.size(); ++i)
    {
        oss << '"' << snippets[i] << '"';
        if (i + 1 < snippets.size()) oss << ',';
    }
    oss << "]";

    std::string json = oss.str();
    *outJson = (char*)CoTaskMemAlloc(json.size() + 1);
    strcpy_s(*outJson, json.size() + 1, json.c_str());

    WinHttpCloseHandle(hRequest);
    WinHttpCloseHandle(hConnect);
    WinHttpCloseHandle(hSession);

    return 0;
}

// Delete an email by ID. Returns 0 on success.
int EmailFetcher_Delete(const char* emailId) {
    if (!emailId) return -1;
    const char* token = AuthModule_GetToken();
    if (!token) return -2;

    HINTERNET hSession = WinHttpOpen(L"GmailClient/1.0", WINHTTP_ACCESS_TYPE_DEFAULT_PROXY, NULL, NULL, 0);
    if (!hSession) return -3;

    HINTERNET hConnect = WinHttpConnect(hSession, L"gmail.googleapis.com", INTERNET_DEFAULT_HTTPS_PORT, 0);
    if (!hConnect) { WinHttpCloseHandle(hSession); return -4; }

    std::wstring path = L"/gmail/v1/users/me/messages/";
    path.append(emailId, strlen(emailId));

    HINTERNET hRequest = WinHttpOpenRequest(hConnect, L"DELETE", path.c_str(), NULL, WINHTTP_NO_REFERER,
                                            WINHTTP_DEFAULT_ACCEPT_TYPES, WINHTTPS_FLAG_SECURE);
    if (!hRequest) { WinHttpCloseHandle(hConnect); WinHttpCloseHandle(hSession); return -5; }

    std::wstring authHeader = L"Authorization: Bearer " + std::wstring(token, token + strlen(token));
    WinHttpAddRequestHeaders(hRequest, authHeader.c_str(), (DWORD)authHeader.length(), WINHTTP_ADDREQ_FLAG_ADD);

    if (!WinHttpSendRequest(hRequest, NULL, 0, NULL, 0, 0, 0)) { WinHttpCloseHandle(hRequest); WinHttpCloseHandle(hConnect); WinHttpCloseHandle(hSession); return -6; }
    if (!WinHttpReceiveResponse(hRequest, NULL)) { WinHttpCloseHandle(hRequest); WinHttpCloseHandle(hConnect); WinHttpCloseHandle(hSession); return -7; }

    DWORD statusCode = 0;
    DWORD dwSize = sizeof(statusCode);
    WinHttpQueryHeaders(hRequest, WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER,
                        NULL, &statusCode, &dwSize, NULL);
    if (statusCode != 204) { // Gmail returns 204 No Content on success
        WinHttpCloseHandle(hRequest);
        WinHttpCloseHandle(hConnect);
        WinHttpCloseHandle(hSession);
        return -8;
    }

    WinHttpCloseHandle(hRequest);
    WinHttpCloseHandle(hConnect);
    WinHttpCloseHandle(hSession);

    return 0;
}
