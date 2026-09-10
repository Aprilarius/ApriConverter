; ApriConverter installer script (NSIS)
; Builds a single setup.exe from the self-contained win-x64 publish output.
; Replaces the previous Inno Setup script (ApriConverter.iss, kept for reference) —
; from this build onward, NSIS is the installer toolchain for this project.

!include "MUI2.nsh"
!include "nsDialogs.nsh"

!define MUI_ICON "..\src\ApriConverter.App\Assets\app.ico"
!define MUI_UNICON "..\src\ApriConverter.App\Assets\app.ico"

Name "ApriConverter"
OutFile "Output\ApriConverterSetup.exe"
InstallDir "$PROGRAMFILES64\ApriConverter"
InstallDirRegKey HKLM "Software\ApriConverter" "InstallDir"
RequestExecutionLevel admin
Unicode true
SetCompressor /SOLID lzma

VIProductVersion "1.5.0.0"
VIAddVersionKey "ProductName" "ApriConverter"
VIAddVersionKey "ProductVersion" "1.5.0"
VIAddVersionKey "CompanyName" "ApriConverter"
VIAddVersionKey "FileVersion" "1.5.0"
VIAddVersionKey "FileDescription" "ApriConverter Setup"

Var DesktopShortcutCheckbox
Var CreateDesktopShortcut

; A directory page has no room for extra controls in the stock MUI2 flow, so the desktop-
; shortcut choice gets its own small custom page instead of crowding DIRECTORY —
; functionally the same opt-in the Inno script offered via its [Tasks] "desktopicon" entry
; (unchecked by default there too).
Function DesktopShortcutPageCreate
  StrCpy $CreateDesktopShortcut 0
  nsDialogs::Create 1018
  Pop $0
  ${If} $0 == error
    Abort
  ${EndIf}
  ${NSD_CreateCheckbox} 0 0 100% 12u "Создать значок на рабочем столе"
  Pop $DesktopShortcutCheckbox
  nsDialogs::Show
FunctionEnd

Function DesktopShortcutPageLeave
  ${NSD_GetState} $DesktopShortcutCheckbox $CreateDesktopShortcut
FunctionEnd

; ---- Modern UI pages (order here is the actual wizard order) ----
!define MUI_ABORTWARNING
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY

PageEx custom
  PageCallbacks DesktopShortcutPageCreate DesktopShortcutPageLeave
PageExEnd

!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\ApriConverter.App.exe"
!define MUI_FINISHPAGE_RUN_TEXT "Запустить ApriConverter"
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

; Russian first so it's the default when the OS locale is Russian — NSIS picks the
; first !insertmacro MUI_LANGUAGE as the fallback/default language.
!insertmacro MUI_LANGUAGE "Russian"
!insertmacro MUI_LANGUAGE "English"

Section "-Main" SEC_MAIN
  SetOutPath "$INSTDIR"
  ; Recursively bundle everything dotnet publish produced (framework DLLs, tools\ffmpeg,
  ; tools\yt-dlp, tools\video2x, satellite-language resource folders — the exact same
  ; source tree the old [Files] "{#MyPublishDir}\*" line in the Inno script pulled from).
  File /r "..\publish\App\*.*"

  WriteRegStr HKLM "Software\ApriConverter" "InstallDir" "$INSTDIR"
  WriteUninstaller "$INSTDIR\Uninstall.exe"

  CreateDirectory "$SMPROGRAMS\ApriConverter"
  CreateShortCut "$SMPROGRAMS\ApriConverter\ApriConverter.lnk" "$INSTDIR\ApriConverter.App.exe"
  CreateShortCut "$SMPROGRAMS\ApriConverter\Uninstall ApriConverter.lnk" "$INSTDIR\Uninstall.exe"

  ${If} $CreateDesktopShortcut == 1
    CreateShortCut "$DESKTOP\ApriConverter.lnk" "$INSTDIR\ApriConverter.App.exe"
  ${EndIf}

  ; Standard Add/Remove Programs registration.
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\ApriConverter" "DisplayName" "ApriConverter"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\ApriConverter" "DisplayVersion" "1.5.0"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\ApriConverter" "Publisher" "ApriConverter"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\ApriConverter" "DisplayIcon" "$INSTDIR\ApriConverter.App.exe"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\ApriConverter" "UninstallString" "$INSTDIR\Uninstall.exe"
  WriteRegDWORD HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\ApriConverter" "NoModify" 1
  WriteRegDWORD HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\ApriConverter" "NoRepair" 1
SectionEnd

Section "Uninstall"
  RMDir /r "$INSTDIR"
  Delete "$SMPROGRAMS\ApriConverter\ApriConverter.lnk"
  Delete "$SMPROGRAMS\ApriConverter\Uninstall ApriConverter.lnk"
  RMDir "$SMPROGRAMS\ApriConverter"
  Delete "$DESKTOP\ApriConverter.lnk"
  DeleteRegKey HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\ApriConverter"
  DeleteRegKey HKLM "Software\ApriConverter"
SectionEnd
