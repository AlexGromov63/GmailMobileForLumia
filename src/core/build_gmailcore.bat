@echo off
rem -------------------------------------------------
rem Build GmailCore.dll for Windows 10 Mobile / UWP
rem Architectures: ARM (Lumia), x86 (emulator), x64 (desktop testing)
rem Requires Visual Studio 2022 with the C++ workload and a Windows 10 SDK.
rem Usage:
rem   build_gmailcore.bat            - builds ARM, x86 and x64 (Release)
rem   build_gmailcore.bat ARM Debug  - builds a single architecture/configuration
rem -------------------------------------------------

setlocal

cd /d "%~dp0"

set SDK_VERSION=10.0.15063.0
set GENERATOR=Visual Studio 17 2022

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

echo.
echo === Building GmailCore for %ARCH% (%CONFIG%) ===

cmake -G "%GENERATOR%" -A %ARCH% ^
    -DCMAKE_BUILD_TYPE=%CONFIG% ^
    -DCMAKE_VS_WINDOWS_TARGET_PLATFORM_VERSION=%SDK_VERSION% ^
    -B build-%ARCH% -S .
if errorlevel 1 (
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

echo %ARCH% %CONFIG% done: %cd%\bin\%ARCH%\%CONFIG%\GmailCore.dll
exit /b 0
