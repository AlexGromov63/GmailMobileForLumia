#include "AuthModule.h"
#include <string>

static std::string g_token;
extern "C" __declspec(dllexport) int AuthModule_Initialize(){return 0;}
extern "C" __declspec(dllexport) int AuthModule_IsAuthenticated(){return !g_token.empty();}
extern "C" __declspec(dllexport) void AuthModule_SignOut(){g_token.clear();}
extern "C" __declspec(dllexport) void AuthModule_SetToken(const char* token){
    if(token)
        g_token = std::string(token);
    else
        g_token.clear();
}
extern "C" __declspec(dllexport) const char* AuthModule_GetToken(){return g_token.empty() ? nullptr : g_token.c_str();}
