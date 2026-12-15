@echo off
chcp 65001 >nul
cd /d "%~dp0.."
title Yibu - build

rem Yibu / 一步 — build with the C# compiler that ships with Windows (.NET Framework 4.x).
rem No Visual Studio, no SDK, no NuGet. Output is a single self-contained winexe.

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"

set "REF=C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8"
if not exist "%REF%\System.Windows.Forms.dll" set "REF=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"

if not exist "%CSC%" (
  echo [!] csc.exe not found. Windows needs .NET Framework 4.x ^(built into Win10/11^).
  pause
  exit /b 1
)

echo Building...
"%CSC%" /nologo /noconfig /target:winexe /codepage:65001 /optimize+ /platform:anycpu ^
 /win32icon:"assets\yibu.ico" /out:"一步.exe" ^
 /r:"%REF%\System.dll" /r:"%REF%\System.Core.dll" /r:"%REF%\System.Drawing.dll" ^
 /r:"%REF%\System.Windows.Forms.dll" /r:"%REF%\System.Web.Extensions.dll" ^
 "src\Program.cs"

if errorlevel 1 (
  echo.
  echo [x] Build failed - see the compiler output above.
) else (
  echo.
  echo [ok] 一步.exe built.  ^(the file name is Chinese for "one step"; rename it freely^)
)
echo.
pause
