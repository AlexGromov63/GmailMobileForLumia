#include "EmailFetcher.h"
#include "AuthModule.h"
#include <windows.h>
#include <winhttp.h>
#include <string>
#include <vector>
#include <sstream>
#pragma comment(lib, "WinHttp.lib")

// Read full HTTP response body into string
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

// Escape a string for embedding inside a JSON string literal
static std::string EscapeJson(const std::string& s)
{
    std::string out;
    for (char c : s)
    {
        switch (c)
        {
            case '"': out += "\\\""; break;
            case '\\': out += "\\\\"; break;
            case '\n': out += "\\n"; break;
            case '\r': out += "\\r"; break;
            case '\t': out += "\\t"; break;
            default: out += c; break;
        }
    }
    return out;
}

// Extract value for a JSON key of form "key":"value" (first occurrence after pos)
static std::string JsonValue(const std::string& json, const std::string& key, size_t pos = 0)
{
    std::string k = "\"" + key + "\":\"";
    size_t p = json.find(k, pos);
    if (p == std::string::npos) return "";
    size_t start = p + k.size();
    std::string out;
    for (size_t i = start; i < json.size(); ++i)
    {
        char c = json[i];
        if (c == '\\' && i + 1 < json.size()) { out += json[i + 1]; ++i; continue; }
        if (c == '"') break;
        out += c;
    }
    return out;
}

// Extract all message ids from the messages list response
static std::vector<std::string> ParseMessageIds(const std::string& json)
{
    std::vector<std::string> ids;
    size_t pos = 0;
    while ((pos = json.find("\"id\":\"", pos)) != std::string::npos)
    {
        size_t start = pos + 6;
        size_t end = json.find('"', start);
        if (end == std::string::npos) break;
        ids.push_back(json.substr(start, end - start));
        pos = end + 1;
    }
    return ids;
}

// Extract header value (e.g. Subject, From) from a message payload headers array
static std::string ParseHeader(const std::string& json, const std::string& name)
{
    std::string key = "\"name\":\"" + name + "\"";
    size_t pos = 0;
    while ((pos = json.find(key, pos)) != std::string::npos)
    {
        size_t vpos = json.find("\"value\":\"", pos);
        if (vpos == std::string::npos) break;
        size_t start = vpos + 9;
        std::string out;
        for (size_t i = start; i < json.size(); ++i)
        {
            char c = json[i];
            if (c == '\\' && i + 1 < json.size()) { out += json[i + 1]; ++i; continue; }
            if (c == '"') break;
            out += c;
        }
        return out;
    }
    return "";
}

// Perform an authorized HTTPS GET against gmail.googleapis.com. Returns 0 on HTTP 2xx.
static int HttpsGet(HINTERNET hSession, HINTERNET hConnect, const char* token,
                    const std::wstring& path, std::string& outResponse, DWORD& outStatus)
{
    HINTERNET hRequest = WinHttpOpenRequest(hConnect, L"GET", path.c_str(), NULL, WINHTTP_NO_REFERER,
                                            WINHTTP_DEFAULT_ACCEPT_TYPES, WINHTTP_FLAG_SECURE);
    if (!hRequest) return -1;

    std::wstring authHeader = L"Authorization: Bearer " + std::wstring(token, token + strlen(token));
    WinHttpAddRequestHeaders(hRequest, authHeader.c_str(), (DWORD)authHeader.length(), WINHTTP_ADDREQ_FLAG_ADD);

    if (!WinHttpSendRequest(hRequest, NULL, 0, NULL, 0, 0, 0)) { WinHttpCloseHandle(hRequest); return -2; }
    if (!WinHttpReceiveResponse(hRequest, NULL)) { WinHttpCloseHandle(hRequest); return -3; }

    DWORD statusCode = 0;
    DWORD dwSize = sizeof(statusCode);
    WinHttpQueryHeaders(hRequest, WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER,
                        NULL, &statusCode, &dwSize, NULL);
    outStatus = statusCode;

    bool ok = ReadResponse(hRequest, outResponse);
    WinHttpCloseHandle(hRequest);
    if (!ok) return -4;
    return (statusCode >= 200 && statusCode < 300) ? 0 : (int)statusCode;
}

