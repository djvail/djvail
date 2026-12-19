@echo off
rem ---------------------------------------------------------------------------------------------
rem  VailITQuickDeploy - scheduled task command lines (run in an elevated console)
rem  The 'schedule' command builds and runs these schtasks.exe lines for you; add --print to only
rem  show them. Use the lines directly in a GPO, an SCCM/Intune script or a deployment script.
rem ---------------------------------------------------------------------------------------------
set QD="C:\Program Files\VailITQuickDeploy\VailITQuickDeploy.exe"

rem 1. Network settings every day at 02:00 to a share, as SYSTEM (the share must allow DOMAIN\SERVER$ to write)
%QD% schedule --task netinfo --every daily --time 02:00 --out \\fileserver\IT\NetInfo

rem 2. The same, written as the raw schtasks.exe line
schtasks.exe /Create /F /TN VailITQuickDeploy\NetInfo /TR "\"C:\Program Files\VailITQuickDeploy\VailITQuickDeploy.exe\" netinfo --quiet --out \\fileserver\IT\NetInfo" /SC DAILY /MO 1 /ST 02:00 /RU SYSTEM /RL HIGHEST

rem 3. Every 4 hours, also keeping a dated copy whenever something changed, spread over 15 minutes
%QD% schedule --task netinfo --every hourly:4 --time 00:05 --history --delay 15 --out \\fileserver\IT\NetInfo

rem 4. At every start-up, saved locally (default folder C:\ProgramData\VailITQuickDeploy\NetInfo)
%QD% schedule --task netinfo --every onstart --name "VailITQuickDeploy\NetInfo at start-up"

rem 5. As a domain account (for shares the computer account cannot reach) - you are asked for the password
%QD% schedule --task netinfo --every daily --time 06:30 --ru CONTOSO\svc_netinfo --out \\fileserver\IT\NetInfo

rem 6. Run a configured job every Monday and Friday at 22:00 (uses the password stored with set-password)
%QD% schedule --task run --job "Nightly maintenance" --every weekly:MON,FRI --time 22:00

rem 7. Create the netinfo task on another server
%QD% schedule --task netinfo --computer SERVER02 --every daily --time 02:00 --out \\fileserver\IT\NetInfo

rem Run now / show / remove
schtasks.exe /Run /TN VailITQuickDeploy\NetInfo
schtasks.exe /Query /TN VailITQuickDeploy\NetInfo /V /FO LIST
%QD% unschedule --name VailITQuickDeploy\NetInfo
