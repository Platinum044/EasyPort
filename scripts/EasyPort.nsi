Unicode true
ManifestSupportedOS all
ManifestDPIAware true
RequestExecutionLevel user
SetCompressor zlib
CRCCheck force
!include "MUI2.nsh"
!include "WinVer.nsh"
!include "x64.nsh"
!include "LogicLib.nsh"
!define ARP "Software\Microsoft\Windows\CurrentVersion\Uninstall\EasyPort"
!define RUNKEY "Software\Microsoft\Windows\CurrentVersion\Run"
!define PAGE "https://github.com/Platinum044/EasyPort"
Name "EasyPort ${VERSION}"
BrandingText "EasyPort   |   Platinum044"
!ifdef TEST_EXTRACT
  OutFile "TestSetup.exe"
  InstallDir "$EXEDIR\test-install"
!else
  OutFile "EasyPort-${VERSION}-Setup-x64.exe"
  InstallDir "$LOCALAPPDATA\Programs\EasyPort"
!endif
VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "EasyPort"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "FileVersion" "${VERSION}.0"
VIAddVersionKey "FileDescription" "EasyPort ${VERSION} Setup (Windows 10 and 11 x64)"
VIAddVersionKey "LegalCopyright" "Copyright (c) 2026 Platinum044"
VIAddVersionKey "CompanyName" "Platinum044"
!define MUI_ICON "payload\EasyPort.ico"
!define MUI_UNICON "payload\EasyPort.ico"
!define MUI_ABORTWARNING
!define MUI_LICENSEPAGE_CHECKBOX
!insertmacro MUI_PAGE_LICENSE "payload\Notices\Terms.txt"
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\EasyPort.exe"
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"
!insertmacro MUI_LANGUAGE "SimpChinese"
LangString NeedsWin ${LANG_ENGLISH} "EasyPort requires Windows 10 version 1809 (build 17763) or later on an x64 PC."
LangString NeedsWin ${LANG_SIMPCHINESE} "EasyPort 需要 x64 电脑及 Windows 10 1809（内部版本 17763）或更高版本。"
LangString CloseApp ${LANG_ENGLISH} "Quit EasyPort from the system tray before continuing."
LangString CloseApp ${LANG_SIMPCHINESE} "请先在系统托盘中右键退出 EasyPort。"
!macro LockCheck
  IfFileExists "$INSTDIR\EasyPort.exe" 0 done
  System::Call 'kernel32::CreateFileW(w "$INSTDIR\EasyPort.exe",i 0x40000000,i 0,p 0,i 3,i 128,p 0)p.r0'
  ${If} $0 == -1
    MessageBox MB_ICONEXCLAMATION|MB_OK "$(CloseApp)" /SD IDOK
    SetErrorLevel 2
    Abort
  ${EndIf}
  System::Call 'kernel32::CloseHandle(p r0)'
  done:
!macroend

Function .onInit
  ${IfNot} ${AtLeastBuild} 17763
  ${OrIfNot} ${IsNativeAMD64}
    MessageBox MB_ICONSTOP|MB_OK "$(NeedsWin)" /SD IDOK
    SetErrorLevel 1
    Abort
  ${EndIf}
  !insertmacro LockCheck
FunctionEnd
Function un.onInit
  !insertmacro LockCheck
FunctionEnd

Section "EasyPort"
  SetShellVarContext current
  SetRegView 64
  SetOutPath "$INSTDIR"
  File /r "payload\*.*"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  !ifndef TEST_EXTRACT
    CreateShortCut "$SMPROGRAMS\EasyPort.lnk" "$INSTDIR\EasyPort.exe" "" "$INSTDIR\EasyPort.ico" 0
    WriteRegStr HKCU "${ARP}" "DisplayName" "EasyPort"
    WriteRegStr HKCU "${ARP}" "DisplayVersion" "${VERSION}"
    WriteRegStr HKCU "${ARP}" "Publisher" "Platinum044"
    WriteRegStr HKCU "${ARP}" "URLInfoAbout" "${PAGE}"
    WriteRegStr HKCU "${ARP}" "InstallLocation" "$INSTDIR"
    WriteRegStr HKCU "${ARP}" "DisplayIcon" "$INSTDIR\EasyPort.exe"
    WriteRegStr HKCU "${ARP}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
    WriteRegDWORD HKCU "${ARP}" "NoModify" 1
    WriteRegDWORD HKCU "${ARP}" "NoRepair" 1
    WriteRegDWORD HKCU "${ARP}" "EstimatedSize" ${SIZE_KB}
  !endif
SectionEnd

Section "Uninstall"
  SetShellVarContext current
  SetRegView 64
  !ifndef TEST_EXTRACT
    ReadRegStr $0 HKCU "${RUNKEY}" "EasyPort.DisplayControl"
    ${If} $0 == '"$INSTDIR\EasyPort.exe" --tray'
      DeleteRegValue HKCU "${RUNKEY}" "EasyPort.DisplayControl"
    ${EndIf}
    Delete "$SMPROGRAMS\EasyPort.lnk"
    DeleteRegKey HKCU "${ARP}"
  !endif
  !include "remove-files.nsh"
  Delete "$INSTDIR\Uninstall.exe"

  RMDir "$INSTDIR"
SectionEnd
