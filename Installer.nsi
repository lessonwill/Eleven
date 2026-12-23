Unicode True
RequestExecutionLevel user
!include "MUI2.nsh"
!include "x64.nsh"
!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\lessonwill.Eleven"
Name "Eleven"
OutFile "${OUTPUT}"
InstallDir "$LOCALAPPDATA\Programs\Eleven"
SetCompressor zlib
SetOverwrite on
BrandingText "Eleven ${VERSION}"
VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "Eleven"
VIAddVersionKey "FileDescription" "Eleven Setup (Windows x64)"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" "Copyright (c) 2026 lessonwill"
!define MUI_ICON "Eleven.ico"
!define MUI_UNICON "Eleven.ico"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"
!insertmacro MUI_LANGUAGE "SimpChinese"
LangString WrongArch ${LANG_ENGLISH} "Eleven requires 64-bit Windows."
LangString WrongArch ${LANG_SIMPCHINESE} "Eleven 需要 64 位 Windows。"
LangString CloseApp ${LANG_ENGLISH} "Close Eleven before continuing."
LangString CloseApp ${LANG_SIMPCHINESE} "请先退出 Eleven，再继续。"

!macro CheckRunning
    System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "Local\ElevenRemoteDesktop") p.r0'
    ${If} $0 != 0
        System::Call 'kernel32::CloseHandle(p r0)'
        MessageBox MB_OK|MB_ICONEXCLAMATION "$(CloseApp)" /SD IDOK
        Abort
    ${EndIf}
!macroend

Function .onInit
    ${IfNot} ${RunningX64}
        MessageBox MB_OK|MB_ICONSTOP "$(WrongArch)" /SD IDOK
        Abort
    ${EndIf}
    !insertmacro CheckRunning
FunctionEnd
Function un.onInit
    !insertmacro CheckRunning
FunctionEnd

Section
    SetShellVarContext current
    SetOutPath "$INSTDIR"
    SetCompress off
    File "${STAGE}\Eleven.exe"
    SetCompress auto
    File "${STAGE}\LICENSE"
    File "${STAGE}\README.md"
    File "${STAGE}\connection.example.json"
    File "${STAGE}\Markdig-LICENSE.txt"
    File "${STAGE}\microsoft.netcore.app.runtime.win-x64-LICENSE.txt"
    File "${STAGE}\microsoft.netcore.app.runtime.win-x64-THIRD-PARTY-NOTICES.txt"
    File "${STAGE}\microsoft.windowsdesktop.app.runtime.win-x64-LICENSE.txt"
    WriteUninstaller "$INSTDIR\Uninstall.exe"
    CreateShortcut "$SMPROGRAMS\Eleven.lnk" "$INSTDIR\Eleven.exe"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayName" "Eleven"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayVersion" "${VERSION}"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "Publisher" "lessonwill"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "InstallLocation" "$INSTDIR"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayIcon" "$INSTDIR\Eleven.exe"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
    WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoModify" 1
    WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoRepair" 1
SectionEnd

Section "Uninstall"
    SetShellVarContext current
    Delete "$INSTDIR\Eleven.exe"
    Delete "$INSTDIR\LICENSE"
    Delete "$INSTDIR\README.md"
    Delete "$INSTDIR\connection.example.json"
    Delete "$INSTDIR\Markdig-LICENSE.txt"
    Delete "$INSTDIR\microsoft.netcore.app.runtime.win-x64-LICENSE.txt"
    Delete "$INSTDIR\microsoft.netcore.app.runtime.win-x64-THIRD-PARTY-NOTICES.txt"
    Delete "$INSTDIR\microsoft.windowsdesktop.app.runtime.win-x64-LICENSE.txt"
    Delete "$INSTDIR\Uninstall.exe"
    Delete "$SMPROGRAMS\Eleven.lnk"
    DeleteRegKey HKCU "${UNINSTALL_KEY}"
    RMDir "$INSTDIR"
SectionEnd
