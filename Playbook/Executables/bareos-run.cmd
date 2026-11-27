@echo off
rem Запуск движка из каталога Executables плейбука: exe и catalog лежат рядом (кладёт tools/package.py).
rem Использование: bareos-run.cmd <plan|apply|verify|revert|drift> [опции]
rem OOBE-контекст (D-039): на первой загрузке ImageState = IMAGE_STATE_UNDEPLOYABLE, профиля владельца ещё нет —
rem движок переносит пользовательские цели HKCU в профиль по умолчанию HKDU флагом --oobe. На живой системе флаг не добавляется.
set "BAREOS_OOBE="
reg query "HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Setup\State" /v ImageState 2>nul | findstr /c:"IMAGE_STATE_UNDEPLOYABLE" >nul && set "BAREOS_OOBE=--oobe"
"%~dp0bareos.exe" %* --catalog "%~dp0catalog" %BAREOS_OOBE%
exit /b %ERRORLEVEL%