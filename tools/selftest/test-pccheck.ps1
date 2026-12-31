# Offline test of win/pc-check.ps1's two Steam parsers, on made-up text: no game, no Steam, no real file of any kind is
# read. Run by hand on a Windows PC from a copy of tools\selftest (or with pwsh): powershell -ExecutionPolicy Bypass -File test-pccheck.ps1
. "$PSScriptRoot\win\pc-check.ps1"
$script:pass = 0; $script:fail = 0
function Expect($name, $got, $want) {
  if ($got -ceq $want) { $script:pass++; Write-Output "ok   $name" } else { $script:fail++; Write-Output "FAIL $name : '$got', wanted '$want'" }
}
function Vdf([string[]]$blocks) { "`"users`"`n{`n" + ($blocks -join "`n") + "`n}`n" }
function Acct($id, $auto, $offline) { "`t`"$id`"`n`t{`n`t`t`"AccountName`"`t`t`"x$id`"`n`t`t`"AutoLogin`"`t`t`"$auto`"`n`t`t`"WantsOfflineMode`"`t`t`"$offline`"`n`t}" }
Expect 'vdf offline' (Pc-VdfOffline (Vdf @(Acct 1 1 1))) 'ok'
Expect 'vdf offline beside an old login' (Pc-VdfOffline (Vdf @((Acct 1 1 1), (Acct 2 0 0)))) 'ok'
Expect 'vdf online' (Pc-VdfOffline (Vdf @(Acct 1 1 0))) 'wants-online'
Expect 'vdf only the other login offline' (Pc-VdfOffline (Vdf @((Acct 1 1 0), (Acct 2 0 1)))) 'wants-online'
Expect 'vdf no automatic account' (Pc-VdfOffline (Vdf @(Acct 1 0 1))) 'account'
Expect 'vdf two automatic accounts' (Pc-VdfOffline (Vdf @((Acct 1 1 1), (Acct 2 1 1)))) 'account'
Expect 'vdf cut off' (Pc-VdfOffline "`"users`"`n{`n`t`"1`"`n`t{`n`t`t`"AutoLogin`" `"1`"") 'vdf'
Expect 'vdf empty' (Pc-VdfOffline '') 'vdf'
Expect 'vdf stray text' (Pc-VdfOffline ((Vdf @(Acct 1 1 1)) + 'junk')) 'vdf'

$t = [datetime]'2026-01-02 10:00:00'
$start = '[2026-01-02 10:00:01] Client version: 1'
$off = '[2026-01-02 10:00:02] [Logged Off, 0, 0] [U:1:1] LogOff()'
Expect 'log offline' (Pc-LogOffline @($start, $off) $t) 'ok'
Expect 'log an earlier run was online' (Pc-LogOffline @('[2026-01-01 09:00:00] [Logged On, 1, 1]', $start, $off) $t) 'ok'
foreach ($w in 'LogOn() called', '[Connecting, 1, 1]', '[Connected, 1, 1]', '[Logging On, 1, 1]', '[Logged On, 1, 1]') {
  Expect "log $w" (Pc-LogOffline @($start, $off, "[2026-01-02 10:05:00] $w") $t) 'online'
}
Expect 'log no start line' (Pc-LogOffline @($off) $t) 'log-nostart'
Expect 'log empty' (Pc-LogOffline @('') $t) 'log-nostart'
Expect 'log of an earlier steam.exe' (Pc-LogOffline @($start, $off) ([datetime]'2026-01-03 10:00:00')) 'log-old'
# Pc-Steam itself, on a made-up steam.exe and made-up files
function Pc-Procs([string]$name) { [pscustomobject]@{ Session = 1; Sid = 'x'; Path = '/fake/steam.exe'; Started = $script:born } }
function Pc-ReadShared([string]$p) { if ($p -like '*loginusers.vdf') { Vdf @(Acct 1 1 $script:wants) } else { "$start`n$off" } }
$script:born = $t; $script:wants = 1
Expect 'steam offline, with its start' (Pc-Steam) 'offline=1 since=20260102100000'
$script:wants = 0
Expect 'steam wants online' (Pc-Steam) 'offline=0 why=wants-online'
$script:wants = 1; $script:born = (Get-Date).AddSeconds(-30)
Expect 'steam just started' (Pc-Steam) 'offline=0 why=just-started'
$script:born = $null
Expect 'steam with no start time' ((Pc-Steam) -replace ' why=.*', '') 'offline=0'
Write-Output "-- $($script:pass) passed, $($script:fail) failed"
if ($script:fail) { exit 1 }
