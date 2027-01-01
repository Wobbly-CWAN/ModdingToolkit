@echo off
rem Runs cwan-run.ps1 with the arguments given, as the logged-in user without admin rights (started through runas /trustlevel).
powershell -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "%~dp0cwan-run.ps1" %* > "%~dp0..\logs\runner-last.log" 2>&1
>"%~dp0..\logs\runner-last.rc" echo %errorlevel%
echo done> "%~dp0..\logs\runner-last.done"
