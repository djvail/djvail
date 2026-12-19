@echo off
rem Example batch job for VailITQuickDeploy. Output goes to the run log; the exit code decides success.
echo Running as %USERDOMAIN%\%USERNAME% on %COMPUTERNAME%
ipconfig /flushdns
if errorlevel 1 exit /b 1
exit /b 0
