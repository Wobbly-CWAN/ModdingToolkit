# The laptop side of tools/selftest/run (lib/laptop.sh drives it over SSH). One script for both editions:
#   -Edition steam  the Steam copy D:\cwan-test\go\copy (BepInEx 5, a CWAN instance with redirected saves)
#   -Edition gp     the Game Pass copy D:\cwan-test\go\gp\copy (BepInEx 6, our launcher as Wobbly Life.exe)
# A merge of scratch/toolkit-work/win/go-tk.ps1 (Steam) and scratch/gp-research/step2/win/gp.ps1 (Game Pass), with every
# guard of both. It runs as the logged-in user without admin rights (lim-run.cmd, started through runas /trustlevel),
# except 'status', which only reads. Everything it creates lives under D:\cwan-test\go\. Outside that it touches only:
#   the scheduled tasks CWAN-RUN-selftest, CWAN-RUN-shot and CWAN-RUN-signin (while a run is active; ended and deleted by
#          every post);
#   Steam: the copy's own redirected saves LocalLow\RubberBandGames\Wobbly Life\CWAN\<id> (backed up and put back) and
#          the real saves LocalLow\...\Wobbly Life\Save: only ever read. A change fails the run and keeps the backup from
#          before (kept-real-saves-<ts>.zip in go\backups, never pruned); putting files back is done by hand;
#   Game Pass: LocalLow\RubberBandGames (the Steam real saves are in it) and the package folder
#          %LOCALAPPDATA%\Packages\<PFN> (the Xbox save cache): both verify-only, never written back (D93);
#   both: the game's prefs key HKCU\Software\RubberBandGames\Wobbly Life (exported; imported back when a run changed it).
# State files: go\tmp\state.json (Steam, shared with Graphics Overhaul's go.ps1 and the toolkit's go-tk.ps1) and
# go\gp\tmp\state.json (Game Pass, shared with gp.ps1): a run of any of them refuses while another's state exists.
# Actions: pre <name>, launch, status, post, shot <tag>, keys <text>, closebox, signin <secs>, loaderprep <stage>, loader <stage>,
#          loaderback, stagebak <stage>.
# -GameName and -SteamName: what counts as a game and as the Steam client; test-laptop.sh points them at other names to
# see the refusals without a game.
param([Parameter(Mandatory)][string]$Action, [string]$Edition = 'steam', [string]$Name = '', [string]$Arg1 = '',
      [string]$GameName = 'Wobbly Life*', [string]$SteamName = 'steam', [switch]$Seat)
