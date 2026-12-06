# -*- coding: utf-8 -*-
Unicode true
!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "FileFunc.nsh"
!include "Sections.nsh"
!include "x64.nsh"
!include "WinVer.nsh"

!ifndef AppVersion
  !define AppVersion "4.5.0"
!endif
!ifndef AppDisplayVersion
  !define AppDisplayVersion "4.5.0"
!endif
!ifndef AppFileVersion
  !define AppFileVersion "4.5.0.0"
!endif
!ifndef GeneratedDir
  !error "Build with Build-Setup.ps1 to generate the exact payload manifest."
!endif
!ifdef InstallerTest
  !define ProductKey "Software\ApriConverter\InstallerTest"
  !define UninstallKey "Software\Microsoft\Windows\CurrentVersion\Uninstall\ApriConverterNSISTest"
  !define MutexName "Local\ApriConverter.NSIS.Test"
  !define ContextVerb "ApriConverterTest"
!else
  !define ProductKey "Software\ApriConverter\Preview2"
  !define UninstallKey "Software\Microsoft\Windows\CurrentVersion\Uninstall\ApriConverterPreview2"
  !define MutexName "Local\ApriConverter.NSIS.Preview2"
  !define ContextVerb "ApriConverter"
!endif

Name "ApriConverter"
OutFile "${SetupOutputDir}\ApriConverter-setup-${AppVersion}-nsis-win-x64.exe"
InstallDir "$LOCALAPPDATA\Programs\ApriConverter 2 Preview"
InstallDirRegKey HKCU "${ProductKey}" "InstallDir"
RequestExecutionLevel user
ManifestDPIAware true
SetCompressor zlib
ShowInstDetails show
ShowUninstDetails show
VIProductVersion "${AppFileVersion}"
VIAddVersionKey /LANG=1049 "ProductName" "ApriConverter"
!ifdef InstallerTest
  VIAddVersionKey /LANG=1049 "FileDescription" "Установка ApriConverter InstallerTest"
!else
  VIAddVersionKey /LANG=1049 "FileDescription" "Установка ApriConverter"
!endif
VIAddVersionKey /LANG=1049 "FileVersion" "${AppFileVersion}"
VIAddVersionKey /LANG=1049 "ProductVersion" "${AppVersion}"
VIAddVersionKey /LANG=1049 "LegalCopyright" "ApriConverter"

; Stock MUI2 pages, resources, typography and native Windows controls.
!define MUI_ABORTWARNING
!define MUI_FINISHPAGE_RUN "$INSTDIR\apriconverter.exe"
!define MUI_FINISHPAGE_RUN_UNCHECKED
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_COMPONENTS
!define MUI_PAGE_CUSTOMFUNCTION_LEAVE CheckDirectory
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_UNPAGE_FINISH
!insertmacro MUI_LANGUAGE "Russian"
!insertmacro MUI_LANGUAGE "English"
!insertmacro MUI_LANGUAGE "Italian"
!insertmacro MUI_LANGUAGE "German"

LangString SecAppName ${LANG_RUSSIAN} "ApriConverter (обязательно)"
LangString SecAppName ${LANG_ENGLISH} "ApriConverter (required)"
LangString SecAppName ${LANG_ITALIAN} "ApriConverter (obbligatorio)"
LangString SecAppName ${LANG_GERMAN} "ApriConverter (erforderlich)"

LangString SecStartName ${LANG_RUSSIAN} "Ярлык в меню «Пуск»"
LangString SecStartName ${LANG_ENGLISH} "Start Menu shortcut"
LangString SecStartName ${LANG_ITALIAN} "Collegamento nel menu Start"
LangString SecStartName ${LANG_GERMAN} "Startmenü-Verknüpfung"

LangString SecDesktopName ${LANG_RUSSIAN} "Ярлык на рабочем столе"
LangString SecDesktopName ${LANG_ENGLISH} "Desktop shortcut"
LangString SecDesktopName ${LANG_ITALIAN} "Collegamento sul desktop"
LangString SecDesktopName ${LANG_GERMAN} "Desktop-Verknüpfung"

