; ApriConverter installer script (NSIS)
; Builds a single setup.exe from the self-contained win-x64 publish output.
; Replaces the previous Inno Setup script (ApriConverter.iss, kept for reference) —
; from this build onward, NSIS is the installer toolchain for this project.

!include "MUI2.nsh"
!include "nsDialogs.nsh"

!define APP_VERSION "1.5.0"

!define MUI_ICON "..\src\ApriConverter.App\Assets\app.ico"
!define MUI_UNICON "..\src\ApriConverter.App\Assets\app.ico"

Name "ApriConverter"
OutFile "Output\ApriConverterSetup.exe"
InstallDir "$PROGRAMFILES64\ApriConverter"
InstallDirRegKey HKLM "Software\ApriConverter" "InstallDir"
RequestExecutionLevel admin
Unicode true
SetCompressor /SOLID lzma

VIProductVersion "${APP_VERSION}.0"
VIAddVersionKey "ProductName" "ApriConverter"
VIAddVersionKey "ProductVersion" "${APP_VERSION}"
VIAddVersionKey "CompanyName" "ApriConverter"
VIAddVersionKey "FileVersion" "${APP_VERSION}"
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
  ; $(DESKTOP_SHORTCUT_LABEL) — a LangString (defined below), not a hardcoded literal: an
  ; English-language install previously showed this one page's text in Cyrillic regardless of
  ; the MUI_LANGUAGE the user picked (found in code review).
  ${NSD_CreateCheckbox} 0 0 100% 12u "$(DESKTOP_SHORTCUT_LABEL)"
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

; "Page custom Create Leave" — MUI2's own documented idiom — not the older "PageEx custom ...
; PageExEnd" form (which predates MUI2 and can confuse its page-index bookkeeping, e.g. Back-
; button behavior across a mix of MUI and non-MUI pages; found in code review).
Page custom DesktopShortcutPageCreate DesktopShortcutPageLeave

!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\ApriConverter.App.exe"
!define MUI_FINISHPAGE_RUN_TEXT "$(FINISH_RUN_TEXT)"
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

; Russian first so it's the default when the OS locale is Russian — NSIS picks the
; first !insertmacro MUI_LANGUAGE as the fallback/default language.
!insertmacro MUI_LANGUAGE "Russian"
!insertmacro MUI_LANGUAGE "English"

; Both of this script's own custom strings — the Finish page's "Run" checkbox text (the other
; MUI2 strings are already localized out of the box, this one is authored by us) and the
; desktop-shortcut checkbox on the custom page — previously hardcoded to Russian literals,
; so an English-language install showed Cyrillic on both regardless of the MUI_LANGUAGE the
; user picked (found in code review).
LangString FINISH_RUN_TEXT ${LANG_RUSSIAN} "Запустить ApriConverter"
LangString FINISH_RUN_TEXT ${LANG_ENGLISH} "Launch ApriConverter"
LangString DESKTOP_SHORTCUT_LABEL ${LANG_RUSSIAN} "Создать значок на рабочем столе"
LangString DESKTOP_SHORTCUT_LABEL ${LANG_ENGLISH} "Create a desktop shortcut"

Section "-Main" SEC_MAIN
  ; Without this, $DESKTOP/$SMPROGRAMS resolve to NSIS's default "current user" context — under
  ; UAC over-the-shoulder elevation (RequestExecutionLevel admin, above) that's the ELEVATING
  ; ADMIN's profile, not the logged-in user's, so shortcuts land on the wrong desktop entirely
  ; (found in code review). "all" matches every other install decision here (HKLM registration,
  ; $PROGRAMFILES64) — a genuinely system-wide install, not a per-user one.
  SetShellVarContext all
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
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\ApriConverter" "DisplayVersion" "${APP_VERSION}"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\ApriConverter" "Publisher" "ApriConverter"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\ApriConverter" "DisplayIcon" "$INSTDIR\ApriConverter.App.exe"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\ApriConverter" "UninstallString" "$INSTDIR\Uninstall.exe"
  WriteRegDWORD HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\ApriConverter" "NoModify" 1
  WriteRegDWORD HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\ApriConverter" "NoRepair" 1
SectionEnd

Section "Uninstall"
  ; Must match the install section's context (see its own comment) — otherwise the uninstaller's
  ; Delete "$DESKTOP\..." silently targets the wrong profile's desktop and never actually removes
  ; the shortcut the installer created.
  SetShellVarContext all
  RMDir /r "$INSTDIR"
  Delete "$SMPROGRAMS\ApriConverter\ApriConverter.lnk"
  Delete "$SMPROGRAMS\ApriConverter\Uninstall ApriConverter.lnk"
  RMDir "$SMPROGRAMS\ApriConverter"
  Delete "$DESKTOP\ApriConverter.lnk"
  DeleteRegKey HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\ApriConverter"
  DeleteRegKey HKLM "Software\ApriConverter"
SectionEnd
