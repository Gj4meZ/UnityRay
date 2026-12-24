Unicode true
!include "MUI2.nsh"
!include "x64.nsh"
!include "FileFunc.nsh"
Var Updating
Name "UnityRay"
OutFile "${OUTPUT}\UnityRay-${VERSION}-windows-x64-setup.exe"
RequestExecutionLevel user
InstallDir "$LOCALAPPDATA\Programs\UnityRay"
SetCompressor /SOLID lzma
VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "UnityRay"
VIAddVersionKey "FileDescription" "UnityRay installer for Windows x64"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" "UnityRay contributors"
!define ARP "Software\Microsoft\Windows\CurrentVersion\Uninstall\UnityRay"
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP "UnityRay requires 64-bit Windows."
    Abort
  ${EndIf}
  StrCpy $Updating 0
  ${GetParameters} $0
  ClearErrors
  ${GetOptions} $0 "/UNITYRAY_PID=" $1
  IfErrors done
  System::Call 'kernel32::OpenProcess(i 0x100000, i 0, i r1) p.r2'
  StrCmp $2 0 failed
  System::Call 'kernel32::OpenEventW(i 2, i 0, w "Local\UnityRay.Update.$1") p.r3'
  StrCmp $3 0 failed
  System::Call 'kernel32::SetEvent(p r3)'
  System::Call 'kernel32::CloseHandle(p r3)'
  System::Call 'kernel32::WaitForSingleObject(p r2, i 60000) i.r4'
  System::Call 'kernel32::CloseHandle(p r2)'
  StrCmp $4 0 0 failed
  StrCpy $Updating 1
  Goto done
  failed:
    SetErrorLevel 2
    Abort
  done:
FunctionEnd

Function .onInstSuccess
  StrCmp $Updating 1 0 done
  Exec '"$INSTDIR\UnityRay.exe"'
  done:
FunctionEnd

Function .onInstFailed
  StrCmp $Updating 1 0 done
  MessageBox MB_ICONSTOP "UnityRay could not finish the update. Close any running cores and run the installer again."
  done:
FunctionEnd

Section
  SetOutPath "$INSTDIR"
  File /r "${STAGE}\UnityRay\*"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateShortcut "$SMPROGRAMS\UnityRay.lnk" "$INSTDIR\UnityRay.exe"
  WriteRegStr HKCU "${ARP}" "DisplayName" "UnityRay"
  WriteRegStr HKCU "${ARP}" "DisplayIcon" "$INSTDIR\UnityRay.exe"
  WriteRegStr HKCU "${ARP}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${ARP}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
SectionEnd

Section "Uninstall"
  !include "${STAGE}\remove.nsh"
  Delete "$SMPROGRAMS\UnityRay.lnk"
  DeleteRegKey HKCU "${ARP}"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
SectionEnd
