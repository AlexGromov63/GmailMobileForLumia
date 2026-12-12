@echo off
rem -------------------------------------------------
rem Build GmailCore.dll for Windows 10 Mobile / UWP
rem Architectures: ARM (Lumia), x86 (emulator), x64 (desktop testing)
rem Requires Visual Studio 2017 (15.7+ recommended) with the C++ workload
rem and a Windows 10 SDK (10.0.15063.0 or newer).
rem
rem Usage:
rem   build_gmailcore.bat            - builds ARM, x86 and x64 (Release)
rem   build_gmailcore.bat ARM Debug  - builds a single architecture/configuration
rem
rem To use a different toolset, set GENERATOR before running, e.g.:
rem   set GENERATOR=Visual Studio 17 2022
rem -------------------------------------------------

setlocal

cd /d "%~dp0"

set SDK_VERSION=10.0.15063.0
if "%GENERATOR%"=="" set GENERATOR=Visual Studio 15 2017

if not "%~1"=="" (
    call :BuildArch %~1 %~2
    goto :Done
)

call :BuildArch ARM Release
if errorlevel 1 goto :Done
call :BuildArch x86 Release
if errorlevel 1 goto :Done
call :BuildArch x64 Release

:Done
echo.
echo Finished. DLLs are in %cd%\bin^<Architecture^>^<Configuration^>\GmailCore.dll
endlocal
exit /b %errorlevel%

:BuildArch
set ARCH=%~1
set CONFIG=%~2
if "%CONFIG%"=="" set CONFIG=Release

rem The VS 2017 generator names the 32-bit x86 platform "Win32".
set CMAKE_ARCH=%ARCH%
if /i "%ARCH%"=="x86" set CMAKE_ARCH=Win32

echo.
echo === Building GmailCore for %ARCH% (%CONFIG%) with %GENERATOR% ===

rem Classic out-of-source configure (works with the CMake bundled in VS 2017,
rem which predates the -S/-B command line options).
if not exist "build-%ARCH%" mkdir "build-%ARCH%"
pushd build-%ARCH%
cmake -G "%GENERATOR%" -A %CMAKE_ARCH% ^
    -DCMAKE_BUILD_TYPE=%CONFIG% ^
    -DCMAKE_VS_WINDOWS_TARGET_PLATFORM_VERSION=%SDK_VERSION% ^
    ..
set CONFIGURE_RESULT=%errorlevel%
popd
if not "%CONFIGURE_RESULT%"=="0" (
    echo CMake configure failed for %ARCH%.
    exit /b 1
)

cmake --build build-%ARCH% --config %CONFIG% --target GmailCore
if errorlevel 1 (
    echo Build failed for %ARCH%.
    exit /b 1
)

if not exist "bin\%ARCH%\%CONFIG%" mkdir "bin\%ARCH%\%CONFIG%"
if exist "build-%ARCH%\%CONFIG%\GmailCore.dll" (
    copy /y "build-%ARCH%\%CONFIG%\GmailCore.dll" "bin\%ARCH%\%CONFIG%\GmailCore.dll" >nul
)
rem CMake writes to bin\$(Platform)\... which is "Win32" for x86 with VS 2017;
rem normalize it to bin\x86\... so GmailMobile.csproj finds the DLL.
if /i "%ARCH%"=="x86" (
    if exist "bin\%CMAKE_ARCH%\%CONFIG%\GmailCore.dll" (
        copy /y "bin\%CMAKE_ARCH%\%CONFIG%\GmailCore.dll" "bin\%ARCH%\%CONFIG%\GmailCore.dll" >nul
        if errorlevel 1 exit /b 1
    )
)
if not exist "bin\%ARCH%\%CONFIG%\GmailCore.dll" (
    echo WARNING: GmailCore.dll was not found in bin\%ARCH%\%CONFIG%.
    exit /b 1
)

echo %ARCH% %CONFIG% done: %cd%\bin\%ARCH%\%CONFIG%\GmailCore.dll
exit /b 0
