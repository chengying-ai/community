@echo off
chcp 65001 >nul
cd /d "%~dp0"
if "%~1"=="" (
  start "" "%~dp0承影设计库.exe"
  exit /b
)
python -I -B -X utf8 "维护工具\启动.py" %*
if errorlevel 1 (
  echo 启动失败，请查看以上提示。
  if "%~1"=="" pause
  exit /b 1
)
