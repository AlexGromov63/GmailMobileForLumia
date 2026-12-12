cmake_minimum_required(VERSION 3.20)
project(GmailCore LANGUAGES CXX)

add_library(GmailCore SHARED
    AuthModule.cpp
    EmailFetcher.cpp
    MessageComposer.cpp
)

# Plain Win32 DLL (consumed via P/Invoke from UWP) - do NOT mark as WinRT component,
# otherwise VS2017 pulls in the UAP SDK and fails with MSB3843.
set_target_properties(GmailCore PROPERTIES
    VS_WINRT_COMPONENT FALSE
    WINDOWS_EXPORT_ALL_SYMBOLS ON
)

# Target Windows 10 SDK available in VS2017
if(NOT CMAKE_VS_WINDOWS_TARGET_PLATFORM_VERSION)
    set(CMAKE_VS_WINDOWS_TARGET_PLATFORM_VERSION 10.0.17763.0)
endif()

# Export symbols with __declspec(dllexport) already used
