@echo off
setlocal
chcp 65001 >nul
cd /d "%~dp0"
echo 承影设计库 · 首次使用
if not exist "承影设计库.exe" goto missing
if not exist "设计库.exe" goto missing
if not exist "前端界面\dist\index.html" goto missing
python -I -B -X utf8 "维护工具\首次使用.py"
if errorlevel 1 goto failed
if /i "%~1"=="--no-start" exit /b 0
start "" "%~dp0承影设计库.exe"
exit /b 0
:missing
echo 这里是源码目录。请按使用说明构建，或下载 Windows 版并完整解压。
:failed
echo 初始化未完成。请查看上面的提示及使用说明。
if /i not "%~1"=="--no-start" pause
exit /b 1