LangString SecContextName ${LANG_RUSSIAN} "Контекстное меню Проводника"
LangString SecContextName ${LANG_ENGLISH} "Explorer context menu"
LangString SecContextName ${LANG_ITALIAN} "Menu contestuale di Esplora file"
LangString SecContextName ${LANG_GERMAN} "Explorer-Kontextmenü"

LangString ContextMenuLabel ${LANG_RUSSIAN} "Конвертировать в ApriConverter"
LangString ContextMenuLabel ${LANG_ENGLISH} "Convert with ApriConverter"
LangString ContextMenuLabel ${LANG_ITALIAN} "Converti con ApriConverter"
LangString ContextMenuLabel ${LANG_GERMAN} "Mit ApriConverter konvertieren"

LangString DescSecApp ${LANG_RUSSIAN} "Приложение, FFmpeg, видеоплеер и компоненты загрузки."
LangString DescSecApp ${LANG_ENGLISH} "Application, FFmpeg, video player and download components."
LangString DescSecApp ${LANG_ITALIAN} "Applicazione, FFmpeg, lettore video e componenti di download."
LangString DescSecApp ${LANG_GERMAN} "Anwendung, FFmpeg, Videoplayer und Download-Komponenten."

LangString DescSecStart ${LANG_RUSSIAN} "Добавить ApriConverter в меню «Пуск» текущего пользователя."
LangString DescSecStart ${LANG_ENGLISH} "Add ApriConverter to the current user's Start Menu."
LangString DescSecStart ${LANG_ITALIAN} "Aggiungi ApriConverter al menu Start dell'utente corrente."
LangString DescSecStart ${LANG_GERMAN} "ApriConverter zum Startmenü des aktuellen Benutzers hinzufügen."

LangString DescSecDesktop ${LANG_RUSSIAN} "Добавить ярлык на рабочий стол текущего пользователя."
LangString DescSecDesktop ${LANG_ENGLISH} "Add a shortcut to the current user's Desktop."
LangString DescSecDesktop ${LANG_ITALIAN} "Aggiungi un collegamento sul desktop dell'utente corrente."
LangString DescSecDesktop ${LANG_GERMAN} "Verknüpfung auf dem Desktop des aktuellen Benutzers hinzufügen."

LangString DescSecContext ${LANG_RUSSIAN} "Добавить пункт «Конвертировать в ApriConverter» в меню правой кнопки для видео и аудио."
LangString DescSecContext ${LANG_ENGLISH} "Add 'Convert with ApriConverter' to the right-click menu for video and audio files."
LangString DescSecContext ${LANG_ITALIAN} "Aggiungi 'Converti con ApriConverter' al menu contestuale per video e audio."
LangString DescSecContext ${LANG_GERMAN} "Fügt 'Mit ApriConverter konvertieren' zum Kontextmenü für Video- und Audiodateien hinzu."

LangString MsgCloseApp ${LANG_RUSSIAN} "Закройте ApriConverter и повторите операцию."
LangString MsgCloseApp ${LANG_ENGLISH} "Close ApriConverter and try again."
LangString MsgCloseApp ${LANG_ITALIAN} "Chiudi ApriConverter e riprova."
LangString MsgCloseApp ${LANG_GERMAN} "Schließen Sie ApriConverter und versuchen Sie es erneut."

LangString MsgSetupRunning ${LANG_RUSSIAN} "Установка или удаление ApriConverter уже выполняется."
LangString MsgSetupRunning ${LANG_ENGLISH} "ApriConverter setup or uninstallation is already running."
LangString MsgSetupRunning ${LANG_ITALIAN} "L'installazione o la disinstallazione di ApriConverter è già in corso."
LangString MsgSetupRunning ${LANG_GERMAN} "Die Installation oder Deinstallation von ApriConverter läuft bereits."

LangString MsgNeedX64 ${LANG_RUSSIAN} "Требуется 64-битная Windows 10 или Windows 11."
LangString MsgNeedX64 ${LANG_ENGLISH} "64-bit Windows 10 or Windows 11 is required."
LangString MsgNeedX64 ${LANG_ITALIAN} "È richiesto Windows 10 o Windows 11 a 64 bit."
LangString MsgNeedX64 ${LANG_GERMAN} "64-Bit Windows 10 oder Windows 11 ist erforderlich."