$ErrorActionPreference = 'Stop'
# the one argument after the action (pre's run name, a stage, a tag, keys) arrives as -Name when given positionally
if (-not $Arg1) { $Arg1 = $Name }
if ($Edition -notin @('steam', 'gp')) { Write-Output "REFUSED: edition must be steam or gp"; exit 2 }
# the parent of the scripts folder this file was pushed to; anything else than a test folder is refused
$Root  = Split-Path -Parent $PSScriptRoot
if ($Root -notmatch '^[A-Za-z]:\\cwan-test\\go$') { Write-Output "REFUSED: not a test folder: $Root"; exit 2 }
$GP    = "$Root\gp"
$Bak   = "$Root\backups"
$OutD  = "$Root\out"
$Run   = "$Root\stage\runner"
$Task  = 'CWAN-RUN-selftest'
$ShotTask = 'CWAN-RUN-shot'
$SigninTask = 'CWAN-RUN-signin'
$LLRoot = "$env:USERPROFILE\AppData\LocalLow\RubberBandGames"
$LL    = "$LLRoot\Wobbly Life"
$Real  = "$LL\Save"
$PFN   = '10192RubberBandGames.WobblyLife_cy31b6rjjkmkj'
$PrefsKey = 'HKCU\Software\RubberBandGames\Wobbly Life'
if ($Edition -eq 'gp') {
  $Copy = "$GP\copy"; $Tmp = "$GP\tmp"; $State = "$Tmp\state.json"; $OtherState = "$Root\tmp\state.json"; $Pfx = 'gp-'
} else {
  $Copy = "$Root\copy"; $Tmp = "$Root\tmp"; $State = "$Tmp\state.json"; $OtherState = "$GP\tmp\state.json"; $Pfx = ''
}
$Plug  = "$Copy\BepInEx\plugins"
$Cfg   = "$Copy\BepInEx\config"
$Log   = "$Copy\BepInEx\LogOutput.log"
$Exe   = 'Wobbly Life.exe'
if (Test-Path "$Run\exe.txt") { $Exe = (Get-Content "$Run\exe.txt" -Raw).Trim() }
$Tag = 'selftest'; if (Test-Path "$Run\tag.txt") { $Tag = (Get-Content "$Run\tag.txt" -Raw).Trim() }
$Pairs = @(); if (Test-Path "$Run\deployed.txt") { $Pairs = @(Get-Content "$Run\deployed.txt" | Where-Object { $_ -match '^[A-Za-z0-9_.-]+=[A-Za-z0-9_.-]+\.dll$' } | ForEach-Object { ,($_ -split '=') }) }
$Deployed = @($Pairs | ForEach-Object { $_[0] })
# A staged no-toolkit.txt: no toolkit in this run (the copy's ModdingToolkit folder, if any, is zipped, removed, put back).
$NoTk = Test-Path "$Run\no-toolkit.txt"
$Places = [ordered]@{ 'pkg' = "$env:LOCALAPPDATA\Packages\$PFN"; 'locallow' = $LLRoot }
# What a place leaves out, wherever it is listed, zipped or compared: CWAN\ under LocalLow holds the modded copies' own saves,
# which the copy-saves snapshot and restore own (both editions).
$PlaceSkip = @{ 'locallow' = 'Wobbly Life\CWAN\' }
# What the game writes to Player.log for every use of an Xbox save container (case-sensitive; a modded Game Pass run has none)
$ContainerRe = 'Container \S+ obtained or created|^(Loading|Saving) \S+\. Container: |Saved data succesfully on container|Update process submitted'
# Game Pass modes staged by the runner
$KeepSaves = Test-Path "$Run\keep-copy-saves.txt"
$NoInstance = ($Edition -eq 'gp') -and (Test-Path "$Run\no-instance.txt")
$Aside = "$Tmp\instance.json.aside"
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

function Say($m) { Write-Output $m }
# Every delete goes through here: prints the exact path and refuses anything outside go\ (or the one allowed folder).
function SafeRm([string]$p, [string]$allowedExact = '') {
  $full = [IO.Path]::GetFullPath($p)
  $ok = $full.StartsWith($Root + '\', [StringComparison]::OrdinalIgnoreCase) -or ($allowedExact -and $full.TrimEnd('\') -ieq $allowedExact.TrimEnd('\'))
  if (-not $ok) { throw "REFUSED to delete outside $Root : $full" }
  if (Test-Path -LiteralPath $full) { Remove-Item -LiteralPath $full -Recurse -Force }
}
# $skip: relative paths starting with it (case-insensitive) are left out
function HashList([string]$dir, [string]$skip = '') {
  if (-not (Test-Path -LiteralPath $dir)) { return @() }
  $base = (Resolve-Path -LiteralPath $dir).Path.TrimEnd('\')
  Get-ChildItem -LiteralPath $dir -Recurse -File -Force -ErrorAction SilentlyContinue |
    Where-Object { -not $skip -or -not $_.FullName.Substring($base.Length + 1).StartsWith($skip, [StringComparison]::OrdinalIgnoreCase) } |
    Sort-Object FullName | ForEach-Object {
    $h = try { (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLower() } catch { 'UNREADABLE' }
    "{0}  {1}" -f $h, $_.FullName.Substring($base.Length + 1)
  }
}
function SaveList([string]$dir, [string]$file) { [IO.File]::WriteAllLines($file, [string[]]@(HashList $dir)) }
# ZipTree: the folder itself as the zip's top entry (extract into its parent to put it back)
function ZipTree([string]$dir, [string]$zip) {
  if (Test-Path -LiteralPath $zip) { throw "zip exists: $zip" }
  [IO.Compression.ZipFile]::CreateFromDirectory($dir, $zip, [IO.Compression.CompressionLevel]::Optimal, $true)
}
# ZipFiles: the folder's files by relative path, each read shared (files another process holds open still go in);
# returns the count, reports misses
function ZipFiles([string]$dir, [string]$zip, [string]$skip = '') {
  if (Test-Path -LiteralPath $zip) { throw "zip exists: $zip" }
  $base = (Resolve-Path -LiteralPath $dir).Path.TrimEnd('\'); $n = 0
  $z = [IO.Compression.ZipFile]::Open($zip, 'Create')
  try {
    foreach ($f in Get-ChildItem -LiteralPath $dir -Recurse -File -Force -ErrorAction SilentlyContinue) {
      $rel = $f.FullName.Substring($base.Length + 1)
      if ($skip -and $rel.StartsWith($skip, [StringComparison]::OrdinalIgnoreCase)) { continue }
      try {
        $fs = [IO.File]::Open($f.FullName, 'Open', 'Read', 'ReadWrite')
        try { $e = $z.CreateEntry($rel, 'Optimal'); $es = $e.Open(); $fs.CopyTo($es); $es.Dispose(); $n++ } finally { $fs.Dispose() }
      } catch { Say "  could not zip $rel : $($_.Exception.Message)" }
    }
  } finally { $z.Dispose() }
  $n
}
function ZipFileCount([string]$zip) {
  $z = [IO.Compression.ZipFile]::OpenRead($zip)
  try { @($z.Entries | Where-Object { $_.Name -ne '' }).Count } finally { $z.Dispose() }
}
# schtasks through cmd, so its stderr can't turn into a PowerShell error; returns the exit code
function Schtasks([string]$argline) { $o = cmd /c "schtasks $argline 2>&1"; $script:SchtasksOut = $o; $LASTEXITCODE }
function TaskExists([string]$t) { (Schtasks "/query /tn $t") -eq 0 }
function GameProcs { Get-Process -Name $GameName -ErrorAction SilentlyContinue }
function CopyProcs { Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith("$Copy\", [StringComparison]::OrdinalIgnoreCase) } }
# The real saves are never written here. A run that could not confirm them unchanged keeps its backup: the zip gets
# another name, which no pruning rule (this script's, or an older copy's) picks up.
function KeepRealBackup([string]$ts) {
  $z = "$Bak\real-saves-$ts.zip"; $k = "$Bak\kept-real-saves-$ts.zip"
  if (Test-Path -LiteralPath $z) {
    try { Move-Item -LiteralPath $z $k } catch { $script:noPrune = $true; return $z }   # no Say here: it would end up in the returned path
  }
  $k
}
function InstanceId { (Get-Content "$Copy\CWAN\instance.json" -Raw | ConvertFrom-Json).id }
# The copy's own saves (LocalLow\...\CWAN\<id>): snapshot before the run, put back after it
function CopySavesPre([string]$sd, [string]$pfx, $st) {
  $st.copySavesExisted = Test-Path $sd
  if ($st.copySavesExisted) {
    SaveList $sd "$Bak\${pfx}copysaves-$($st.ts).sha256"; ZipTree $sd "$Bak\${pfx}copysaves-$($st.ts).zip"
    Say "copy saves: $(ZipFileCount "$Bak\${pfx}copysaves-$($st.ts).zip") files"
  } else { Say 'copy saves: folder not there yet (it is removed again after the run)' }
}
function CopySavesPost([string]$sd, [string]$pfx, $st) {
  try {
    if ($st.copySavesExisted) {
      SafeRm $sd $sd; [IO.Compression.ZipFile]::ExtractToDirectory("$Bak\${pfx}copysaves-$($st.ts).zip", "$LL\CWAN")
      $d2 = Compare-Object @(Get-Content "$Bak\${pfx}copysaves-$($st.ts).sha256") @(HashList $sd)
      if ($d2) { Say "!!! the copy's saves differ from the snapshot after the restore"; $script:rc = 1 } else { Say "put the copy's saves back (hashes match)" }
    } else { SafeRm $sd $sd; Say "removed the copy's save folder the run created" }
  } catch { Say "!!! copy saves restore: $_"; $script:rc = 1 }
}
# Player.log's container lines; only a log written since pre (an older one is an earlier run's)
function ContainerLines([string]$log) {
  if (-not (Test-Path -LiteralPath $log) -or -not (Test-Path $State)) { return }
  if ((Get-Item -LiteralPath $log).LastWriteTime -lt (Get-Item $State).LastWriteTime) { return }
  (ReadShared $log) -split "`r?`n" | Where-Object { $_ -cmatch $ContainerRe }
}
function ReadShared([string]$p) {
  if (-not (Test-Path -LiteralPath $p)) { return '' }
  $fs = [IO.File]::Open($p, 'Open', 'Read', 'ReadWrite'); $sr = New-Object IO.StreamReader($fs)
  try { $sr.ReadToEnd() } finally { $sr.Dispose(); $fs.Dispose() }
}
function Stamp { Get-Date -Format 'yyyyMMdd-HHmmss' }
# A one-shot task as the logged-in user (interactive, limited) that runs a hidden PowerShell script, waits for its done file.
function AsUser([string]$ps1, [string]$done, [int]$secs) {
  $vbs = [IO.Path]::ChangeExtension($ps1, '.vbs')
  Set-Content $vbs "CreateObject(`"WScript.Shell`").Run `"powershell -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File $ps1`", 0, True" -Encoding ascii
  $sp = Start-Process schtasks.exe -ArgumentList "/create /tn $ShotTask /tr `"wscript.exe $vbs`" /sc once /st 00:00 /it /rl limited /f" -NoNewWindow -Wait -PassThru
  if ($sp.ExitCode -ne 0) { Say "could not create the task $ShotTask ($($sp.ExitCode))"; return $false }
  [void](Schtasks "/run /tn $ShotTask")
  $t0 = Get-Date; while (-not (Test-Path $done) -and ((Get-Date) - $t0).TotalSeconds -lt $secs) { Start-Sleep 1 }
  Start-Sleep 1; [void](Schtasks "/delete /tn $ShotTask /f")
  Test-Path $done
}

# ---- Game Pass loaders: the copy runs on one of gp\stage\<name> (a BepInEx 6 tree) ----
$CoreFiles = 'BepInEx.Core.dll', 'BepInEx.Unity.IL2CPP.dll', 'Il2CppInterop.Runtime.dll', 'Il2CppInterop.HarmonySupport.dll'
function CoreSig([string]$dir) {
  ($CoreFiles | ForEach-Object { $f = "$dir\BepInEx\core\$_"; if (Test-Path -LiteralPath $f) { (Get-FileHash -LiteralPath $f).Hash } else { 'none' } }) -join ','
}
# the stage whose core DLLs the copy has, or '' when none matches
function StageFiles([string]$dir) { @(Get-ChildItem $dir -Recurse -File -Force | ForEach-Object { $_.FullName.Substring($dir.Length + 1) }) }
# SameCore <stage>: the stages sharing <stage>'s core (one loader build staged several ways, e.g. inplace and ts788)
function SameCore([string]$stage) {
  $sig = CoreSig "$GP\stage\$stage"
  @(Get-ChildItem "$GP\stage" -Directory | Where-Object { (Test-Path "$($_.FullName)\BepInEx\core") -and (CoreSig $_.FullName) -eq $sig } | ForEach-Object Name)
}
# the stage the copy runs on: its core matches and every file of the stage is in the copy with the same content
# (stages can share a core, so the core alone is ambiguous); the largest such stage wins. BepInEx\config is left out:
# a run or the player edits it, and SwitchLoader keeps it per loader
function CurrentLoader {
  if (-not (Test-Path "$Copy\BepInEx\core")) { return '' }
  $sig = CoreSig $Copy; $best = ''; $bestN = -1
  foreach ($s in Get-ChildItem "$GP\stage" -Directory | Sort-Object Name) {
    if (-not (Test-Path "$($s.FullName)\BepInEx\core") -or (CoreSig $s.FullName) -ne $sig) { continue }
    $files = @(StageFiles $s.FullName | Where-Object { $_ -notmatch '^BepInEx\\config\\' }); $ok = $true   # config is kept per loader
    foreach ($r in $files) {
      $c = "$Copy\$r"
      if (-not (Test-Path -LiteralPath $c) -or (Get-FileHash -LiteralPath $c).Hash -ne (Get-FileHash -LiteralPath "$($s.FullName)\$r").Hash) { $ok = $false; break }
    }
    if ($ok -and $files.Count -gt $bestN) { $best = $s.Name; $bestN = $files.Count }
  }
  $best
}
# LoaderList: "<hash> <path>" of the copy's loader files (everything not in the vanilla copy except what a run or
# BepInEx itself writes: config, interop, unity-libs, cache, logs, plugins); loaderprep keeps it, loaderback compares
function LoaderList {
  $van = @{}; foreach ($l in Get-Content "$GP\copy-vanilla.files") { $van[$l] = 1 }
  Get-ChildItem $Copy -Recurse -File -Force | ForEach-Object { $_.FullName.Substring($Copy.Length + 1) } |
    Where-Object { -not $van.ContainsKey($_) -and $_ -notmatch '^BepInEx\\(config|interop|unity-libs|cache|plugins)\\' -and $_ -notmatch '^CWAN\\' -and $_ -notmatch '\.log$' } |
    Sort-Object | ForEach-Object { "$((Get-FileHash -LiteralPath "$Copy\$_").Hash) $_" }
}
function BakInterop([string]$tag) {
  $ts = Stamp
  foreach ($d in 'interop', 'unity-libs') {
    $p = "$Copy\BepInEx\$d"
    if (-not (Test-Path $p)) { Say "  $d : none"; continue }
    $z = "$Bak\gp-$d-$tag-$ts.zip"; $n = ZipFiles $p $z
    Say "  $d : $n files -> $z"
  }
  # never pruned here: Game Pass backups (gp-*) are pruned by hand only
}
# Newest <kind> <stage>: the newest gp-<kind>-<tag>-<ts>.zip over every stage sharing <stage>'s core
function Newest([string]$kind, [string]$stage) {
  $tags = @(SameCore $stage) + $stage | Sort-Object -Unique
  @(foreach ($t in $tags) { Get-ChildItem $Bak -Filter "gp-$kind-$t-*.zip" -ErrorAction SilentlyContinue }) |
    Sort-Object { $_.BaseName.Substring($_.BaseName.Length - 15) } | Select-Object -Last 1
}
function RestoreInterop([string]$tag) {
  foreach ($d in 'interop', 'unity-libs') {
    $z = Newest $d $tag
    if (-not $z) { Say "  $d : no zip for $tag (BepInEx generates it at the first start)"; continue }
    $p = "$Copy\BepInEx\$d"
    if (Test-Path $p) { throw "$p exists" }
    [IO.Compression.ZipFile]::ExtractToDirectory($z.FullName, $p)
    Say "  $d : $(@(Get-ChildItem $p -Recurse -File).Count) files from $($z.Name)"
  }
}
function UnBep {
  $van = @{}; foreach ($l in Get-Content "$GP\copy-vanilla.files") { $van[$l] = 1 }
  $extra = @(Get-ChildItem $Copy -Recurse -File -Force | ForEach-Object { $_.FullName.Substring($Copy.Length + 1) } | Where-Object { -not $van.ContainsKey($_) -and $_ -notmatch '^CWAN\\' })
  foreach ($r in $extra) { SafeRm "$Copy\$r" }
  foreach ($d in 'BepInEx', 'dotnet') { if ((Test-Path "$Copy\$d") -and -not @(Get-ChildItem "$Copy\$d" -Recurse -File -Force).Count) { SafeRm "$Copy\$d" } }
  Say "  removed the loader: $($extra.Count) files not in the vanilla copy"
}
function Bep([string]$stage) {
  $s = "$GP\stage\$stage"
  if (Test-Path "$Copy\BepInEx\core") { throw 'the copy already has a loader' }
  Get-ChildItem $s -Force | ForEach-Object { Copy-Item $_.FullName $Copy -Recurse -Force }
  Say "  installed $stage : $(@(Get-ChildItem $s -Recurse -File -Force).Count) files"
}
# A switch removes BepInEx\LogOutput.log with the rest. A dying game or a log reader can still hold it, so wait up to 30 s
# for it before anything is removed.
function LogFree {
  $t0 = Get-Date
  while (Test-Path -LiteralPath $Log) {
    try { [IO.File]::Open($Log, 'Open', 'ReadWrite', 'None').Dispose(); break }
    catch { if (((Get-Date) - $t0).TotalSeconds -ge 30) { return $false }; Start-Sleep 1 }
  }
  $true
}
function SwitchLoader([string]$from, [string]$to) {
  # plugins, and patchers the old stage didn't bring itself, would be dropped by the switch
  $own = @(Get-ChildItem "$GP\stage\$from\BepInEx\patchers" -Force -ErrorAction SilentlyContinue | ForEach-Object Name)
  $leftover = @(Get-ChildItem $Plug, "$Copy\BepInEx\patchers" -Force -ErrorAction SilentlyContinue | Where-Object { $own -notcontains $_.Name })
  if ($leftover) { throw "the copy has plugins or patchers ($($leftover.Name -join ', ')); a loader switch would drop them" }
  if (-not (LogFree)) { throw "$Log is still in use after 30 s; nothing was removed, the copy is still on $from" }
  Say "loader: $from -> $to"
  # each loader keeps its own BepInEx\config (BepInEx.cfg may have been edited for it): saved here, put back below
  $ts = Stamp
  if (Test-Path $Cfg) { ZipTree $Cfg "$Bak\gp-lcfg-$from-$ts.zip"; Say "  config of $from -> gp-lcfg-$from-$ts.zip" }
  BakInterop $from; UnBep; Bep $to; RestoreInterop $to
  $lc = Newest 'lcfg' $to
  if ($lc) { SafeRm $Cfg; [IO.Compression.ZipFile]::ExtractToDirectory($lc.FullName, "$Copy\BepInEx"); Say "  config of $to from $($lc.Name)" }
  $now = CurrentLoader
  if ($now -ne $to) { throw "after the switch the copy's core matches '$now', not $to" }
}

switch ($Action) {

'pre' {
  if (-not $Name) { Say 'REFUSED: no name'; exit 2 }
  if (Test-Path $State) { Say "REFUSED: an earlier run left $State (run 'post' to put things back first)"; exit 2 }
  if (Test-Path $OtherState) { Say "REFUSED: a run on the other copy is in progress ($OtherState)"; exit 2 }
  $g = GameProcs
  if ($g) { Say "REFUSED: a Wobbly Life process is running (pids $($g.Id -join ','))"; exit 2 }
  if ($Edition -eq 'steam' -and -not (Get-Process $SteamName -ErrorAction SilentlyContinue)) { Say 'REFUSED: Steam is not running'; exit 2 }
  if (-not (Get-Process explorer -ErrorAction SilentlyContinue | Where-Object { $_.SessionId -ge 1 })) { Say 'REFUSED: nobody is logged in to a desktop session'; exit 2 }
  if (-not (Test-Path "$Copy\$Exe")) { Say "REFUSED: no $Exe in the copy ($Copy)"; exit 2 }
  if ($NoInstance -and (Test-Path $Aside)) { Say 'REFUSED: instance.json from an earlier no-instance run is still aside in tmp; run post first'; exit 2 }
  if (-not $NoInstance -and -not (Test-Path "$Copy\CWAN\instance.json")) { Say 'REFUSED: no CWAN/instance.json in the copy'; exit 2 }
  if ($Edition -eq 'steam') {
    if (-not (Test-Path "$Plug\ModdingToolkit\ModdingToolkit.dll")) { Say 'REFUSED: the copy has no ModdingToolkit'; exit 2 }
    if (-not (Test-Path $Real)) { Say "REFUSED: no real saves folder $Real"; exit 2 }
  } else {
    if (-not (Test-Path "$Copy\BepInEx\core")) { Say 'REFUSED: the Game Pass copy has no loader (BepInEx\core)'; exit 2 }
    if (Test-Path "$Copy\BepInEx\patchers") { $pt = @(Get-ChildItem "$Copy\BepInEx\patchers" -Force); if ($pt) { Say "REFUSED: patchers in the Game Pass copy: $($pt.Name -join ', ')"; exit 2 } }
  }
  if (Test-Path $Plug) {
    $other = @(Get-ChildItem $Plug -Force | Where-Object { $_.Name -ne 'ModdingToolkit' })
    if ($other) { Say "REFUSED: leftover plugins in the copy: $($other.Name -join ', ')"; exit 2 }
  }
  if ($Pairs.Count -eq 0) { Say 'REFUSED: no deployed.txt in the stage'; exit 2 }
  foreach ($f in @($Pairs | ForEach-Object { $_[1] }) + @(if ($NoTk) { @() } else { @('ModdingToolkit.dll') }) + @('selftest.cfg', 'selftest-guid.txt', 'testplugin.txt', 'edition.txt')) {
    if (-not (Test-Path "$Run\$f")) { Say "REFUSED: missing staged file runner\$f"; exit 2 }
  }
  $se = (Get-Content "$Run\edition.txt" -Raw).Trim()
  if ($se -ne $Edition) { Say "REFUSED: the stage is for $se, this run is $Edition"; exit 2 }
  foreach ($d in $Tmp, $Bak, $OutD) { New-Item -ItemType Directory -Force $d | Out-Null }
  $ts = Stamp
  $st = [ordered]@{ ts = $ts; name = $Name; edition = $Edition; id = ''; copySavesExisted = $false; hadToolkit = (Test-Path "$Plug\ModdingToolkit") }
  if ($Edition -eq 'steam') {
    # real saves: hash list first, then the zip, and the zip's file count must match
    $rh = @(HashList $Real)
    [IO.File]::WriteAllLines("$Bak\real-$ts.sha256", [string[]]$rh)
    ZipTree $Real "$Bak\real-saves-$ts.zip"
    $zc = ZipFileCount "$Bak\real-saves-$ts.zip"
    if ($zc -ne $rh.Count) { Remove-Item "$Bak\real-saves-$ts.zip", "$Bak\real-$ts.sha256"; Say "REFUSED: real saves zip has $zc files, the folder $($rh.Count)"; exit 1 }
    Say "real saves: $($rh.Count) files in $Bak\real-saves-$ts.zip"
    $st.id = InstanceId
    CopySavesPre "$LL\CWAN\$($st.id)" $Pfx $st
  } else {
    $st.id = if ($NoInstance) { 'GamePass' } else { InstanceId }
    if (-not $st.id) { Say 'REFUSED: CWAN/instance.json has no id'; exit 2 }
    $st.instanceAside = $NoInstance -and (Test-Path "$Copy\CWAN\instance.json")
    CopySavesPre "$LL\CWAN\$($st.id)" $Pfx $st
    foreach ($k in $Places.Keys) {
      $p = $Places[$k]
      if (-not (Test-Path -LiteralPath $p)) { Say "$k : not present ($p)"; continue }
      $h = @(HashList $p $PlaceSkip[$k]); [IO.File]::WriteAllLines("$Bak\gp-$k-$ts.sha256", [string[]]$h)
      $n = ZipFiles $p "$Bak\gp-$k-$ts.zip" $PlaceSkip[$k]
      $bad = @($h | Where-Object { $_ -like 'UNREADABLE*' }).Count
      Say "$k : $($h.Count) files listed ($bad unreadable), $n zipped -> $Bak\gp-$k-$ts.zip"
      if ($n -ne $h.Count) { Say "REFUSED: $k zip count $n differs from file count $($h.Count)"; exit 1 }
    }
  }
  New-Item -ItemType Directory -Force $Cfg | Out-Null
  SaveList $Cfg "$Bak\${Pfx}config-$ts.sha256"; ZipTree $Cfg "$Bak\${Pfx}config-$ts.zip"
  Say "config: $(ZipFileCount "$Bak\${Pfx}config-$ts.zip") files"
  if ($st.hadToolkit) { ZipTree "$Plug\ModdingToolkit" "$Bak\${Pfx}toolkit-$ts.zip"; Say "the copy's toolkit folder: $(ZipFileCount "$Bak\${Pfx}toolkit-$ts.zip") files" }
  $null = cmd /c "reg export `"$PrefsKey`" `"$Bak\${Pfx}prefs-$ts.reg`" /y >nul 2>&1"
  Say "game display prefs (HKCU registry key of the game) exported: $(Test-Path "$Bak\${Pfx}prefs-$ts.reg")"
  $st | ConvertTo-Json | Set-Content $State
  # after the state file: post puts it back whatever happens from here
  if ($st.instanceAside) { Move-Item "$Copy\CWAN\instance.json" $Aside; Say 'no-instance mode: CWAN\instance.json moved aside' }
  # deploy
  New-Item -ItemType Directory -Force $Plug | Out-Null
  if ($NoTk) { SafeRm "$Plug\ModdingToolkit"; Say 'no toolkit in this run' }
  else {
    New-Item -ItemType Directory -Force "$Plug\ModdingToolkit" | Out-Null
    Copy-Item "$Run\ModdingToolkit.dll" "$Plug\ModdingToolkit\ModdingToolkit.dll" -Force
  }
  foreach ($p in $Pairs) {
    New-Item -ItemType Directory -Force "$Plug\$($p[0])" | Out-Null
    Copy-Item "$Run\$($p[1])" "$Plug\$($p[0])\$($p[1])" -Force
  }
  $guid = (Get-Content "$Run\selftest-guid.txt" -Raw).Trim()
  Copy-Item "$Run\selftest.cfg" "$Cfg\$guid.cfg" -Force
  foreach ($gc in @(Get-ChildItem $Run -Filter 'guestcfg-*.cfg' -ErrorAction SilentlyContinue)) {
    $gname = $gc.Name.Substring(9); Copy-Item $gc.FullName "$Cfg\$gname" -Force; Say "guest config: $gname"
  }
  # BepInEx's console window, off for the run (the config was backed up above and comes back in post): a click on it starts
  # a text selection, and while one is up Windows blocks every console write, so the game's main thread freezes ("not
  # responding" after the sign-in watcher's title click landed on it, 2026-12-19).
  $bcfg = "$Cfg\BepInEx.cfg"
  if (Test-Path $bcfg) {
    $t = Get-Content $bcfg -Raw
    $t2 = [regex]::Replace($t, '(?ms)(^\[Logging\.Console\][^\[]*?^Enabled\s*=\s*)true', '${1}false')
    if ($t2 -ne $t) { Set-Content $bcfg $t2 -NoNewline; Say 'BepInEx console window off for the run' }
  } else { Set-Content $bcfg "[Logging.Console]`r`nEnabled = false`r`n"; Say 'BepInEx console window off for the run (a new BepInEx.cfg)' }
  foreach ($s in Get-ChildItem $Copy -Directory -Filter '*-shots' -ErrorAction SilentlyContinue) { Move-Item $s.FullName "$Bak\$($s.Name).old-$ts" }
  SafeRm $Log
  Get-ChildItem $Plug -Recurse -Filter *.dll | ForEach-Object { "deployed {0}\{1}: {2}" -f $_.Directory.Name, $_.Name, (Get-FileHash $_.FullName).Hash.Substring(0, 16).ToLower() }
  if ($Edition -eq 'gp') { Say "loader: $(CurrentLoader)" }
  Say 'pre done'
}

'launch' {
  if (-not (Test-Path $State)) { Say 'REFUSED: pre has not run'; exit 2 }
  if (GameProcs) { Say 'REFUSED: a Wobbly Life process is running'; exit 2 }
  SafeRm $Log
  # the task starts a tiny cmd that sets the working directory and runs the game; it runs as this user, interactive, limited
  $cmd = "$Root\scripts\start-runner.cmd"
  Set-Content $cmd "@echo off`r`ncd /d `"$Copy`"`r`n`"$Copy\$Exe`"`r`n" -Encoding ascii
  if ((Schtasks "/create /tn $Task /tr \`"$cmd\`" /sc once /st 00:00 /it /rl limited /f") -ne 0) { Say "could not create the task: $SchtasksOut"; exit 1 }
  if ((Schtasks "/run /tn $Task") -ne 0) { Say "could not start the task: $SchtasksOut"; exit 1 }
  Say "task $Task started ($Exe, $Edition) as $(whoami) at $(Get-Date -Format o)"
}

'status' {   # read only
  $procs = @(CopyProcs | Where-Object { $_.ProcessName -like 'Wobbly Life*' })
  $all = @(GameProcs)
  $txt = ReadShared $Log
  $saves = if ($txt -match 'saves go to') { 1 } else { 0 }
  $chain = if ($txt -match 'Chainloader startup complete') { 1 } else { 0 }
  $ready = if ($txt.Contains('TWOPC READY')) { 1 } else { 0 }
  $guard = if ($txt.Contains('sign-in guard on')) { 1 } else { 0 }
  # an EOS host's ready line carries its invite code (SelfTestPlugin.InviteMarker)
  $invite = ''; if ($txt -match 'TWOPC READY[^\r\n]*invite code ([A-Z0-9]{4,16})') { $invite = $Matches[1] }
  $failLine = ''
  $used = if ($Edition -eq 'gp') { @(ContainerLines "$LL\Player.log") | Select-Object -First 1 }
  if ($used) { $failLine = "Xbox save container used: $($used.Trim())" }
  else { foreach ($l in ($txt -split "`n")) {
    if ($l -match 'Could not load \[|Skipping \[|Skipping type \[|Could not redirect saves|Save redirect patch did not register|has no valid id|Could not read CWAN/instance.json|Game Pass local saves failed|can''t be redirected on Game Pass') { $failLine = $l.Trim(); break }
  } }
  $tp = ''; $f = "$Run\testplugin.txt"; if (Test-Path $f) { $tp = (Get-Content $f -Raw).Trim() }
  $loaded = if (-not $tp) { 'na' } elseif ($txt.Contains("Loading [$tp ")) { '1' } else { '0' }
  $res = ''; foreach ($l in ($txt -split "`n")) { if ($l.Contains("[$Tag] RESULT")) { $res = $l.Trim(); break } }
  $ts = 'none'; if ((Schtasks "/query /tn $Task /fo csv /nh") -eq 0) { $ts = (([string]($SchtasksOut | Select-Object -First 1)) -split '","')[2].Trim('"') }
  # who is at the screen (pc-check.ps1), only with -Seat: it costs a compile and WMI calls on every poll. Unclear is 0.
  # ($Seat is the switch: PowerShell ignores case, so the answer needs another name)
  $atScreen = 'na'
  if ($Seat) { $atScreen = 0; try { . "$PSScriptRoot\pc-check.ps1"; if ((Pc-Seat $Edition) -eq 'seat=1') { $atScreen = 1 } } catch {} }
  Say "running=$($procs.Count) anygame=$($all.Count) log=$([int](Test-Path $Log)) saves=$saves chain=$chain loaded=$loaded task=$ts ready=$ready guard=$guard invite=$invite seat=$atScreen"
  if ($failLine) { Say "fail=$failLine" }
  if ($res) { Say "result=$res" }
}

'post' {
  # a state file without a plain name and time stamp isn't one to act on: with no name the whole of go\out would be
  # deleted, with no ts BepInEx\config before its restore fails
  if (Test-Path $State) {
    $sn = ''; $sts = ''
    try { $j = Get-Content $State -Raw | ConvertFrom-Json; $sn = [string]$j.name; $sts = [string]$j.ts } catch {}
    if ($sn -notmatch '^[A-Za-z0-9_.-]+\z' -or $sn -match '^\.+\z' -or $sts -notmatch '^\d{8}-\d{6}\z') {
      Say "!!! $State has no usable name and ts: nothing was changed. Look at it by hand."; exit 1
    }
  }
  $rc = 0
  $noPrune = $false
  if (-not (Test-Path $State)) { Say 'no state file: pre never completed, nothing to put back' }
  # first of all, before anything can fail: the instance.json a no-instance run moved aside
  else {
    try {
      if ((Get-Content $State -Raw | ConvertFrom-Json).instanceAside) {
        if (Test-Path $Aside) { Move-Item $Aside "$Copy\CWAN\instance.json"; Say 'put CWAN\instance.json back' }
        elseif (Test-Path "$Copy\CWAN\instance.json") { Say 'CWAN\instance.json is already back' }
        else { Say "!!! the instance.json moved aside for this run is missing ($Aside)"; $rc = 1 }
      }
    } catch { Say "!!! putting instance.json back: $_"; $rc = 1 }
  }
  # 1. end this copy's game (only processes whose exe is in the copy)
  $ps = @(CopyProcs)
  if ($ps) {
    Say "ending the copy's game: $(($ps | ForEach-Object { "$($_.ProcessName)/$($_.Id)" }) -join ', ')"
    foreach ($p in $ps) { try { [void]$p.CloseMainWindow() } catch {} }
    $t0 = Get-Date; while ((CopyProcs) -and ((Get-Date) - $t0).TotalSeconds -lt 10) { Start-Sleep 1 }
    foreach ($p in @(CopyProcs)) { try { Stop-Process -Id $p.Id -Force } catch { Say "could not stop $($p.Id): $_" } }
    $t0 = Get-Date; while ((CopyProcs) -and ((Get-Date) - $t0).TotalSeconds -lt 60) { Start-Sleep 1 }   # a dying game can still write
    if (CopyProcs) { Say '!!! the copy is still running after 60 s'; $rc = 1 } else { Say 'the copy closed' }
    Start-Sleep 3
  }
  # 2. the scheduled tasks (the sign-in watcher's is still running when the sign-in never finished)
  if (TaskExists $SigninTask) { [void](Schtasks "/end /tn $SigninTask") }
  foreach ($t in $Task, $ShotTask, $SigninTask) {
    if (TaskExists $t) { [void](Schtasks "/delete /tn $t /f"); if (TaskExists $t) { Say "!!! task $t still exists"; $rc = 1 } else { Say "deleted task $t" } }
  }
  if (-not (Test-Path $State)) { exit $rc }
  $st = Get-Content $State -Raw | ConvertFrom-Json
  $ts = $st.ts
  $o = "$OutD\$($st.name)"
  # 3. collect the run's output
  try {
    SafeRm $o; New-Item -ItemType Directory -Force $o | Out-Null
    foreach ($f in $Log, "$Copy\BepInEx\ErrorLog.log", "$Copy\BepInEx\gpprobe.log", "$LL\Player.log", "$LL\Player-prev.log", "$Tmp\signin-watch.log") { if (Test-Path $f) { Copy-Item $f "$o\" } }
    foreach ($f in 'signin-watch.log', 'signin-watch.vbs', 'signin-ocr.png') { SafeRm "$Tmp\$f" }
    foreach ($s in Get-ChildItem $Copy -Directory -Filter '*-shots' -ErrorAction SilentlyContinue) { Move-Item $s.FullName "$o\$($s.Name)" }
    Copy-Item $Cfg "$o\config-after-run" -Recurse
    if ($Edition -eq 'steam') { $sd = "$LL\CWAN\$($st.id)"; if (Test-Path $sd) { ZipTree $sd "$o\copy-saves-after-run.zip" } }
    else { Get-ChildItem "$Copy\BepInEx" -Recurse -File | ForEach-Object { "{0,12} {1}" -f $_.Length, $_.FullName.Substring($Copy.Length + 1) } | Set-Content "$o\bepinex-files.txt" }
  } catch { Say "!!! collecting output: $_"; $rc = 1 }
  # 4. plugins and config back
  try {
    foreach ($d in $Deployed) { SafeRm "$Plug\$d" }
    if ($st.hadToolkit) { SafeRm "$Plug\ModdingToolkit"; [IO.Compression.ZipFile]::ExtractToDirectory("$Bak\${Pfx}toolkit-$ts.zip", $Plug); Say "put the copy's toolkit back" }
    else { SafeRm "$Plug\ModdingToolkit"; Say 'removed the run''s toolkit (the copy had none)' }
    SafeRm $Cfg; [IO.Compression.ZipFile]::ExtractToDirectory("$Bak\${Pfx}config-$ts.zip", $Copy + '\BepInEx')
    $d1 = Compare-Object @(Get-Content "$Bak\${Pfx}config-$ts.sha256") @(HashList $Cfg)
    if ($d1) { Say '!!! BepInEx\config differs from its snapshot after the restore'; $rc = 1 } else { Say 'put BepInEx\config back (hashes match)' }
    $left = @(Get-ChildItem $Plug -Force -ErrorAction SilentlyContinue | Where-Object { $_.Name -ne 'ModdingToolkit' })
    if ($left) { Say "!!! plugins left after the restore: $($left.Name -join ', ')"; $rc = 1 }
  } catch { Say "!!! plugins/config restore: $_"; $rc = 1 }
  # 5. the copy's own saves back (both editions)
  if (-not $st.id) { }
  elseif ($KeepSaves) { Say 'kept the copy''s saves as the run left them (--keep-copy-saves)' }
  else { CopySavesPost "$LL\CWAN\$($st.id)" $Pfx $st }
  if ($Edition -eq 'steam') {
    # 6. the real saves: compared only, never written, deleted from or restored. A change may be someone's progress in the
    # real game during the run.
    $same = $false; $differs = $false
    try {
      $now = @(HashList $Real); $was = @(Get-Content "$Bak\real-$ts.sha256")
      $diff = Compare-Object $was $now
      if (-not $diff) { Say "real saves unchanged ($($now.Count) files)"; $same = $true }
      else {
        $differs = $true
        Say '!!! THE REAL SAVES CHANGED during this run. Differences (<= was, => now):'
        $diff | Select-Object -First 20 | ForEach-Object { Say "    $($_.SideIndicator) $($_.InputObject)" }
      }
    } catch { Say "!!! real saves check: $_" }
    if (-not $same) {
      $rc = 1
      $zip = KeepRealBackup $ts
      if ($noPrune) { Say "!!! could not rename the backup: nothing is pruned this time" }
      if ($differs) { Say '!!! they were left as they are: the runner never writes them (someone may have played the real game meanwhile)' }
      else { Say '!!! the real saves could not be compared; the runner did not write them' }
      if (Test-Path -LiteralPath $zip) {
        Say "!!! backup from before the run (never pruned): $zip"
        Say "    by hand, only if what is there now is not wanted: close the game, copy $Real elsewhere, then unzip"
        Say "    the files you want from the backup (it holds Save\...) into $LL"
      } else { Say "!!! no backup zip at $zip" }
    }
  } else {
    # 6. Game Pass: LocalLow (it holds the Steam edition's real saves) and the package folder (the Xbox save cache) are
    # verify-only. Nothing in them is written, deleted or restored.
    foreach ($k in $Places.Keys) {
      try {
        $p = $Places[$k]; $was = "$Bak\gp-$k-$ts.sha256"
        if (-not (Test-Path $was)) { if (Test-Path $p) { Say "!!! $k appeared during the run: $p (left in place)"; $rc = 1 }; continue }
        $before = @(Get-Content $was); $now = @(HashList $p $PlaceSkip[$k])
        $d = @(Compare-Object $before $now)
        if (-not $d) { Say "$k unchanged ($($now.Count) files)"; continue }
        $paths = @($d | ForEach-Object { $_.InputObject.Substring($_.InputObject.IndexOf('  ') + 2) } | Sort-Object -Unique)
        $mine = @($paths | Where-Object { $_ -ne 'Wobbly Life\Player.log' -and $_ -ne 'Wobbly Life\Player-prev.log' })
        if ($k -eq 'locallow' -and -not $mine) { Say "locallow unchanged apart from Player.log (left as the run wrote it)"; continue }
        Say "$k CHANGED during the run (<= before, => now):"; $d | Select-Object -First 30 | ForEach-Object { Say "    $($_.SideIndicator) $($_.InputObject)" }
        if ($k -eq 'locallow') { Say "!!! THE REAL SAVES CHANGED (or other files of the unmodded game): $($mine -join ', ')"; $rc = 1 }
        else {
          $wgs = @($paths | Where-Object { $_.StartsWith('SystemAppData\wgs\', [StringComparison]::OrdinalIgnoreCase) })
          if ($wgs) { Say "!!! the Xbox save cache (wgs) changed during a modded run: $(@($wgs | ForEach-Object { Split-Path $_ -Parent } | Sort-Object -Unique) -join ', ')"; $rc = 1 }
        }
        # copies of what is there now, for a look later. Writing old files back could overwrite progress someone made
        # meanwhile, and Gaming Services syncs the package cache with the cloud (D93).
        $bmap = @{}; foreach ($l in $before) { $i = $l.IndexOf('  '); $bmap[$l.Substring($i + 2)] = $l.Substring(0, $i) }
        $nmap = @{}; foreach ($l in $now) { $i = $l.IndexOf('  '); $nmap[$l.Substring($i + 2)] = $l.Substring(0, $i) }
        $keep = "$o\changed-$k"
        foreach ($rel in $nmap.Keys) {
          if ($bmap.ContainsKey($rel) -and $bmap[$rel] -eq $nmap[$rel]) { continue }
          $dst = Join-Path $keep $rel; New-Item -ItemType Directory -Force (Split-Path $dst) | Out-Null
          try { Copy-Item -LiteralPath (Join-Path $p $rel) $dst -Force; Say "    kept a copy of $rel (left in place, not restored)" } catch { Say "    could not keep $rel : $_" }
        }
        foreach ($rel in $bmap.Keys) { if (-not $nmap.ContainsKey($rel)) { Say "    !!! deleted during the run (not re-created): $rel" } }
        Say "!!! $k was left as it is. Copies of the changed files in $keep; the backup from before (never pruned): $Bak\gp-$k-$ts.zip (by hand: unzip the files you want into $p)."
      } catch { Say "!!! $k check: $_"; $rc = 1 }
    }
  }
  if ($Edition -eq 'gp') {
    $used = @(ContainerLines "$o\Player.log")
    if ($used) { Say "!!! the game used an Xbox save container (Player.log):"; $used | Select-Object -First 5 | ForEach-Object { Say "    $_" }; $rc = 1 }
    else { Say 'Player.log: no Xbox save container was used' }
  }
  # 7. the game's display prefs (HKCU key shared by every Wobbly Life exe): put back what they were
  try {
    $null = cmd /c "reg export `"$PrefsKey`" `"$Tmp\prefs-now.reg`" /y >nul 2>&1"
    $a1 = (Get-Content "$Bak\${Pfx}prefs-$ts.reg" -ErrorAction SilentlyContinue | Where-Object { $_ -notmatch 'unity\.player_session' }) -join "`n"
    $a2 = (Get-Content "$Tmp\prefs-now.reg" -ErrorAction SilentlyContinue | Where-Object { $_ -notmatch 'unity\.player_session' }) -join "`n"
    if ($a1 -ne $a2) {
      Copy-Item "$Tmp\prefs-now.reg" "$o\prefs-after-run.reg"
      Say 'the run changed the game''s display prefs (HKCU registry); importing the saved ones back'
      $null = cmd /c "reg import `"$Bak\${Pfx}prefs-$ts.reg`" >nul 2>&1"
      $null = cmd /c "reg export `"$PrefsKey`" `"$Tmp\prefs-now.reg`" /y >nul 2>&1"
      $a3 = (Get-Content "$Tmp\prefs-now.reg" -ErrorAction SilentlyContinue | Where-Object { $_ -notmatch 'unity\.player_session' }) -join "`n"
      if ($a3 -ne $a1) { Say '!!! the prefs key still differs from its export after the import (keys the run added stay)'; $rc = 1 } else { Say 'game display prefs back (export matches)' }
    } else { Say 'game display prefs unchanged' }
    Remove-Item "$Tmp\prefs-now.reg" -ErrorAction SilentlyContinue
  } catch { Say "!!! prefs: $_"; $rc = 1 }
  # 8. done: forget the state. Steam: keep the newest 10 backup sets (go-tk.ps1's rule; gp-* files are never touched,
  # nor sets KeepRealBackup renamed).
  # Game Pass: nothing is pruned (gp.ps1 never pruned; the LocalLow zips are the only record of earlier states
  # of that folder). Prune those by hand when the disk needs it.
  Remove-Item $State -Force
  if ($Edition -eq 'steam' -and -not $noPrune) {
    try {
      $sets = Get-ChildItem $Bak -File -Filter 'real-saves-*.zip' | Sort-Object Name -Descending
      foreach ($x in ($sets | Select-Object -Skip 10)) {
        $t = $x.Name -replace '^real-saves-(.*)\.zip$', '$1'
        foreach ($f in Get-ChildItem $Bak -Force | Where-Object { $_.Name -match [regex]::Escape($t) -and $_.Name -notlike 'gp-*' }) { Say "  prune $($f.Name)"; SafeRm $f.FullName }
      }
    } catch { Say "prune: $_" }
  }
  Say "post done, rc=$rc"
  exit $rc
}

'shot' {   # a screen capture as the logged-in user, into out\runner-shots
  $shotTag = if ($Arg1 -match '^[A-Za-z0-9_.-]+$') { $Arg1 } else { 'shot' }
  New-Item -ItemType Directory -Force "$OutD\runner-shots", $Tmp | Out-Null
  $png = "$OutD\runner-shots\$shotTag-$(Get-Date -Format HHmmss).png"
  $ps = "$Root\scripts\runner-shot.ps1"
  @"
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
`$b = [System.Windows.Forms.SystemInformation]::VirtualScreen
`$bmp = New-Object System.Drawing.Bitmap `$b.Width, `$b.Height
`$g = [System.Drawing.Graphics]::FromImage(`$bmp); `$g.CopyFromScreen(`$b.Left, `$b.Top, 0, 0, `$bmp.Size)
`$bmp.Save('$png', [System.Drawing.Imaging.ImageFormat]::Png); `$g.Dispose(); `$bmp.Dispose()
"@ | Set-Content $ps -Encoding ascii
  if (AsUser $ps $png 20) { Say "shot $png" } else { Say 'no shot' }
}

'keys' {   # WM_CHAR messages to the copy's game window only (never whatever window is in front, the Xbox sign-in included)
  if ($Edition -ne 'gp') { Say 'REFUSED: keys are for Game Pass runs'; exit 2 }
  if ($Arg1 -notmatch '^[a-z0-9]{1,16}$') { Say 'REFUSED: keys must be 1-16 lowercase letters or digits'; exit 2 }
  # A key press at the title screen opens the Xbox sign-in (GameCoreUserManager.AddUser). Sign-in needs the owner's OK
  # (plan step 7, D93), so keys go only to a game whose test plugin blocks it and says so.
  if (-not (ReadShared $Log).Contains('sign-in guard on')) { Say "REFUSED: no 'sign-in guard on' line in $Log"; exit 2 }
  $ps = "$Root\scripts\runner-keys.ps1"; $done = "$Tmp\keys.done"; Remove-Item $done -ErrorAction SilentlyContinue
  @"
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class K {
  [DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern short VkKeyScanW(char c);
  [DllImport("user32.dll")] public static extern uint MapVirtualKeyW(uint code, uint type);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassNameW(IntPtr h, System.Text.StringBuilder b, int n);
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc f, IntPtr l);
  public static string Cls(IntPtr h) { var b = new System.Text.StringBuilder(256); GetClassNameW(h, b, 256); return b.ToString(); }
  // the Unity player window of a process (MainWindowHandle can be another window)
  public static IntPtr UnityWindow(uint pid) {
    IntPtr found = IntPtr.Zero;
    EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); if (p == pid && Cls(h) == "UnityWndClass") { found = h; return false; } return true; }, IntPtr.Zero);
    return found;
  }
}
'@
`$h = [IntPtr]::Zero; `$p = `$null
foreach (`$q in @(Get-Process -ErrorAction SilentlyContinue | Where-Object { `$_.Path -and `$_.Path.StartsWith('$Copy\', [StringComparison]::OrdinalIgnoreCase) })) {
  `$w = [K]::UnityWindow([uint32]`$q.Id); if (`$w -ne [IntPtr]::Zero) { `$h = `$w; `$p = `$q; break }
}
if (`$h -eq [IntPtr]::Zero) { Set-Content '$done' 'no UnityWndClass window in the copy processes'; exit }
`$ok = 0
foreach (`$ch in '$Arg1'.ToCharArray()) {
  # WM_CHAR only: IMGUI builds its text KeyDown events from it; no WM_KEYDOWN, so no key state changes for the game
  `$vk = [K]::VkKeyScanW(`$ch) -band 0xff; `$sc = [K]::MapVirtualKeyW([uint32]`$vk, 0)
  if ([K]::PostMessageW(`$h, 0x102, [IntPtr][int]`$ch, [IntPtr](1 -bor (`$sc -shl 16)))) { `$ok++ }
  Start-Sleep -Milliseconds 200
}
Set-Content '$done' ("posted {0} messages to Unity window {1} (pid {2})" -f `$ok, `$h, `$p.Id)
"@ | Set-Content $ps -Encoding ascii
  if (AsUser $ps $done 30) { Say "keys '$Arg1': $(Get-Content $done)" } else { Say 'keys did not run' }
}

'closebox' {   # Game Pass: close the toolkit's message box in the copy (WM_CLOSE, which an MB_OK box answers with IDOK)
  if ($Edition -ne 'gp') { Say 'REFUSED: closebox is for Game Pass runs'; exit 2 }
  New-Item -ItemType Directory -Force $Tmp | Out-Null
  $ps = "$Root\scripts\runner-closebox.ps1"; $done = "$Tmp\closebox.done"; Remove-Item $done -ErrorAction SilentlyContinue
  @"
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class B {
  [DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassNameW(IntPtr h, System.Text.StringBuilder b, int n);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowTextW(IntPtr h, System.Text.StringBuilder b, int n);
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc f, IntPtr l);
  public static int Close(uint[] pids) {
    int n = 0;
    EnumWindows((h, l) => {
      uint p; GetWindowThreadProcessId(h, out p);
      if (Array.IndexOf(pids, p) < 0) return true;
      var c = new System.Text.StringBuilder(256); GetClassNameW(h, c, 256);
      var t = new System.Text.StringBuilder(256); GetWindowTextW(h, t, 256);
      if (c.ToString() == "#32770" && t.ToString() == "Wobbly Life mods" && PostMessageW(h, 0x0010, IntPtr.Zero, IntPtr.Zero)) n++;
      return true;
    }, IntPtr.Zero);
    return n;
  }
}
'@
`$ids = [uint32[]]@(Get-Process -ErrorAction SilentlyContinue | Where-Object { `$_.Path -and `$_.Path.StartsWith('$Copy\', [StringComparison]::OrdinalIgnoreCase) } | ForEach-Object { `$_.Id })
Set-Content '$done' ([B]::Close(`$ids))
"@ | Set-Content $ps -Encoding ascii
  if (AsUser $ps $done 30) { Say "closed $(Get-Content $done) message box(es)" } else { Say 'closebox did not run' }
}

'signin' {   # Game Pass, --gp-signin: the Xbox sign-in watcher (signin-watch.ps1) as the logged-in user, for <secs>
  if ($Edition -ne 'gp') { Say 'REFUSED: the sign-in watcher is for Game Pass runs'; exit 2 }
  if (-not (Test-Path $State)) { Say 'REFUSED: no run in progress (pre has not run)'; exit 2 }
  $secs = 900; if ($Arg1 -match '^[0-9]{2,4}$') { $secs = [int]$Arg1 }
  $w = "$Root\scripts\signin-watch.ps1"
  if (-not (Test-Path $w)) { Say "REFUSED: no $w"; exit 2 }
  New-Item -ItemType Directory -Force $Tmp | Out-Null
  $vbs = "$Tmp\signin-watch.vbs"
  Set-Content $vbs "CreateObject(`"WScript.Shell`").Run `"powershell -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File $w -Secs $secs -BepLog $Log -Log $Tmp\signin-watch.log`", 0, True" -Encoding ascii
  if ((Schtasks "/create /tn $SigninTask /tr `"wscript.exe $vbs`" /sc once /st 00:00 /it /rl limited /f") -ne 0) { Say "could not create the task: $SchtasksOut"; exit 1 }
  if ((Schtasks "/run /tn $SigninTask") -ne 0) { Say "could not start the task: $SchtasksOut"; exit 1 }
  Say "sign-in watcher started for $secs s (log $Tmp\signin-watch.log)"
}

'loaderprep' {   # Game Pass: record the copy's loader (to put back after the run) before a stage is touched
  if ($Edition -ne 'gp') { Say 'REFUSED: loaders are Game Pass only'; exit 2 }
  if ($Arg1 -notmatch '^[A-Za-z0-9_.-]+$' -or -not (Test-Path "$GP\stage\$Arg1\BepInEx\core")) { Say "REFUSED: no loader stage gp\stage\$Arg1"; exit 2 }
  New-Item -ItemType Directory -Force $Tmp | Out-Null
  if (Test-Path "$Tmp\loader-prev.txt") { Say "REFUSED: an earlier run didn't put the loader back ($Tmp\loader-prev.txt says $(Get-Content "$Tmp\loader-prev.txt"))"; exit 2 }
  if (Test-Path $State) { Say "REFUSED: a run is in progress ($State)"; exit 2 }
  if (GameProcs) { Say 'REFUSED: a Wobbly Life process is running'; exit 2 }
  $cur = CurrentLoader
  if (-not $cur) { Say 'REFUSED: the copy''s loader matches no stage in gp\stage (it could not be put back)'; exit 2 }
  [IO.File]::WriteAllLines("$Tmp\loader-prev.sha256", [string[]]@(LoaderList))
  Set-Content "$Tmp\loader-prev.txt" $cur -Encoding ascii
  Say "the copy runs on $cur ($(@(Get-Content "$Tmp\loader-prev.sha256").Count) loader files listed)"
}

'stagebak' {   # Game Pass: zip a stage's Il2CppInterop DLLs before new ones go in
  if ($Arg1 -notmatch '^[A-Za-z0-9_.-]+$' -or -not (Test-Path "$GP\stage\$Arg1\BepInEx\core")) { Say "REFUSED: no loader stage gp\stage\$Arg1"; exit 2 }
  $ts = Stamp; $z = "$Bak\gp-stage-$Arg1-core-$ts.zip"
  $zz = [IO.Compression.ZipFile]::Open($z, 'Create')
  try { foreach ($f in Get-ChildItem "$GP\stage\$Arg1\BepInEx\core" -Filter 'Il2CppInterop.*.dll') { [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zz, $f.FullName, $f.Name) } } finally { $zz.Dispose() }
  Say "stage $Arg1 : its Il2CppInterop DLLs zipped to $z ($(ZipFileCount $z) files)"
  Get-ChildItem "$GP\stage\$Arg1\BepInEx\core" -Filter 'Il2CppInterop.*.dll' | ForEach-Object { "  before {0} {1}" -f $_.Name, $_.VersionInfo.ProductVersion }
}

'loader' {   # Game Pass: put the copy on stage <Arg1> (loaderprep first)
  if (-not (Test-Path "$Tmp\loader-prev.txt")) { Say 'REFUSED: loaderprep has not run'; exit 2 }
  if (GameProcs) { Say 'REFUSED: a Wobbly Life process is running'; exit 2 }
  $prev = (Get-Content "$Tmp\loader-prev.txt" -Raw).Trim()
  try {
    if ((CurrentLoader) -eq $Arg1) { Say "the copy already runs on $Arg1" }
    else { SwitchLoader $prev $Arg1 }
    Get-ChildItem "$Copy\BepInEx\core" -Filter 'Il2CppInterop.*.dll' | ForEach-Object { "  core {0} {1}" -f $_.Name, $_.VersionInfo.ProductVersion }
  } catch { Say "!!! loader switch: $_"; exit 1 }
}

'loaderback' {   # Game Pass: put the loader recorded by loaderprep back
  if (-not (Test-Path "$Tmp\loader-prev.txt")) { Say 'no loader to put back'; exit 0 }
  if (GameProcs) { Say 'REFUSED: a Wobbly Life process is running'; exit 2 }
  $prev = (Get-Content "$Tmp\loader-prev.txt" -Raw).Trim()
  try {
    $cur = CurrentLoader
    if ($cur -eq $prev) { Say "the copy runs on $prev already" }
    else { if (-not $cur) { $cur = 'unknown' }; SwitchLoader $cur $prev }
    if (Test-Path "$Tmp\loader-prev.sha256") {
      $d = @(Compare-Object @(Get-Content "$Tmp\loader-prev.sha256") @(LoaderList))
      if ($d) { $d | Select-Object -First 20 | ForEach-Object { Say "  $($_.SideIndicator) $($_.InputObject)" }; throw "the copy's loader files differ from before the run ($($d.Count) lines)" }
      Say "  loader files as before the run ($(@(Get-Content "$Tmp\loader-prev.sha256").Count))"
      Remove-Item "$Tmp\loader-prev.sha256"
    }
    Remove-Item "$Tmp\loader-prev.txt"
    Say "loader back on $prev"
  } catch {
    Say "!!! loader restore: $_"
    Say "!!! THE COPY IS LEFT HALF SWITCHED: the run's loader was not (or only partly) swapped back for $prev."
    Say "!!! To finish: close whatever holds the copy's files (its game, a log viewer), then on the laptop, not elevated:"
    Say "    powershell -ExecutionPolicy Bypass -File $Root\scripts\cwan-run.ps1 loaderback -Edition gp"
    exit 1
  }
}

default { Say "unknown action $Action"; exit 2 }
}
