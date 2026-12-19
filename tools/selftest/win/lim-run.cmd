@echo off
rem Runs cwan-run.ps1 with the arguments given, as the logged-in user without admin rights (started through runas /trustlevel).
powershell -NoProfile -NonInteractive -ExecutionPolicy Bypass -File D:\cwan-test\go\scripts\cwan-run.ps1 %* > D:\cwan-test\go\logs\runner-last.log 2>&1
>D:\cwan-test\go\logs\runner-last.rc echo %errorlevel%
echo done> D:\cwan-test\go\logs\runner-last.done
