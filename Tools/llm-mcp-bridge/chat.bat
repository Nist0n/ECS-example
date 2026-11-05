@echo off
setlocal
rem Local llama.cpp model <-> realvirtual Unity MCP bridge.
rem Extra arguments are passed to agent.py, e.g.:  chat.bat --list-tools
rem                                               chat.bat -p "Show scene hierarchy"

set "HERE=%~dp0"
set "ROOT=%HERE%..\.."
set "MCP=%ROOT%\Assets\StreamingAssets\realvirtual-MCP"

if not exist "%MCP%\python\python.exe" (
  echo [error] Embedded python not found: %MCP%\python\python.exe
  exit /b 1
)

set "PYTHONPATH=%MCP%\Lib"
set "PYTHONIOENCODING=utf-8"
set "LOG=%TEMP%\llm-mcp-bridge.log"

echo Server log: %LOG%
"%MCP%\python\python.exe" "%HERE%agent.py" %* 2>"%LOG%"
set "RC=%ERRORLEVEL%"
if not "%RC%"=="0" (
  echo.
  echo [bridge exited with code %RC%] Last log lines:
  powershell -NoProfile -Command "Get-Content -LiteralPath '%LOG%' -Tail 20"
)
endlocal & exit /b %RC%
