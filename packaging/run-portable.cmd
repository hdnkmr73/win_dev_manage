@echo off
setlocal
cd /d "%~dp0"
if exist "%~dp0..\app\WinDevManage.exe" (
  start "" "%~dp0..\app\WinDevManage.exe"
  exit /b 0
)
if exist "%~dp0..\dist\publish\WinDevManage.exe" (
  start "" "%~dp0..\dist\publish\WinDevManage.exe"
  exit /b 0
)
echo WinDevManage.exe が見つかりません。app フォルダーごと配置してください。
exit /b 1
