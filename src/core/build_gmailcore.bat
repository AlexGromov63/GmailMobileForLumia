@echo off
rem -------------------------------------------------
rem Build GmailCore DLL for Windows 10 Mobile / UWP
rem Requires Visual Studio 2022 (Community/Professional/Enterprise) with C++ workload
rem -------------------------------------------------

setlocal

rem Change to the directory containing CMakeLists.txt
cd /d "%~dp0"

rem Create build directory if it does not exist
if not exist "build" mkdir "build"

rem Configure project using Visual Studio 2022 generator
cmake -G "Visual Studio 17 2022" -A x64 -DCMAKE_BUILD_TYPE=Release ..

rem Build the project
cmake --build build --config Release --target ALL_BUILD

rem The resulting DLL will be in build\Release\GmailCore.dll
echo Build completed. DLL location: %cd%\build\Release\GmailCore.dll

endlocal