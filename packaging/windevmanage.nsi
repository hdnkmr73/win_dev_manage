Unicode true
!include "MUI2.nsh"
!include "x64.nsh"
!include "WinVer.nsh"

Name "デバイス・ドライバー管理"
OutFile "..\dist\WinDevManage-Setup-x64.exe"
InstallDir "$PROGRAMFILES64\WinDevManage"
RequestExecutionLevel admin
SetCompressor /SOLID lzma

!define MUI_ABORTWARNING
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "Japanese"

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_OK "x64 の Windows が必要です。"
    Abort
  ${EndIf}
  ${IfNot} ${AtLeastWin10}
    MessageBox MB_OK "Windows 11 Pro x64 が対象です。"
    Abort
  ${EndIf}
  ReadRegStr $0 HKLM "SOFTWARE\Microsoft\Windows NT\CurrentVersion" "CurrentBuildNumber"
  IntCmp $0 22000 +3 +3 0
    MessageBox MB_OK "Windows 11 (ビルド 22000 以降) が必要です。"
    Abort
FunctionEnd

Section "Install"
  SetOutPath "$INSTDIR"
  File /r "..\dist\publish\*.*"
  WriteUninstaller "$INSTDIR\Uninstall.exe"

  CreateDirectory "$SMPROGRAMS\デバイス・ドライバー管理"
  CreateShortCut "$SMPROGRAMS\デバイス・ドライバー管理\デバイス・ドライバー管理.lnk" "$INSTDIR\WinDevManage.exe"
  CreateShortCut "$SMPROGRAMS\デバイス・ドライバー管理\アンインストール.lnk" "$INSTDIR\Uninstall.exe"
  CreateShortCut "$DESKTOP\デバイス・ドライバー管理.lnk" "$INSTDIR\WinDevManage.exe"

  ReadEnvStr $1 PROGRAMDATA
  CreateDirectory "$1\WinDevManage"

  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\WinDevManage" "DisplayName" "デバイス・ドライバー管理"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\WinDevManage" "UninstallString" "$INSTDIR\Uninstall.exe"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\WinDevManage" "DisplayVersion" "1.0.0"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\WinDevManage" "Publisher" "win_dev_manage"
  WriteRegDWORD HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\WinDevManage" "NoModify" 1
  WriteRegDWORD HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\WinDevManage" "NoRepair" 1
SectionEnd

Section "Uninstall"
  Delete "$DESKTOP\デバイス・ドライバー管理.lnk"
  Delete "$SMPROGRAMS\デバイス・ドライバー管理\デバイス・ドライバー管理.lnk"
  Delete "$SMPROGRAMS\デバイス・ドライバー管理\アンインストール.lnk"
  RMDir "$SMPROGRAMS\デバイス・ドライバー管理"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir /r "$INSTDIR"
  DeleteRegKey HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\WinDevManage"
  ; 利用者データと退避ファイルは残す。利用者が確認して削除する。
SectionEnd
