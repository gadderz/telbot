@echo off
setlocal
pushd "%~dp0"
set "TELBOT_CLIENT=src\Telbot.Web\ClientApp"
for %%a in (%*) do for %%f in (--help -h --validate --test-alert --list-chats --list-topics --validar --testar --listar --topicos) do if /i "%%~a"=="%%f" goto run
if exist "%TELBOT_CLIENT%\dist\index.html" goto run
where pnpm >nul 2>nul
if errorlevel 1 (
    echo Install Node.js and pnpm to build the Telbot dashboard.
    goto failed
)
call pnpm --dir "%TELBOT_CLIENT%" install --frozen-lockfile --ignore-scripts
if errorlevel 1 goto failed
call pnpm --dir "%TELBOT_CLIENT%" run build
if errorlevel 1 goto failed

:run
dotnet build "src\Telbot.Web\Telbot.Web.csproj" -c Release -f net10.0-windows -m:1 --nologo
if errorlevel 1 goto failed
dotnet "src\Telbot.Web\bin\Release\net10.0-windows\Telbot.Web.dll" --open-browser %*
set "TELBOT_EXIT_CODE=%ERRORLEVEL%"
goto finish

:failed
set "TELBOT_EXIT_CODE=1"

:finish
popd
if not "%TELBOT_EXIT_CODE%"=="0" pause
exit /b %TELBOT_EXIT_CODE%
