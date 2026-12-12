#include "AuthModule.h"
#include <windows.h>
#include <string>
#include <mutex>

static std::string g_token;
static std::mutex g_tokenMutex;

extern "C" __declspec(dllexport) int AuthModule_Initialize()
{
    return 0;
}

extern "C" __declspec(dllexport) int AuthModule_IsAuthenticated()
{
    std::lock_guard<std::mutex> lock(g_tokenMutex);
    return g_token.empty() ? 0 : 1;
}

extern "C" __declspec(dllexport) void AuthModule_SignOut()
{
    std::lock_guard<std::mutex> lock(g_tokenMutex);
    g_token.clear();
}

extern "C" __declspec(dllexport) void AuthModule_SetToken(const char* token)
{
    std::lock_guard<std::mutex> lock(g_tokenMutex);
    if (token)
        g_token = token;
    else
        g_token.clear();
}

extern "C" __declspec(dllexport) const char* AuthModule_GetToken()
{
    std::lock_guard<std::mutex> lock(g_tokenMutex);
    if (g_token.empty()) return nullptr;
    size_t len = g_token.size() + 1;
    char* copy = static_cast<char*>(CoTaskMemAlloc(len));
    if (copy)
        strcpy_s(copy, len, g_token.c_str());
    return copy;
}

extern "C" __declspec(dllexport) int AuthModule_GetTokenCopy(char* buffer, int bufferSize)
{
    std::lock_guard<std::mutex> lock(g_tokenMutex);
    if (g_token.empty()) return 0;
    int needed = static_cast<int>(g_token.size()) + 1;
    if (buffer && bufferSize >= needed)
        strcpy_s(buffer, static_cast<size_t>(bufferSize), g_token.c_str());
    return needed;
}
