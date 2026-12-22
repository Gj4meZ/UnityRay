Unicode true
!include "MUI2.nsh"
!include "x64.nsh"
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