LangString MsgNeedWin10 ${LANG_RUSSIAN} "Требуется Windows 10 или новее."
LangString MsgNeedWin10 ${LANG_ENGLISH} "Windows 10 or newer is required."
LangString MsgNeedWin10 ${LANG_ITALIAN} "È richiesto Windows 10 o versioni successive."
LangString MsgNeedWin10 ${LANG_GERMAN} "Windows 10 oder neuer ist erforderlich."

LangString MsgUninstallFirst ${LANG_RUSSIAN} "Сначала удалите существующую установку, чтобы выбрать другую папку."
LangString MsgUninstallFirst ${LANG_ENGLISH} "Uninstall the existing installation first to choose a different folder."
LangString MsgUninstallFirst ${LANG_ITALIAN} "Disinstalla prima l'installazione esistente per scegliere un'altra cartella."
LangString MsgUninstallFirst ${LANG_GERMAN} "Deinstallieren Sie zuerst die bestehende Installation, um einen anderen Ordner zu wählen."

LangString MsgEmptyFolder ${LANG_RUSSIAN} "Выберите пустую папку или папку существующей установки этой версии ApriConverter."
LangString MsgEmptyFolder ${LANG_ENGLISH} "Choose an empty folder or an existing installation folder of this ApriConverter version."
LangString MsgEmptyFolder ${LANG_ITALIAN} "Scegli una cartella vuota o la cartella di un'installazione esistente di questa versione di ApriConverter."
LangString MsgEmptyFolder ${LANG_GERMAN} "Wählen Sie einen leeren Ordner oder den Ordner einer bestehenden Installation dieser ApriConverter-Version."

LangString MsgForeignUninst ${LANG_RUSSIAN} "Этот деинсталлятор не принадлежит зарегистрированной установке."
LangString MsgForeignUninst ${LANG_ENGLISH} "This uninstaller does not belong to the registered installation."
LangString MsgForeignUninst ${LANG_ITALIAN} "Questo programma di disinstallazione non appartiene all'installazione registrata."
LangString MsgForeignUninst ${LANG_GERMAN} "Dieses Deinstallationsprogramm gehört nicht zur registrierten Installation."

LangString MsgMissingInstall ${LANG_RUSSIAN} "Не найдены сведения об этой установке ApriConverter."
LangString MsgMissingInstall ${LANG_ENGLISH} "No installation metadata was found for this ApriConverter copy."
LangString MsgMissingInstall ${LANG_ITALIAN} "Nessuna informazione trovata per questa installazione di ApriConverter."
LangString MsgMissingInstall ${LANG_GERMAN} "Für diese ApriConverter-Installation wurden keine Daten gefunden."

Var SetupMutex

Section "$(SecAppName)" SecApp
  SectionIn RO
  SetShellVarContext current
  SetRegView 64
  Call CheckDirectory
  SetOutPath "$INSTDIR"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  WriteINIStr "$INSTDIR\apri-install.ini" "Setup" "ProductKey" "${ProductKey}"
  !include "${GeneratedDir}\install-files.nsh"
  SetOutPath "$INSTDIR"
  WriteRegStr HKCU "${ProductKey}" "InstallDir" "$INSTDIR"
  WriteRegStr HKCU "${UninstallKey}" "DisplayName" "ApriConverter ${AppDisplayVersion}"
  WriteRegStr HKCU "${UninstallKey}" "DisplayVersion" "${AppDisplayVersion}"
  WriteRegStr HKCU "${UninstallKey}" "Publisher" "ApriConverter"
  WriteRegStr HKCU "${UninstallKey}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UninstallKey}" "DisplayIcon" "$INSTDIR\apriconverter.exe"
  WriteRegStr HKCU "${UninstallKey}" "UninstallString" '$\"$INSTDIR\Uninstall.exe$\"'
  WriteRegStr HKCU "${UninstallKey}" "QuietUninstallString" '$\"$INSTDIR\Uninstall.exe$\" /S'
  WriteRegDWORD HKCU "${UninstallKey}" "EstimatedSize" ${InstalledSizeKB}
  WriteRegDWORD HKCU "${UninstallKey}" "NoModify" 1
  WriteRegDWORD HKCU "${UninstallKey}" "NoRepair" 1
SectionEnd

