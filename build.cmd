@echo off
setlocal
rem Builds all species with the Windows .NET Framework C# compiler.
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo Missing Windows .NET Framework 4 compiler: "%CSC%"
  exit /b 1
)
set ICONFLAG=
if /I not "%~1"=="--no-icon" if exist "%~dp0store\icon.ico" set ICONFLAG=/win32icon:"%~dp0store\icon.ico"
"%CSC%" /nologo /codepage:65001 /target:winexe /r:System.Drawing.dll /r:System.Windows.Forms.dll %ICONFLAG% /out:"%~dp0Trio.exe" "%~dp0substrate\*.cs"
if errorlevel 1 exit /b 1
echo Built Trio.exe
exit /b 0
