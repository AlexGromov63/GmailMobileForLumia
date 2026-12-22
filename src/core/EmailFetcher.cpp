#include "EmailFetcher.h"
#include "AuthModule.h"
#include <windows.h>
#include <winhttp.h>
#include <string>
#include <vector>
#include <sstream>
#include <cctype>
#include <cstring>
#pragma comment(lib, "WinHttp.lib")

// ---------------------------------------------------------------------------
// String / encoding helpers
// ---------------------------------------------------------------------------

// Proper UTF-8 -> UTF-16 conversion (replaces std::wstring(s.begin(), s.end())).
static std::wstring Utf8ToWide(const std::string& s)
{
    if (s.empty()) return std::wstring();
    int len = MultiByteToWideChar(CP_UTF8, 0, s.data(), static_cast<int>(s.size()), NULL, 0);
    if (len <= 0) return std::wstring();
    std::wstring w(static_cast<size_t>(len), L'\0');
    MultiByteToWideChar(CP_UTF8, 0, s.data(), static_cast<int>(s.size()), &w[0], len);
    return w;
}

static void AppendUtf8(std::string& out, unsigned int cp)
{
    if (cp < 0x80) out += static_cast<char>(cp);
    else if (cp < 0x800)
    {
        out += static_cast<char>(0xC0 | (cp >> 6));
        out += static_cast<char>(0x80 | (cp & 0x3F));
    }
    else
    {
        out += static_cast<char>(0xE0 | (cp >> 12));
        out += static_cast<char>(0x80 | ((cp >> 6) & 0x3F));
        out += static_cast<char>(0x80 | (cp & 0x3F));
    }
}

// Escape a UTF-8 string for embedding inside a JSON string literal.
static std::string EscapeJson(const std::string& s)
{
    static const char* hex = "0123456789ABCDEF";
    std::string out;
    out.reserve(s.size() + 8);
    for (unsigned char c : s)
    {
        switch (c)
        {
            case '"':  out += "\\\""; break;
            case '\\': out += "\\\\"; break;
            case '\n': out += "\\n"; break;
            case '\r': out += "\\r"; break;
            case '\t': out += "\\t"; break;
            case '\b': out += "\\b"; break;
            case '\f': out += "\\f"; break;
            default:
                if (c < 0x20)
                {
                    out += "\\u00";
                    out += hex[(c >> 4) & 0xF];
                    out += hex[c & 0xF];
                }
                else out += static_cast<char>(c);
                break;
        }
    }
    return out;
}

// ---------------------------------------------------------------------------
// Minimal JSON reading helpers (tolerant of whitespace around ':' etc.)
// ---------------------------------------------------------------------------

// Find "key" : <value> starting at pos. Returns key position or npos and sets valueStart.
static size_t FindKey(const std::string& json, const std::string& key, size_t pos, size_t& valueStart)
{
    const std::string k = "\"" + key + "\"";
    size_t p = json.find(k, pos);
    while (p != std::string::npos)
    {
        size_t i = p + k.size();
        while (i < json.size() && std::isspace(static_cast<unsigned char>(json[i]))) i++;
        if (i < json.size() && json[i] == ':')
        {
            i++;
            while (i < json.size() && std::isspace(static_cast<unsigned char>(json[i]))) i++;
            valueStart = i;
            return p;
        }
        p = json.find(k, p + 1);
    }
    return std::string::npos;
}

