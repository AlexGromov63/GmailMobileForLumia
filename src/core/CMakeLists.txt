cmake_minimum_required(VERSION 3.20)
project(GmailCore LANGUAGES CXX)

add_library(GmailCore SHARED
    AuthModule.cpp
    EmailFetcher.cpp
    MessageComposer.cpp
)

# Ensure Windows subsystem for UWP
set_target_properties(GmailCore PROPERTIES
    VS_WINRT_COMPONENT TRUE
    WINDOWS_EXPORT_ALL_SYMBOLS ON
)

# Export symbols with __declspec(dllexport) already used