Section "$(SecStartName)" SecStart
  CreateDirectory "$SMPROGRAMS\ApriConverter 2 Preview"
  CreateShortcut "$SMPROGRAMS\ApriConverter 2 Preview\ApriConverter.lnk" "$INSTDIR\apriconverter.exe"
  WriteINIStr "$INSTDIR\apri-install.ini" "Shortcuts" "StartMenu" "1"
SectionEnd

Section /o "$(SecDesktopName)" SecDesktop
  CreateShortcut "$DESKTOP\ApriConverter 2 Preview.lnk" "$INSTDIR\apriconverter.exe"
  WriteINIStr "$INSTDIR\apri-install.ini" "Shortcuts" "Desktop" "1"
SectionEnd

Section /o "$(SecContextName)" SecContext
  WriteRegStr HKCU "Software\Classes\SystemFileAssociations\video\shell\${ContextVerb}" "" "$(ContextMenuLabel)"
  WriteRegStr HKCU "Software\Classes\SystemFileAssociations\video\shell\${ContextVerb}" "Icon" '"$INSTDIR\apriconverter.exe",0'
  WriteRegStr HKCU "Software\Classes\SystemFileAssociations\video\shell\${ContextVerb}\command" "" '"$INSTDIR\apriconverter.exe" "%1"'
  WriteRegStr HKCU "Software\Classes\SystemFileAssociations\audio\shell\${ContextVerb}" "" "$(ContextMenuLabel)"
  WriteRegStr HKCU "Software\Classes\SystemFileAssociations\audio\shell\${ContextVerb}" "Icon" '"$INSTDIR\apriconverter.exe",0'
  WriteRegStr HKCU "Software\Classes\SystemFileAssociations\audio\shell\${ContextVerb}\command" "" '"$INSTDIR\apriconverter.exe" "%1"'
  WriteINIStr "$INSTDIR\apri-install.ini" "Shell" "ContextMenu" "1"
SectionEnd

!insertmacro MUI_FUNCTION_DESCRIPTION_BEGIN
  !insertmacro MUI_DESCRIPTION_TEXT ${SecApp} "$(DescSecApp)"
  !insertmacro MUI_DESCRIPTION_TEXT ${SecStart} "$(DescSecStart)"
  !insertmacro MUI_DESCRIPTION_TEXT ${SecDesktop} "$(DescSecDesktop)"
  !insertmacro MUI_DESCRIPTION_TEXT ${SecContext} "$(DescSecContext)"
!insertmacro MUI_FUNCTION_DESCRIPTION_END

!macro CheckRunning
  System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "Local\apriconverter.preview.running") p.r0'
  ${If} $0 != 0
    System::Call 'kernel32::CloseHandle(p r0)'
    MessageBox MB_OK|MB_ICONINFORMATION "$(MsgCloseApp)" /SD IDOK
    SetErrorLevel 2
    Abort
  ${EndIf}
  System::Call 'kernel32::CreateMutexW(p 0, i 0, w "${MutexName}") p.r0 ?e'
  Pop $1
  StrCpy $SetupMutex $0
  ${If} $1 = 183
    MessageBox MB_OK|MB_ICONINFORMATION "$(MsgSetupRunning)" /SD IDOK
    SetErrorLevel 2
    Abort
  ${EndIf}
!macroend

Function .onInit
  !insertmacro MUI_LANGDLL_DISPLAY
  SetShellVarContext current
  SetRegView 64
  ${IfNot} ${RunningX64}
    MessageBox MB_OK|MB_ICONSTOP "$(MsgNeedX64)" /SD IDOK
    SetErrorLevel 2
    Abort
  ${EndIf}
  ${IfNot} ${AtLeastWin10}
    MessageBox MB_OK|MB_ICONSTOP "$(MsgNeedWin10)" /SD IDOK
    SetErrorLevel 2
    Abort
  ${EndIf}
  !insertmacro CheckRunning
  ${GetParameters} $0
  ClearErrors
  ${GetOptions} $0 "/NOICONS" $1
  ${IfNot} ${Errors}
    !insertmacro UnselectSection ${SecStart}
    !insertmacro UnselectSection ${SecDesktop}
  ${EndIf}
FunctionEnd

