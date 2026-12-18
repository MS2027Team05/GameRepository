@echo off
setlocal
cd /d "%~dp0"

echo ======================================================
echo  MS2027 Game Port Firewall Setup (UDP 7777)
echo ======================================================
echo.

set RULE_NAME="MS2027_GamePort_7777"
set PORT=7777
set TARGET_EXE=ms2027_game.exe

net session >nul 2>&1
if errorlevel 1 goto :FAIL_ADMIN

echo [1/3] Removing existing port rule (if any)...
netsh advfirewall firewall delete rule name=%RULE_NAME% >nul 2>&1

echo [2/3] Registering firewall rule...
netsh advfirewall firewall add rule name=%RULE_NAME% dir=in action=allow protocol=UDP localport=%PORT% profile=any
if errorlevel 1 goto :FAIL_EXEC

echo [3/3] Removing inbound block rules for %TARGET_EXE% (if any)...
powershell -NoProfile -ExecutionPolicy Bypass -Command "try { $exe = '%TARGET_EXE%'; $filters = Get-NetFirewallApplicationFilter -ErrorAction Stop | Where-Object { $_.Program -and ($_.Program -ieq $exe -or $_.Program.EndsWith('\' + $exe, [System.StringComparison]::OrdinalIgnoreCase)) }; $removed = 0; foreach ($f in $filters) { $rules = Get-NetFirewallRule -AssociatedNetFirewallApplicationFilter $f -ErrorAction Stop | Where-Object { $_.Direction -eq 'Inbound' -and $_.Action -eq 'Block' }; foreach ($r in $rules) { Remove-NetFirewallRule -Name $r.Name -ErrorAction Stop; Write-Host ('  Removed block rule: ' + $r.DisplayName + ' (' + $f.Program + ')'); $removed++ } }; if ($removed -eq 0) { Write-Host '  No matching inbound block rules found.' } } catch { Write-Error $_; exit 1 }"
if errorlevel 1 goto :FAIL_EXEC

echo.

:SUCCESS
echo ======================================================
echo [SUCCESS] Firewall rule registered successfully.
echo Target Port: UDP %PORT% (Domain / Private / Public)
echo Cleared inbound block rules for: %TARGET_EXE%
echo Unity Editor and built game are now allowed.
echo ======================================================
goto :END

:FAIL_ADMIN
echo ======================================================
echo [FAILED] Administrator privilege is required.
echo Please RIGHT-CLICK this file and select:
echo "Run as administrator"
echo ======================================================
goto :END

:FAIL_EXEC
echo.
echo ======================================================
echo [FAILED] Firewall setup failed.
echo Check the error message above.
echo ======================================================
goto :END

:END
echo.
pause
