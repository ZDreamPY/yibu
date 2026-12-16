@echo off
chcp 65001 >nul
cd /d "%~dp0.."
title Yibu - build

rem Yibu / 一步 - build with the C# compiler that ships with Windows (.NET Framework 4.x).
rem No Visual Studio, no NuGet. Output is a single self-contained winexe.
rem
rem Two stages:
rem   1) yibuOcr.exe  - the OCR helper used by "grab text from screen".
rem      Needs Windows.winmd from the Windows SDK; if it is missing we skip stage 1
rem      and the main app still builds (only the OCR action is unavailable).
rem   2) 一步.exe      - the main app, with the helper embedded as a resource.

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"

set "REF=C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8"
if not exist "%REF%\System.Windows.Forms.dll" set "REF=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"

if not exist "%CSC%" (
  echo [!] csc.exe not found. Windows needs .NET Framework 4.x ^(built into Win10/11^).
  pause
  exit /b 1
)

rem ---------- stage 1: OCR helper ----------
set "WINMD="
for /d %%d in ("C:\Program Files (x86)\Windows Kits\10\UnionMetadata\10.*") do if exist "%%d\Windows.winmd" set "WINMD=%%d\Windows.winmd"

set "OCROK="
if defined WINMD (
  echo Building OCR helper...
  if not exist "build" mkdir "build"
  "%CSC%" /nologo /noconfig /target:winexe /codepage:65001 /optimize+ /platform:anycpu /out:"build\yibuOcr.exe" /r:"%REF%\System.dll" /r:"%REF%\System.Core.dll" /r:"%REF%\Facades\System.Runtime.dll" /r:"%REF%\Facades\System.ObjectModel.dll" /r:"%REF%\Facades\System.Runtime.InteropServices.WindowsRuntime.dll" /r:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\System.Runtime.WindowsRuntime.dll" /r:"%WINMD%" "src\OcrHelper.cs"
  if not errorlevel 1 set "OCROK=1"
)
if not defined OCROK echo [!] Windows SDK not found - OCR helper skipped, "grab text from screen" will be unavailable.

rem ---------- stage 2: main app ----------
echo Building...
if defined OCROK (
  "%CSC%" /nologo /noconfig /target:winexe /codepage:65001 /optimize+ /platform:anycpu /win32icon:"assets\yibu.ico" /out:"一步.exe" /resource:"build\yibuOcr.exe",yibuOcr.exe /r:"%REF%\System.dll" /r:"%REF%\System.Core.dll" /r:"%REF%\System.Drawing.dll" /r:"%REF%\System.Windows.Forms.dll" /r:"%REF%\System.Web.Extensions.dll" "src\Program.cs"
) else (
  "%CSC%" /nologo /noconfig /target:winexe /codepage:65001 /optimize+ /platform:anycpu /win32icon:"assets\yibu.ico" /out:"一步.exe" /r:"%REF%\System.dll" /r:"%REF%\System.Core.dll" /r:"%REF%\System.Drawing.dll" /r:"%REF%\System.Windows.Forms.dll" /r:"%REF%\System.Web.Extensions.dll" "src\Program.cs"
)

if errorlevel 1 (
  echo.
  echo [x] Build failed - see the compiler output above.
) else (
  echo.
  echo [ok] 一步.exe built.  ^(the file name is Chinese for "one step"; rename it freely^)
)
echo.
pause