// Extract and unescape the string value of "key":"value" (first occurrence at/after pos).
static std::string JsonGetString(const std::string& json, const std::string& key, size_t pos = 0)
{
    size_t vs = 0;
    if (FindKey(json, key, pos, vs) == std::string::npos) return "";
    if (vs >= json.size() || json[vs] != '"') return "";

    std::string out;
    for (size_t i = vs + 1; i < json.size(); ++i)
    {
        char c = json[i];
        if (c == '\\' && i + 1 < json.size())
        {
            char e = json[i + 1];
            switch (e)
            {
                case 'n': out += '\n'; break;
                case 'r': out += '\r'; break;
                case 't': out += '\t'; break;
                case 'b': out += '\b'; break;
                case 'f': out += '\f'; break;
                case '"': out += '"'; break;
                case '\\': out += '\\'; break;
                case '/': out += '/'; break;
                case 'u':
                    if (i + 5 < json.size())
                    {
                        unsigned int cp = 0;
                        bool ok = true;
                        for (int k = 0; k < 4; k++)
                        {
                            char h = json[i + 2 + k];
                            int d;
                            if (h >= '0' && h <= '9') d = h - '0';
                            else if (h >= 'a' && h <= 'f') d = h - 'a' + 10;
                            else if (h >= 'A' && h <= 'F') d = h - 'A' + 10;
                            else { ok = false; break; }
                            cp = (cp << 4) | static_cast<unsigned int>(d);
                        }
                        if (ok) { AppendUtf8(out, cp); i += 4; }
                        else out += 'u';
                    }
                    else out += 'u';
                    break;
                default: out += e; break;
            }
            ++i;
            continue;
        }
        if (c == '"') break;
        out += c;
    }
    return out;
}

// Extract a raw (non-string) scalar value such as a number, as text.
static std::string JsonGetRaw(const std::string& json, const std::string& key, size_t pos = 0)
{
    size_t vs = 0;
    if (FindKey(json, key, pos, vs) == std::string::npos) return "";
    size_t end = vs;
    while (end < json.size() && json[end] != ',' && json[end] != '}' && json[end] != ']' &&
           !std::isspace(static_cast<unsigned char>(json[end]))) end++;
    return json.substr(vs, end - vs);
}

// Extract all message ids from a users.messages.list response.
static std::vector<std::string> ParseMessageIds(const std::string& json)
{
    std::vector<std::string> ids;
    size_t pos = 0, vs = 0;
    while (FindKey(json, "id", pos, vs) != std::string::npos)
    {
        std::string id = JsonGetString(json, "id", pos);
        if (!id.empty()) ids.push_back(id);
        pos = vs + 1;
    }
    return ids;
}

// Extract a header value (Subject/From/To/Date) from payload.headers.
static std::string ParseHeader(const std::string& json, const std::string& name)
{
    size_t pos = 0, vs = 0;
    while (FindKey(json, "name", pos, vs) != std::string::npos)
    {
        std::string headerName = JsonGetString(json, "name", pos);
        if (_stricmp(headerName.c_str(), name.c_str()) == 0)
            return JsonGetString(json, "value", vs);
        pos = vs + 1;
    }
    return "";
}

// ---------------------------------------------------------------------------
// Base64URL decoding (RFC 4648) for Gmail MIME body parts
// ---------------------------------------------------------------------------

static int Base64UrlValue(char c)
{
    if (c >= 'A' && c <= 'Z') return c - 'A';
    if (c >= 'a' && c <= 'z') return c - 'a' + 26;
    if (c >= '0' && c <= '9') return c - '0' + 52;
    if (c == '-' || c == '+') return 62;
    if (c == '_' || c == '/') return 63;
    return -1;
}

static std::string Base64UrlDecode(const std::string& in)
{
    std::string out;
    out.reserve(in.size() * 3 / 4);
    unsigned int val = 0;
    int valb = -8;
    for (char c : in)
    {
        if (c == '=') break;
        int d = Base64UrlValue(c);
        if (d < 0) continue; // skip whitespace / invalid chars
        val = (val << 6) + d;
        valb += 6;
        if (valb >= 0)
        {
            out.push_back(static_cast<char>((val >> valb) & 0xFF));
            valb -= 8;
        }
    }
    return out;
}

