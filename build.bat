@echo off
setlocal EnableExtensions
cd /d "%~dp0"

rem ==========================================================================
rem  ORTS Dynamic Track Converter - build
rem  Pouziti:  build.bat            (na konci ceka na klavesu)
rem            build.bat nopause    (pro automaticky build / CI)
rem  Vystup:   ORTS_Dynamic_Track_Converter.exe
rem            build_log.txt  - kompletni vystup kompilatoru (vcetne varovani)
rem ==========================================================================

set "APP=ORTS_Dynamic_Track_Converter"
set "OUT=%APP%.exe"
rem docasny vystup ve slozce obj se stejnym nazvem souboru - podle nej
rem kompilator pojmenuje sestaveni (assembly name)
set "TMPDIR=obj"
set "TMPOUT=%TMPDIR%\%OUT%"
set "LOG=build_log.txt"
set "PAUSE_AT_END=1"
if /i "%~1"=="nopause" set "PAUSE_AT_END=0"

echo ==============================================
echo  ORTS Dynamic Track Converter 1.2 - build
echo ==============================================

rem --- C# kompilator z .NET Framework 4.x --------------------------------------
set "CSC="
if exist "%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not defined CSC if exist "%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not defined CSC (
  echo ERROR: .NET Framework 4.x C# compiler csc.exe was not found.
  echo        Install or enable .NET Framework 4.x.
  echo ERROR: .NET Framework 4.x C# compiler csc.exe was not found.> "%LOG%"
  goto :fail
)

rem --- kontrola vstupu ----------------------------------------------------------
if not exist "ORTS_DTC.ico" (
  echo ERROR: ORTS_DTC.ico is missing.
  goto :fail
)
set "RES="
for %%I in (load folder check clear convert rebuild backup reverse settings sv shape diagnostics) do (
  if not exist "icons\%%I.png" (
    echo ERROR: icons\%%I.png is missing.
    goto :fail
  )
  call set "RES=%%RES%% /resource:icons\%%I.png,ORTS.UI.%%I.png"
)

rem --- program nesmi bezet (jinak je .exe zamceny) ------------------------------
if exist "%OUT%" (
  2>nul (>>"%OUT%" call ) || (
    echo ERROR: %OUT% is locked - close the running converter and try again.
    goto :fail
  )
)

rem --- kompilace do docasneho souboru; stary .exe se nahradi jen pri uspechu -----
if not exist "%TMPDIR%" mkdir "%TMPDIR%"
if exist "%TMPOUT%" del /q "%TMPOUT%"
echo Compiling...
"%CSC%" /nologo /codepage:65001 /target:winexe /platform:anycpu /optimize+ ^
 /win32icon:ORTS_DTC.ico /out:"%TMPOUT%" ^
 /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll ^
 %RES% ^
 *.cs > "%LOG%" 2>&1
if errorlevel 1 goto :compile_failed
if not exist "%TMPOUT%" goto :compile_failed

move /y "%TMPOUT%" "%OUT%" >nul
if errorlevel 1 (
  echo ERROR: could not replace %OUT%.
  goto :fail
)
rd "%TMPDIR%" 2>nul

rem stare soubory z predchozich verzi build.bat
if exist build_errors.txt del /q build_errors.txt
if exist "%APP%.build.tmp.exe" del /q "%APP%.build.tmp.exe"

echo.
findstr /i /c:"warning CS" "%LOG%" >nul && echo Build OK with compiler warnings - see %LOG%.
echo Done: %OUT%
goto :end

:compile_failed
if exist "%TMPOUT%" del /q "%TMPOUT%"
echo.
echo BUILD FAILED. %OUT% was NOT changed. Details are in %LOG%:
echo ------------------------------------------------------
type "%LOG%"
echo ------------------------------------------------------

:fail
if "%PAUSE_AT_END%"=="1" pause
exit /b 1

:end
if "%PAUSE_AT_END%"=="1" pause
exit /b 0
