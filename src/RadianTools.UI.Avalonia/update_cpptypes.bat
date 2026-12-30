@echo off
rem Generates Windows\Interop\CppTypes.cs from Windows\Interop\CppTypes.config.json with Cpp2CS (external/Cpp2CS).
rem See README.md for the required tools.
rem Usage: update_cpptypes.bat [--no-pause]
setlocal
for %%I in ("%~dp0..\..") do set "ROOT=%%~fI"
set "CPP2CS=%ROOT%\external\Cpp2CS"
set "RESULT=1"

where dotnet >nul 2>nul || (echo ERROR: dotnet was not found. Install the .NET SDK. & goto end)

if not exist "%CPP2CS%\Cpp2CS.csproj" (
    echo Getting the Cpp2CS submodule...
    git -C "%ROOT%" submodule update --init external/Cpp2CS || (echo ERROR: Failed to get the submodule. & goto end)
)

rem OutputFile in the config is relative to the current folder
pushd "%~dp0Windows\Interop" || goto end
dotnet run -c Release --project "%CPP2CS%\Cpp2CS.csproj" -- CppTypes.config.json
set "RUN_RESULT=%ERRORLEVEL%"
popd
if not "%RUN_RESULT%"=="0" (echo ERROR: Failed to generate CppTypes.cs. & goto end)

echo.
echo Updated:
echo   %~dp0Windows\Interop\CppTypes.cs
set "RESULT=0"

:end
if /i not "%~1"=="--no-pause" pause
exit /b %RESULT%
