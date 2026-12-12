# 3.10 keeps compatibility with the CMake bundled with Visual Studio 2017.
cmake_minimum_required(VERSION 3.10)
project(GmailCore LANGUAGES CXX)

# Target the Windows 10 SDK that matches the Lumia / UWP minimum version.
# Can still be overridden on the command line if only a newer SDK is installed.
if(NOT CMAKE_VS_WINDOWS_TARGET_PLATFORM_VERSION)
    set(CMAKE_VS_WINDOWS_TARGET_PLATFORM_VERSION 10.0.15063.0)
endif()

add_library(GmailCore SHARED
    AuthModule.cpp
    EmailFetcher.cpp
    MessageComposer.cpp
)

# Plain Win32 DLL (consumed via P/Invoke from UWP) - do NOT mark as WinRT component,
# otherwise VS2017 pulls in the UAP SDK and fails with MSB3843.
set_target_properties(GmailCore PROPERTIES
    VS_WINRT_COMPONENT FALSE
    CXX_STANDARD 14
    CXX_STANDARD_REQUIRED ON
)

# All exported functions use explicit extern "C" __declspec(dllexport),
# so WINDOWS_EXPORT_ALL_SYMBOLS is intentionally not used.

# WinHttp: HTTP stack. Ole32: CoTaskMemAlloc/CoTaskMemFree used for the
# string buffers returned across P/Invoke.
target_link_libraries(GmailCore PRIVATE WinHttp Ole32)

if(MSVC)
    # std::string/mutex etc. use C++ exceptions; enable unwind semantics (C4530).
    target_compile_options(GmailCore PRIVATE /EHsc)
endif()

# Copy the built DLL next to the UWP project layout so GmailMobile.csproj can
# pick the binary matching $(Platform): src/core/bin/<Platform>/<Config>/GmailCore.dll
# (the build script also performs this copy for non-VS generators).
if(CMAKE_GENERATOR MATCHES "Visual Studio")
    set_target_properties(GmailCore PROPERTIES
        RUNTIME_OUTPUT_DIRECTORY "${CMAKE_SOURCE_DIR}/bin/$(Platform)"
    )
    foreach(CONFIG Debug Release RelWithDebInfo MinSizeRel)
        string(TOUPPER ${CONFIG} CONFIG_UPPER)
        set_target_properties(GmailCore PROPERTIES
            "RUNTIME_OUTPUT_DIRECTORY_${CONFIG_UPPER}" "${CMAKE_SOURCE_DIR}/bin/$(Platform)/${CONFIG}"
        )
    endforeach()
endif()
