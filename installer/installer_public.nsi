Unicode true
ManifestDPIAware true
SetCompressor /SOLID lzma
SetCompressorDictSize 64
!include "MUI2.nsh"
!define APP_NAME "BoxProxy Smart"
!define APP_VERSION "1.4.4"
!define APP_EXE "BoxProxyPC.exe"
!define APP_PUBLISHER "BoxProxy Smart (open source)"
!define UNINST_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\BoxProxySmart"
!define UNINST_ROOT "Software\BoxProxySmart"
Name "${APP_NAME} ${APP_VERSION}"
OutFile "..\out\BoxProxy-Smart-Setup-v1.4.4-public.exe"
InstallDir "$LOCALAPPDATA\Programs\BoxProxyPC"
InstallDirRegKey HKCU "${UNINST_ROOT}" "InstallDir"
RequestExecutionLevel admin
BrandingText "BoxProxy Smart · 安装程序（AI 生成 · 开源）"
ShowInstDetails show
ShowUninstDetails show
VIProductVersion "1.4.4.0"
VIAddVersionKey "ProductName" "BoxProxy Smart"
VIAddVersionKey "FileDescription" "BoxProxy Smart 安装程序（公开版）"
VIAddVersionKey "CompanyName" "BoxProxy Smart (open source)"
VIAddVersionKey "FileVersion" "1.4.4"
VIAddVersionKey "ProductVersion" "1.4.4"
VIAddVersionKey "LegalCopyright" "MIT / GPL-3.0 components; see THIRD_PARTY_NOTICES"

!define MUI_ABORTWARNING
!define MUI_ICON "public_payload\assets\app.ico"
!define MUI_UNICON "public_payload\assets\app.ico"
!define MUI_WELCOMEPAGE_TITLE "欢迎安装 ${APP_NAME} ${APP_VERSION}"
!define MUI_WELCOMEPAGE_TEXT "本向导将把 ${APP_NAME} ${APP_VERSION}（公开版）安装到你的电脑。$\r$\n$\r$\n本软件由 AI 辅助生成，仅供学习交流（不喜勿喷）。公开版不包含任何机场订阅/节点/凭据，安装后请在「订阅」页添加你自己的订阅。$\r$\n$\r$\n点击「下一步」继续。"
!define MUI_DIRECTORYPAGE_TEXT_TOP "请选择 ${APP_NAME} 的安装位置。点击「浏览…」可以更改到任意文件夹（例如 D:\BoxProxy Smart）。$\r$\n$\r$\n安装需要约 140 MB 磁盘空间；自定义位置不影响桌面/开始菜单快捷方式与卸载。"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_TITLE "${APP_NAME} 安装完成"
!define MUI_FINISHPAGE_TEXT "${APP_NAME} ${APP_VERSION} 已安装完成。$\r$\n$\r$\n桌面和开始菜单已创建快捷方式。公开版不含任何订阅/节点，首次启动后请在「订阅」页添加自己的 Clash/Mihomo 订阅链接或本地配置文件。$\r$\n$\r$\n软件由 AI 辅助生成，仅供学习交流，不喜勿喷；组件与许可见安装目录 THIRD_PARTY_NOTICES.md。"
!define MUI_FINISHPAGE_RUN "$INSTDIR\${APP_EXE}"
!define MUI_FINISHPAGE_RUN_TEXT "立即运行 ${APP_NAME}"
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "SimpChinese"

Function .onInit
  SetShellVarContext current
FunctionEnd

Section "安装 BoxProxy Smart（必需）" SecMain
  SectionIn RO
  SetShellVarContext current
  InitPluginsDir
  File /oname=$PLUGINSDIR\stop_running.ps1 "stop_running.ps1"
  nsExec::ExecToLog 'powershell -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File "$PLUGINSDIR\stop_running.ps1"'
  Pop $0
  SetOutPath "$INSTDIR"
  SetOverwrite on
  File /r "public_payload\*.*"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  WriteRegStr HKCU "${UNINST_ROOT}" "InstallDir" "$INSTDIR"
  ReadEnvStr $R0 "BOXPROXY_INSTALL_TEST"
  StrCmp $R0 "1" skip_shell_install
    WriteRegStr HKCU "${UNINST_KEY}" "DisplayName" "${APP_NAME}"
    WriteRegStr HKCU "${UNINST_KEY}" "DisplayVersion" "${APP_VERSION}"
    WriteRegStr HKCU "${UNINST_KEY}" "Publisher" "${APP_PUBLISHER}"
    WriteRegStr HKCU "${UNINST_KEY}" "DisplayIcon" "$INSTDIR\${APP_EXE}"
    WriteRegStr HKCU "${UNINST_KEY}" "InstallLocation" "$INSTDIR"
    WriteRegStr HKCU "${UNINST_KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
    WriteRegStr HKCU "${UNINST_KEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
    WriteRegDWORD HKCU "${UNINST_KEY}" "NoModify" 1
    WriteRegDWORD HKCU "${UNINST_KEY}" "NoRepair" 1
    WriteRegDWORD HKCU "${UNINST_KEY}" "EstimatedSize" 145000
    CreateShortCut "$DESKTOP\BoxProxy Smart.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\${APP_EXE}" 0 SW_SHOWNORMAL "" "BoxProxy Smart - AI 生成的开源 Smart 内核代理客户端"
    CreateDirectory "$SMPROGRAMS\BoxProxy Smart"
    CreateShortCut "$SMPROGRAMS\BoxProxy Smart\BoxProxy Smart.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\${APP_EXE}" 0 SW_SHOWNORMAL "" "BoxProxy Smart - AI 生成的开源 Smart 内核代理客户端"
    CreateShortCut "$SMPROGRAMS\BoxProxy Smart\卸载 BoxProxy Smart.lnk" "$INSTDIR\Uninstall.exe" "" "$INSTDIR\Uninstall.exe" 0
  skip_shell_install:
SectionEnd

Section "Uninstall"
  SetShellVarContext current
  InitPluginsDir
  File /oname=$PLUGINSDIR\stop_running.ps1 "stop_running.ps1"
  nsExec::ExecToLog 'powershell -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File "$PLUGINSDIR\stop_running.ps1"'
  Pop $0
  ReadEnvStr $R0 "BOXPROXY_INSTALL_TEST"
  StrCmp $R0 "1" skip_shell_uninstall
    Delete "$DESKTOP\BoxProxy Smart.lnk"
    RMDir /r "$SMPROGRAMS\BoxProxy Smart"
    DeleteRegKey HKCU "${UNINST_KEY}"
    DeleteRegKey HKCU "${UNINST_ROOT}"
    DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "BoxProxyPC"
    nsExec::ExecToLog 'schtasks /Delete /TN "BoxProxyPC-AutoStart" /F'
    Pop $0
  skip_shell_uninstall:
  RMDir /r "$INSTDIR"
SectionEnd