; Reject a folder owned by another installer before any files are written.
Function CheckDirectory
  ReadRegStr $4 HKCU "${ProductKey}" "InstallDir"
  ${If} $4 != ""
  ${AndIf} $4 != $INSTDIR
    IfFileExists "$4\Uninstall.exe" 0 directory_registration_ok
    MessageBox MB_OK|MB_ICONEXCLAMATION "$(MsgUninstallFirst)" /SD IDOK
    SetErrorLevel 2
    Abort
  ${EndIf}
  directory_registration_ok:
  StrCpy $0 "$INSTDIR"
  ${GetRoot} "$0" $1
  ${If} $0 == $1
  ${OrIf} $0 == "$1\"
    SetErrorLevel 2
    Abort
  ${EndIf}
  ReadINIStr $1 "$INSTDIR\apri-install.ini" "Setup" "ProductKey"
  ${If} $1 == "${ProductKey}"
    Return
  ${EndIf}
  ClearErrors
  FindFirst $2 $3 "$INSTDIR\*"
  ${If} ${Errors}
    ClearErrors
    Return
  ${EndIf}
  directory_loop:
    ${If} $3 == ""
      FindClose $2
      Return
    ${EndIf}
    ${If} $3 != "."
    ${AndIf} $3 != ".."
      FindClose $2
      MessageBox MB_OK|MB_ICONEXCLAMATION "$(MsgEmptyFolder)" /SD IDOK
      SetErrorLevel 2
      Abort
    ${EndIf}
    FindNext $2 $3
    Goto directory_loop
FunctionEnd

Function .onInstFailed
  SetErrorLevel 1
FunctionEnd

Function un.onInit
  SetShellVarContext current
  SetRegView 64
  ReadRegStr $1 HKCU "${ProductKey}" "InstallDir"
  ${If} $1 != ""
    GetFullPathName $1 "$1"
    GetFullPathName $2 "$INSTDIR"
    ${If} $1 != $2
      MessageBox MB_OK|MB_ICONSTOP "$(MsgForeignUninst)" /SD IDOK
      SetErrorLevel 2
      Abort
    ${EndIf}
  ${EndIf}
  ReadINIStr $0 "$INSTDIR\apri-install.ini" "Setup" "ProductKey"
  ${If} $0 != "${ProductKey}"
    MessageBox MB_OK|MB_ICONSTOP "$(MsgMissingInstall)" /SD IDOK
    SetErrorLevel 2
    Abort
  ${EndIf}
  !insertmacro CheckRunning
FunctionEnd

Section "Uninstall"
  SetShellVarContext current
  SetRegView 64
  ReadINIStr $0 "$INSTDIR\apri-install.ini" "Shortcuts" "Desktop"
  ${If} $0 == "1"
    Delete "$DESKTOP\ApriConverter 2 Preview.lnk"
  ${EndIf}
  ReadINIStr $0 "$INSTDIR\apri-install.ini" "Shortcuts" "StartMenu"
  ${If} $0 == "1"
    Delete "$SMPROGRAMS\ApriConverter 2 Preview\ApriConverter.lnk"
    RMDir "$SMPROGRAMS\ApriConverter 2 Preview"
  ${EndIf}
  ReadINIStr $0 "$INSTDIR\apri-install.ini" "Shell" "ContextMenu"
  ${If} $0 == "1"
    DeleteRegKey HKCU "Software\Classes\SystemFileAssociations\video\shell\${ContextVerb}"
    DeleteRegKey HKCU "Software\Classes\SystemFileAssociations\audio\shell\${ContextVerb}"
  ${EndIf}
  !include "${GeneratedDir}\uninstall-files.nsh"
  Delete "$INSTDIR\apri-install.ini"
  Delete "$INSTDIR\Uninstall.exe"
  DeleteRegKey HKCU "${UninstallKey}"
  DeleteRegKey HKCU "${ProductKey}"
  SetOutPath "$TEMP"
  RMDir "$INSTDIR"
  ; Keep an ownership marker only when user data or other files remain.
  IfFileExists "$INSTDIR\*.*" 0 +2
    WriteINIStr "$INSTDIR\apri-install.ini" "Setup" "ProductKey" "${ProductKey}"
SectionEnd

