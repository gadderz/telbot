@echo off
setlocal
pushd "%~dp0"
dotnet run --project "src\Telbot.Windows\Telbot.Windows.csproj" -- %*
set "TELBOT_EXIT_CODE=%ERRORLEVEL%"
popd
if not "%TELBOT_EXIT_CODE%"=="0" pause
exit /b %TELBOT_EXIT_CODE%