// Walk the payload parts and return the decoded text/plain body (preferred).
// Falls back to text/html via outHtml when no plain part exists.
static std::string ExtractMimeBody(const std::string& msg, std::string& outHtml)
{
    std::string plain, html;
    size_t pos = 0, vs = 0;
    while (FindKey(msg, "mimeType", pos, vs) != std::string::npos)
    {
        std::string mt = JsonGetString(msg, "mimeType", pos);
        std::string data;
        size_t dvs = 0;
        if (FindKey(msg, "data", vs, dvs) != std::string::npos)
            data = Base64UrlDecode(JsonGetString(msg, "data", vs));

        if (mt == "text/plain" && plain.empty()) plain = data;
        else if (mt == "text/html" && html.empty()) html = data;

        pos = vs + 1;
        if (!plain.empty()) break; // plain text wins
    }
    outHtml = html;
    return plain;
}

// ---------------------------------------------------------------------------
// HTTP helpers
// ---------------------------------------------------------------------------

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

static int HttpsGet(HINTERNET hConnect, const std::string& token,
                    const std::wstring& path, std::string& outResponse, DWORD& outStatus)
{
    HINTERNET hRequest = WinHttpOpenRequest(hConnect, L"GET", path.c_str(), NULL, WINHTTP_NO_REFERER,
                                            WINHTTP_DEFAULT_ACCEPT_TYPES, WINHTTP_FLAG_SECURE);
    if (!hRequest) return -11;

    std::wstring authHeader = L"Authorization: Bearer " + Utf8ToWide(token);
    WinHttpAddRequestHeaders(hRequest, authHeader.c_str(), (DWORD)authHeader.length(), WINHTTP_ADDREQ_FLAG_ADD);

    if (!WinHttpSendRequest(hRequest, NULL, 0, NULL, 0, 0, 0)) { WinHttpCloseHandle(hRequest); return -12; }
    if (!WinHttpReceiveResponse(hRequest, NULL)) { WinHttpCloseHandle(hRequest); return -13; }

    DWORD statusCode = 0;
    DWORD dwSize = sizeof(statusCode);
    WinHttpQueryHeaders(hRequest, WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER,
                        NULL, &statusCode, &dwSize, NULL);
    outStatus = statusCode;

    bool ok = ReadResponse(hRequest, outResponse);
    WinHttpCloseHandle(hRequest);
    if (!ok || !statusCode) return -14;
    if (statusCode == 401) return -401;
    return (statusCode >= 200 && statusCode < 300) ? 0 : -static_cast<int>(statusCode);
}

// Copy the token under the AuthModule mutex so no unsynchronized g_token.c_str()
// pointer is ever held across requests.
static bool GetTokenCopy(std::string& token)
{
    // Allocation and copying happen under one AuthModule mutex acquisition.
    // Separate sizing/copy calls can rotate or remove the token in between.
    const char* raw = AuthModule_GetToken();
    if (!raw) return false;
    token.assign(raw);
    CoTaskMemFree(reinterpret_cast<void*>(const_cast<char*>(raw)));
    return true;
}

static void CopyOut(const std::string& json, char** outJson)
{
    *outJson = static_cast<char*>(CoTaskMemAlloc(json.size() + 1));
    if (*outJson)
        strcpy_s(*outJson, json.size() + 1, json.c_str());
}