extern "C" __declspec(dllexport) int EmailFetcher_Fetch(const char* accountId, char** outJson)
{
    UNREFERENCED_PARAMETER(accountId);
    const char* token = AuthModule_GetToken();
    if (!token) return -1;

    HINTERNET hSession = WinHttpOpen(L"GmailClient/1.0", WINHTTP_ACCESS_TYPE_DEFAULT_PROXY, NULL, NULL, 0);
    if (!hSession) return -2;

    HINTERNET hConnect = WinHttpConnect(hSession, L"gmail.googleapis.com", INTERNET_DEFAULT_HTTPS_PORT, 0);
    if (!hConnect) { WinHttpCloseHandle(hSession); return -3; }

    // 1) List message ids
    std::string listResp;
    DWORD status = 0;
    int rc = HttpsGet(hSession, hConnect, token, L"/gmail/v1/users/me/messages?maxResults=10", listResp, status);
    if (rc != 0)
    {
        WinHttpCloseHandle(hConnect);
        WinHttpCloseHandle(hSession);
        return (status == 401) ? -10 : -5;
    }

    auto ids = ParseMessageIds(listResp);

    // 2) For each id, fetch metadata (Subject/From headers) + snippet
    std::vector<std::string> rows; // "id|subject|from|snippet"
    for (const auto& id : ids)
    {
        std::wstring path = L"/gmail/v1/users/me/messages/" + std::wstring(id.begin(), id.end()) + L"?format=metadata";
        std::string msg;
        DWORD st = 0;
        if (HttpsGet(hSession, hConnect, token, path, msg, st) != 0) continue;

        std::string subject = ParseHeader(msg, "Subject");
        std::string from = ParseHeader(msg, "From");
        std::string snippet = JsonValue(msg, "snippet");
        if (subject.empty()) subject = "(no subject)";
        if (from.empty()) from = "unknown";
        rows.push_back(id + "|" + subject + "|" + from + "|" + snippet);
    }

    // 3) Serialize as JSON array of strings
    std::ostringstream oss;
    oss << "[";
    for (size_t i = 0; i < rows.size(); ++i)
    {
        oss << '"' << EscapeJson(rows[i]) << '"';
        if (i + 1 < rows.size()) oss << ',';
    }
    oss << "]";

    std::string json = oss.str();
    *outJson = (char*)CoTaskMemAlloc(json.size() + 1);
    strcpy_s(*outJson, json.size() + 1, json.c_str());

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
    path += std::wstring(emailId, emailId + strlen(emailId));

    HINTERNET hRequest = WinHttpOpenRequest(hConnect, L"DELETE", path.c_str(), NULL, WINHTTP_NO_REFERER,
                                            WINHTTP_DEFAULT_ACCEPT_TYPES, WINHTTP_FLAG_SECURE);
    if (!hRequest) { WinHttpCloseHandle(hConnect); WinHttpCloseHandle(hSession); return -5; }

    std::wstring authHeader = L"Authorization: Bearer " + std::wstring(token, token + strlen(token));
    WinHttpAddRequestHeaders(hRequest, authHeader.c_str(), (DWORD)authHeader.length(), WINHTTP_ADDREQ_FLAG_ADD);

    if (!WinHttpSendRequest(hRequest, NULL, 0, NULL, 0, 0, 0)) { WinHttpCloseHandle(hRequest); WinHttpCloseHandle(hConnect); WinHttpCloseHandle(hSession); return -6; }
    if (!WinHttpReceiveResponse(hRequest, NULL)) { WinHttpCloseHandle(hRequest); WinHttpCloseHandle(hConnect); WinHttpCloseHandle(hSession); return -7; }

    DWORD statusCode = 0;
    DWORD dwSize = sizeof(statusCode);
    WinHttpQueryHeaders(hRequest, WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER,
                        NULL, &statusCode, &dwSize, NULL);
    if (statusCode != 204) {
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
