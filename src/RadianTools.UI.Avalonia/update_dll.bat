@echo off
rem Builds rsimage (external/rsimage) and updates rsimage.dll and dav1d.dll in this folder.
rem See README.md for the required tools.
rem Usage: update_dll.bat [--no-pause]
setlocal
set "TARGET=x86_64-pc-windows-msvc"
set "DEST=%~dp0"
for %%I in ("%~dp0..\..") do set "ROOT=%%~fI"
set "RSIMAGE=%ROOT%\external\rsimage"
set "RESULT=1"

where cargo >nul 2>nul || (echo ERROR: cargo was not found. Install Rust. & goto end)
where pkg-config >nul 2>nul || (echo ERROR: pkg-config was not found. & goto end)

rem dav1d.dll must be the one that rsimage.dll is linked against
set "DAV1D_PREFIX="
for /f "usebackq delims=" %%I in (`pkg-config --variable=prefix dav1d 2^>nul`) do set "DAV1D_PREFIX=%%I"
if not defined DAV1D_PREFIX (echo ERROR: dav1d was not found. Check PKG_CONFIG_PATH. & goto end)
for %%I in ("%DAV1D_PREFIX%\bin\dav1d.dll") do set "DAV1D_DLL=%%~fI"
if not exist "%DAV1D_DLL%" (echo ERROR: "%DAV1D_DLL%" was not found. & goto end)
rem Without the Visual C++ runtime, neither dav1d.dll nor rsimage.dll can be loaded
findstr /m /c:"VCRUNTIME140" "%DAV1D_DLL%" >nul && (echo ERROR: "%DAV1D_DLL%" needs VCRUNTIME140.dll. Use the x64-windows-static-crt triplet. & goto end)

if not exist "%RSIMAGE%\Cargo.toml" (
    echo Getting the rsimage submodule...
    git -C "%ROOT%" submodule update --init external/rsimage || (echo ERROR: Failed to get the submodule. & goto end)
)

echo Building rsimage...
pushd "%RSIMAGE%" || goto end
cargo build --release --locked --target %TARGET% --target-dir target
set "BUILD_RESULT=%ERRORLEVEL%"
popd
if not "%BUILD_RESULT%"=="0" (echo ERROR: Failed to build rsimage. & goto end)

copy /y "%RSIMAGE%\target\%TARGET%\release\rsimage.dll" "%DEST%rsimage.dll" >nul || (echo ERROR: Failed to copy rsimage.dll. & goto end)
copy /y "%DAV1D_DLL%" "%DEST%dav1d.dll" >nul || (echo ERROR: Failed to copy dav1d.dll. & goto end)

echo.
echo Updated:
echo   %DEST%rsimage.dll
echo   %DEST%dav1d.dll
set "RESULT=0"

:end
if /i not "%~1"=="--no-pause" pause
exit /b %RESULT%
