# -*- coding: utf-8 -*-
Unicode true
!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "FileFunc.nsh"
!include "Sections.nsh"
!include "x64.nsh"
!include "WinVer.nsh"

!ifndef AppVersion
  !define AppVersion "2.8.0"
!endif
!ifndef AppDisplayVersion
  !define AppDisplayVersion "2.8.0"
!endif
!ifndef AppFileVersion
  !define AppFileVersion "2.8.0.0"
!endif
!ifndef GeneratedDir
  !error "Build with Build-Setup.ps1 to generate the exact payload manifest."
!endif
!ifdef InstallerTest
  !define ProductKey "Software\ApriConverter\InstallerTest"
  !define UninstallKey "Software\Microsoft\Windows\CurrentVersion\Uninstall\ApriConverterNSISTest"
  !define MutexName "Local\ApriConverter.NSIS.Test"
!else
  !define ProductKey "Software\ApriConverter\Preview2"
  !define UninstallKey "Software\Microsoft\Windows\CurrentVersion\Uninstall\ApriConverterPreview2"
  !define MutexName "Local\ApriConverter.NSIS.Preview2"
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

Var SetupMutex

Section "ApriConverter (обязательно)" SecApp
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

Section "Ярлык в меню «Пуск»" SecStart
  CreateDirectory "$SMPROGRAMS\ApriConverter 2 Preview"
  CreateShortcut "$SMPROGRAMS\ApriConverter 2 Preview\ApriConverter.lnk" "$INSTDIR\apriconverter.exe"
  WriteINIStr "$INSTDIR\apri-install.ini" "Shortcuts" "StartMenu" "1"
SectionEnd

Section /o "Ярлык на рабочем столе" SecDesktop
  CreateShortcut "$DESKTOP\ApriConverter 2 Preview.lnk" "$INSTDIR\apriconverter.exe"
  WriteINIStr "$INSTDIR\apri-install.ini" "Shortcuts" "Desktop" "1"
SectionEnd

!insertmacro MUI_FUNCTION_DESCRIPTION_BEGIN
  !insertmacro MUI_DESCRIPTION_TEXT ${SecApp} "Приложение, FFmpeg, видеоплеер и компоненты загрузки."
  !insertmacro MUI_DESCRIPTION_TEXT ${SecStart} "Добавить ApriConverter в меню «Пуск» текущего пользователя."
  !insertmacro MUI_DESCRIPTION_TEXT ${SecDesktop} "Добавить ярлык на рабочий стол текущего пользователя."
!insertmacro MUI_FUNCTION_DESCRIPTION_END

!macro CheckRunning
  System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "Local\apriconverter.preview.running") p.r0'
  ${If} $0 != 0
    System::Call 'kernel32::CloseHandle(p r0)'
    MessageBox MB_OK|MB_ICONINFORMATION "Закройте ApriConverter и повторите операцию." /SD IDOK
    SetErrorLevel 2
    Abort
  ${EndIf}
  System::Call 'kernel32::CreateMutexW(p 0, i 0, w "${MutexName}") p.r0 ?e'
  Pop $1
  StrCpy $SetupMutex $0
  ${If} $1 = 183
    MessageBox MB_OK|MB_ICONINFORMATION "Установка или удаление ApriConverter уже выполняется." /SD IDOK
    SetErrorLevel 2
    Abort
  ${EndIf}
!macroend

Function .onInit
  SetShellVarContext current
  SetRegView 64
  ${IfNot} ${RunningX64}
    MessageBox MB_OK|MB_ICONSTOP "Требуется 64-битная Windows 10 или Windows 11." /SD IDOK
    SetErrorLevel 2
    Abort
  ${EndIf}
  ${IfNot} ${AtLeastWin10}
    MessageBox MB_OK|MB_ICONSTOP "Требуется Windows 10 или новее." /SD IDOK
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
    MessageBox MB_OK|MB_ICONEXCLAMATION "Сначала удалите существующую установку, чтобы выбрать другую папку." /SD IDOK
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
      MessageBox MB_OK|MB_ICONEXCLAMATION "Выберите пустую папку или папку существующей установки этой версии ApriConverter." /SD IDOK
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
      MessageBox MB_OK|MB_ICONSTOP "Этот деинсталлятор не принадлежит зарегистрированной установке." /SD IDOK
      SetErrorLevel 2
      Abort
    ${EndIf}
  ${EndIf}
  ReadINIStr $0 "$INSTDIR\apri-install.ini" "Setup" "ProductKey"
  ${If} $0 != "${ProductKey}"
    MessageBox MB_OK|MB_ICONSTOP "Не найдены сведения об этой установке ApriConverter." /SD IDOK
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

