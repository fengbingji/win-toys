@echo off
setlocal
set CSC="C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set WPF=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF

if not exist "%~dp0build" mkdir "%~dp0build"

%CSC% /nologo /target:winexe /platform:anycpu /optimize+ ^
  /out:"%~dp0build\WinToys.exe" ^
  /win32icon:"%~dp0Resources\WinToys.ico" ^
  /resource:"%~dp0Resources\pinyin.txt",WinToys.Resources.pinyin.txt ^
  /resource:"%~dp0Resources\WinToys.ico",WinToys.Resources.WinToys.ico ^
  /r:"%WPF%\PresentationCore.dll" ^
  /r:"%WPF%\PresentationFramework.dll" ^
  /r:"%WPF%\WindowsBase.dll" ^
  /r:"System.Xaml.dll" ^
  /r:"System.Drawing.dll" ^
  /r:"System.Windows.Forms.dll" ^
  /r:"System.Net.Http.dll" ^
  /r:"System.Web.Extensions.dll" ^
  "%~dp0src\Models\Settings.cs" ^
  "%~dp0src\Models\SearchResultItem.cs" ^
  "%~dp0src\Services\HotkeyManager.cs" ^
  "%~dp0src\Services\InputAutomationService.cs" ^
  "%~dp0src\Services\CalculatorService.cs" ^
  "%~dp0src\Services\PinyinService.cs" ^
  "%~dp0src\Services\AppIndexerService.cs" ^
  "%~dp0src\Services\FolderIndexerService.cs" ^
  "%~dp0src\Services\PowerActionService.cs" ^
  "%~dp0src\Services\TranslatorService.cs" ^
  "%~dp0src\Services\AiChatService.cs" ^
  "%~dp0src\Services\AiFavoritesService.cs" ^
  "%~dp0src\Services\CloudSyncService.cs" ^
  "%~dp0src\Services\ClipboardHistoryService.cs" ^
  "%~dp0src\Services\RandomGeneratorService.cs" ^
  "%~dp0src\Services\SnippetService.cs" ^
  "%~dp0src\Services\MarkdownRenderer.cs" ^
  "%~dp0src\UI\UiThemeHelper.cs" ^
  "%~dp0src\UI\ToastWindow.cs" ^
  "%~dp0src\UI\WeChatLoginWindow.cs" ^
  "%~dp0src\UI\SettingsWindow.cs" ^
  "%~dp0src\UI\ClipboardHubWindow.cs" ^
  "%~dp0src\UI\LauncherWindow.cs" ^
  "%~dp0src\App.cs"

if errorlevel 1 (
  echo Build failed!
  exit /b 1
)
echo Build succeeded: %~dp0build\WinToys.exe
