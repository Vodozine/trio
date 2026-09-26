@echo off
rem Builds Trio.exe with the C# compiler that ships inside Windows. No installs.
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set ICONFLAG=
if exist "%~dp0store\icon.ico" set ICONFLAG=/win32icon:"%~dp0store\icon.ico"
%CSC% /nologo /codepage:65001 /target:winexe %ICONFLAG% /out:"%~dp0Trio.exe" "%~dp0substrate\*.cs"
if %errorlevel%==0 echo Built Trio.exe