// Serialize one full Gmail message resource into our flat JSON email object.
static std::string MessageToJson(const std::string& id, const std::string& msg)
{
    std::string subject = ParseHeader(msg, "Subject");
    std::string from = ParseHeader(msg, "From");
    std::string to = ParseHeader(msg, "To");
    std::string date = ParseHeader(msg, "Date");
    std::string snippet = JsonGetString(msg, "snippet");
    std::string threadId = JsonGetString(msg, "threadId");
    std::string internalDate = JsonGetString(msg, "internalDate");
    if (internalDate.empty()) internalDate = JsonGetRaw(msg, "internalDate");
    bool isRead = msg.find("UNREAD") == std::string::npos;

    std::string html;
    std::string body = ExtractMimeBody(msg, html);
    if (body.empty()) body = !html.empty() ? html : snippet;

    if (subject.empty()) subject = "(no subject)";
    if (from.empty()) from = "unknown";

    std::ostringstream o;
    o << "{\"id\":\"" << EscapeJson(id) << "\""
      << ",\"threadId\":\"" << EscapeJson(threadId) << "\""
      << ",\"subject\":\"" << EscapeJson(subject) << "\""
      << ",\"from\":\"" << EscapeJson(from) << "\""
      << ",\"to\":\"" << EscapeJson(to) << "\""
      << ",\"date\":\"" << EscapeJson(date) << "\""
      << ",\"snippet\":\"" << EscapeJson(snippet) << "\""
      << ",\"body\":\"" << EscapeJson(body) << "\""
      << ",\"isRead\":" << (isRead ? "true" : "false")
      << ",\"internalDate\":\"" << EscapeJson(internalDate) << "\"}";
    return o.str();
}

// ---------------------------------------------------------------------------
// Exported API
// ---------------------------------------------------------------------------

extern "C" __declspec(dllexport) int EmailFetcher_Fetch(const char* accountId, const char* labelId, int maxResults, char** outJson)
{
    if (!outJson) return -1;
    *outJson = nullptr;

    std::string token;
    if (!GetTokenCopy(token)) return -2;

    HINTERNET hSession = WinHttpOpen(L"GmailClient/1.0", WINHTTP_ACCESS_TYPE_DEFAULT_PROXY, NULL, NULL, 0);
    if (!hSession) return -3;

    HINTERNET hConnect = WinHttpConnect(hSession, L"gmail.googleapis.com", INTERNET_DEFAULT_HTTPS_PORT, 0);
    if (!hConnect) { WinHttpCloseHandle(hSession); return -4; }

    std::string account = (accountId && *accountId) ? accountId : "me";
    if (maxResults <= 0) maxResults = 25;

    // 1) List message ids (optionally filtered by label/folder).
    std::wstring listPath = L"/gmail/v1/users/" + Utf8ToWide(account) + L"/messages?maxResults=" +
                            std::to_wstring(maxResults);
    if (labelId && *labelId)
    {
        const std::string label(labelId);
        listPath += L"&labelIds=" + Utf8ToWide(label == "DRAFTS" ? "DRAFT" : label);
        if (label == "TRASH") listPath += L"&includeSpamTrash=true";
    }

    std::string listResp;
    DWORD status = 0;
    int rc = HttpsGet(hConnect, token, listPath, listResp, status);
    if (rc != 0)
    {
        WinHttpCloseHandle(hConnect);
        WinHttpCloseHandle(hSession);
        return rc;
    }

    auto ids = ParseMessageIds(listResp);

    // 2) For each id, fetch the full payload and decode the MIME body.
    std::ostringstream oss;
    oss << "[";
    bool first = true;
    for (const auto& id : ids)
    {
        std::wstring path = L"/gmail/v1/users/" + Utf8ToWide(account) + L"/messages/" +
                            Utf8ToWide(id) + L"?format=full";
        std::string msg;
        DWORD st = 0;
        int mrc = HttpsGet(hConnect, token, path, msg, st);
        if (mrc == -404) continue; // Removed between list and fetch.
        if (mrc != 0)
        {
            WinHttpCloseHandle(hConnect);
            WinHttpCloseHandle(hSession);
            return mrc;
        }

        if (!first) oss << ',';
        first = false;
        oss << MessageToJson(id, msg);
    }
    oss << "]";

    CopyOut(oss.str(), outJson);

    WinHttpCloseHandle(hConnect);
    WinHttpCloseHandle(hSession);
    return *outJson ? 0 : -20;
}

