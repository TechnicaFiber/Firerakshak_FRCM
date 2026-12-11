@echo off
setlocal enabledelayedexpansion

set "RUNNER_DIR=%~dp0"
for %%I in ("%RUNNER_DIR%..") do set "TEST_DIR=%%~fI"

set "TEST_PROJ=%TEST_DIR%\FRCM.Tests.csproj"
set "TEMP_RESULTS_DIR=%TEMP%\FRCM_TestResults"
set "TRX_REPORT=%TEMP_RESULTS_DIR%\FRCM_Test_Results.trx"
set "COMBINED_XLSX=%RUNNER_DIR%FRCM_Automated_Test_Results.xlsx"
set "EXCEL_EXPORTER=%RUNNER_DIR%Export_Trx_To_Excel.py"

set "DO_PAUSE=1"
set "DO_OPEN=1"
for %%A in (%*) do (
    if /I "%%~A"=="--no-pause" set "DO_PAUSE=0"
    if /I "%%~A"=="--no-open" set "DO_OPEN=0"
)

echo ============================================================
echo   Fire Rakshak (FRCM) - Automated Test Runner
echo ============================================================
echo.

if not exist "%TEST_PROJ%" (
    echo [ERROR] Test project not found: "%TEST_PROJ%"
    if "%DO_PAUSE%"=="1" pause
    exit /b 1
)

if not exist "%TEMP_RESULTS_DIR%" mkdir "%TEMP_RESULTS_DIR%"
if exist "%TRX_REPORT%" del /q "%TRX_REPORT%"

echo Running all automated tests...
echo.

set "RESTORE_FLAG=--no-restore"
if not exist "%TEST_DIR%\obj\project.assets.json" set "RESTORE_FLAG="

dotnet test "%TEST_PROJ%" %RESTORE_FLAG% --verbosity minimal --logger "console;verbosity=normal" --logger "trx;LogFileName=FRCM_Test_Results.trx" --results-directory "%TEMP_RESULTS_DIR%"
set "EXIT_CODE=%ERRORLEVEL%"

if exist "%EXCEL_EXPORTER%" (
    if exist "%TRX_REPORT%" (
        echo.
        echo Saving results to Excel...
        python "%EXCEL_EXPORTER%" "%TRX_REPORT%"
    )
)

echo.
echo ============================================================
if "%EXIT_CODE%"=="0" (
    echo   OVERALL RESULT: PASS ^(All automated tests passed^)
) else (
    echo   OVERALL RESULT: FAIL ^(One or more tests failed - Exit Code %EXIT_CODE%^)
)
echo   Excel Saved: "%COMBINED_XLSX%"
echo ============================================================
echo.

if "%DO_OPEN%"=="1" (
    if exist "%COMBINED_XLSX%" (
        start "" "%COMBINED_XLSX%"
    )
)

if "%DO_PAUSE%"=="1" pause
exit /b %EXIT_CODE%
