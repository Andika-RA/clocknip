@echo off
setlocal
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if "%OUTDIR%"=="" set OUTDIR=app
if not exist "%OUTDIR%" mkdir "%OUTDIR%"
copy /Y lib\*.dll "%OUTDIR%\" >nul 2>&1
copy /Y lib\PawnIO_setup.exe "%OUTDIR%\" >nul 2>&1
"%CSC%" /nologo /target:winexe /platform:x64 /out:%OUTDIR%\Clocknip.exe /resource:lib\IntelMCHBAR.bin,IntelMCHBAR.bin /resource:assets\clocknip-logo.png,clocknip-logo.png /win32icon:assets\clocknip.ico /r:%OUTDIR%\LibreHardwareMonitorLib.dll /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll src\*.cs
exit /b %errorlevel%