extern "C" __declspec(dllexport) int EmailFetcher_GetMessage(const char* accountId, const char* messageId, char** outJson)
{
    if (!outJson || !messageId) return -1;
    *outJson = nullptr;

    std::string token;
    if (!GetTokenCopy(token)) return -2;

    HINTERNET hSession = WinHttpOpen(L"GmailClient/1.0", WINHTTP_ACCESS_TYPE_DEFAULT_PROXY, NULL, NULL, 0);
    if (!hSession) return -3;

    HINTERNET hConnect = WinHttpConnect(hSession, L"gmail.googleapis.com", INTERNET_DEFAULT_HTTPS_PORT, 0);
    if (!hConnect) { WinHttpCloseHandle(hSession); return -4; }

    std::string account = (accountId && *accountId) ? accountId : "me";
    std::wstring path = L"/gmail/v1/users/" + Utf8ToWide(account) + L"/messages/" +
                        Utf8ToWide(messageId) + L"?format=full";

    std::string msg;
    DWORD status = 0;
    int rc = HttpsGet(hConnect, token, path, msg, status);
    if (rc == 0)
    {
        CopyOut(MessageToJson(messageId, msg), outJson);
        if (!*outJson) rc = -20;
    }

    WinHttpCloseHandle(hConnect);
    WinHttpCloseHandle(hSession);
    return rc;
}

extern "C" __declspec(dllexport) int EmailFetcher_MoveToTrash(const char* emailId)
{
    if (!emailId) return -1;

    std::string token;
    if (!GetTokenCopy(token)) return -2;

    HINTERNET hSession = WinHttpOpen(L"GmailClient/1.0", WINHTTP_ACCESS_TYPE_DEFAULT_PROXY, NULL, NULL, 0);
    if (!hSession) return -3;

    HINTERNET hConnect = WinHttpConnect(hSession, L"gmail.googleapis.com", INTERNET_DEFAULT_HTTPS_PORT, 0);
    if (!hConnect) { WinHttpCloseHandle(hSession); return -4; }

    std::wstring path = L"/gmail/v1/users/me/messages/" + Utf8ToWide(emailId) + L"/trash";

    HINTERNET hRequest = WinHttpOpenRequest(hConnect, L"POST", path.c_str(), NULL, WINHTTP_NO_REFERER,
                                            WINHTTP_DEFAULT_ACCEPT_TYPES, WINHTTP_FLAG_SECURE);
    if (!hRequest) { WinHttpCloseHandle(hConnect); WinHttpCloseHandle(hSession); return -5; }

    std::wstring authHeader = L"Authorization: Bearer " + Utf8ToWide(token);
    WinHttpAddRequestHeaders(hRequest, authHeader.c_str(), (DWORD)authHeader.length(), WINHTTP_ADDREQ_FLAG_ADD);

    if (!WinHttpSendRequest(hRequest, NULL, 0, NULL, 0, 0, 0))
    {
        WinHttpCloseHandle(hRequest); WinHttpCloseHandle(hConnect); WinHttpCloseHandle(hSession);
        return -6;
    }
    if (!WinHttpReceiveResponse(hRequest, NULL))
    {
        WinHttpCloseHandle(hRequest); WinHttpCloseHandle(hConnect); WinHttpCloseHandle(hSession);
        return -7;
    }

    DWORD statusCode = 0;
    DWORD dwSize = sizeof(statusCode);
    WinHttpQueryHeaders(hRequest, WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER,
                        NULL, &statusCode, &dwSize, NULL);

    WinHttpCloseHandle(hRequest);
    WinHttpCloseHandle(hConnect);
    WinHttpCloseHandle(hSession);

    if (statusCode == 401) return -401;
    if (!statusCode) return -8;
    if (statusCode < 200 || statusCode >= 300)
        return -static_cast<int>(statusCode);
    return 0;
}

extern "C" __declspec(dllexport) void EmailFetcher_FreeString(char* ptr)
{
    if (ptr) CoTaskMemFree(ptr);
}
