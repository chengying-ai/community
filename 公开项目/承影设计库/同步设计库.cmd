@echo off
setlocal
for /f "tokens=2 delims=:" %%i in ('chcp') do set "oldcp=%%i"
chcp 65001 >nul
python -I -B -X utf8 "%~dp0维护工具\同步.py" %*
set "result=%errorlevel%"
if "%~1"=="" if not "%result%"=="0" pause
if defined oldcp chcp %oldcp% >nul
exit /b %result%
