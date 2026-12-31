# Read-only checks of a Windows test PC, for lib/laptop.sh (run elevated) and for cwan-run.ps1's 'status'. It changes
# nothing, and prints only numbers, yes/no words and save files' paths below their Save folder: never a name, SID, Steam
# ID or a line of a Steam file. An action's answer is what stands between BEGIN and END; without END the caller refuses.
#   seat   seat=1, or seat=0 why=<nobody|unsure|other-account|second-account|steam-owner>; then locked=<0|1|?>
#   steam  offline=1 since=<yyyyMMddHHmmss, steam.exe's start>, or offline=0 why=<word>
#   saves  per Windows account with a Save folder: "A <n> own=<0|1> files=<count>", then "S <n> <sha256> <path>" each
# Without an action it only defines its functions (the parameters' names are its own, so that dot-sourcing it leaves the
# caller's $Action and $Edition alone).
param([string]$PcAction = '', [string]$PcEdition = 'steam')

function Pc-Native {
  if ('CwanPcWts' -as [type]) { return }
  Add-Type @'
using System; using System.Runtime.InteropServices;
public static class CwanPcWts {
  [StructLayout(LayoutKind.Sequential)] public struct Info { public int SessionId; public IntPtr Station; public int State; }
  [DllImport("kernel32.dll")] public static extern uint WTSGetActiveConsoleSessionId();
  [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool WTSQuerySessionInformationW(IntPtr server, int session, int what, out IntPtr buffer, out int bytes);
  [DllImport("wtsapi32.dll", SetLastError = true)] static extern bool WTSEnumerateSessionsW(IntPtr server, int reserved, int version, out IntPtr info, out int count);
  [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(IntPtr p);
  public static string Query(int session, int what) {
    IntPtr p; int n;
    if (!WTSQuerySessionInformationW(IntPtr.Zero, session, what, out p, out n)) throw new System.ComponentModel.Win32Exception();
    try { return Marshal.PtrToStringUni(p); } finally { WTSFreeMemory(p); }
  }
  public static int[] Sessions() {
    IntPtr p; int n;
    if (!WTSEnumerateSessionsW(IntPtr.Zero, 0, 1, out p, out n)) throw new System.ComponentModel.Win32Exception();
    try {
      var ids = new int[n]; int size = Marshal.SizeOf(typeof(Info));
      for (int i = 0; i < n; i++) ids[i] = ((Info)Marshal.PtrToStructure(new IntPtr(p.ToInt64() + i * size), typeof(Info))).SessionId;
      return ids;
    } finally { WTSFreeMemory(p); }
  }
}
'@
}

function Pc-Me { [Security.Principal.WindowsIdentity]::GetCurrent().User.Value }

function Pc-Procs([string]$name) {
  $ErrorActionPreference = 'Stop'
  Get-CimInstance Win32_Process -Filter "Name='$name'" | ForEach-Object {
    [pscustomobject]@{ Session = $_.SessionId; Sid = (Invoke-CimMethod -InputObject $_ -MethodName GetOwnerSid).Sid; Path = $_.ExecutablePath; Started = $_.CreationDate }
  }
}

# Is the ssh account (this process) the one at the screen, alone, and (Steam edition) the owner of Steam?
function Pc-Seat([string]$edition) {
  $ErrorActionPreference = 'Stop'
  try {
    Pc-Native
    $me = Pc-Me
    $id = [CwanPcWts]::WTSGetActiveConsoleSessionId()
    if ($id -eq [uint32]::MaxValue) { return 'seat=0 why=nobody' }
    $user = [CwanPcWts]::Query([int]$id, 5)
    if (-not $user) { return 'seat=0 why=nobody' }
    $domain = [CwanPcWts]::Query([int]$id, 7)
    try { $there = (New-Object Security.Principal.NTAccount($domain, $user)).Translate([Security.Principal.SecurityIdentifier]).Value }
    catch { return 'seat=0 why=nobody' }
    # a second source: whose desktop shell runs in that session
    $shells = @(Pc-Procs 'explorer.exe' | Where-Object { $_.Session -eq $id })
    if ($shells.Count -eq 0 -or @($shells | Where-Object { $_.Sid -ne $there }).Count -gt 0) { return 'seat=0 why=unsure' }
    if ($there -ne $me) { return 'seat=0 why=other-account' }
    foreach ($s in [CwanPcWts]::Sessions()) {
      if ($s -ne $id -and [CwanPcWts]::Query($s, 5)) { return 'seat=0 why=second-account' }
    }
    if ($edition -eq 'steam') {
      $steam = @(Pc-Procs 'steam.exe')
      if ($steam.Count -ne 1 -or $steam[0].Session -ne $id -or $steam[0].Sid -ne $me) { return 'seat=0 why=steam-owner' }
    }
    'seat=1'
  } catch { 'seat=0 why=unsure' }
}

function Pc-Locked {
  try {
    Pc-Native
    $id = [CwanPcWts]::WTSGetActiveConsoleSessionId()
    [int](@(Get-Process -Name LogonUI -ErrorAction SilentlyContinue | Where-Object { $_.SessionId -eq $id }).Count -gt 0)
  } catch { '?' }
}

# loginusers.vdf's text: 'ok' when exactly one account has AutoLogin 1 and that account WantsOfflineMode 1
function Pc-VdfOffline([string]$text) {
  $root = @{}; $stack = New-Object Collections.Stack; $cur = $root; $key = $null
  foreach ($m in [regex]::Matches($text, '"((?:\\.|[^"\\])*)"|([{}])|//[^\r\n]*|(\S)')) {
    if ($m.Groups[1].Success) {
      $v = $m.Groups[1].Value
      if ($null -eq $key) { $key = $v; continue }
      if ($cur.ContainsKey($key)) { return 'vdf' }
      $cur[$key] = $v; $key = $null
    } elseif ($m.Groups[2].Value -eq '{') {
      if ($null -eq $key -or $cur.ContainsKey($key)) { return 'vdf' }
      $t = @{}; $cur[$key] = $t; $stack.Push($cur); $cur = $t; $key = $null
    } elseif ($m.Groups[2].Value -eq '}') {
      if ($null -ne $key -or $stack.Count -eq 0) { return 'vdf' }
      $cur = $stack.Pop()
    } elseif ($m.Groups[3].Success) { return 'vdf' }
  }
  if ($stack.Count -ne 0 -or $null -ne $key) { return 'vdf' }
  $users = $root['users']
  if ($users -isnot [hashtable]) { return 'vdf' }
  $auto = @($users.GetEnumerator() | ForEach-Object { $_.Value } | Where-Object { $_ -is [hashtable] -and $_['AutoLogin'] -eq '1' })
  if ($auto.Count -ne 1) { return 'account' }
  if ($auto[0]['WantsOfflineMode'] -ne '1') { return 'wants-online' }
  'ok'
}

# connection_log.txt's lines: 'ok' when nothing since Steam's last start (its "Client version:" line, which must be of
# the running steam.exe) tried to log on or connect. "Logged Off" alone says nothing: Steam says it while it retries.
function Pc-LogOffline([string[]]$lines, [datetime]$started) {
  $from = -1
  for ($i = $lines.Count - 1; $i -ge 0; $i--) { if ($lines[$i] -match 'Client version:') { $from = $i; break } }
  if ($from -lt 0 -or $lines[$from] -notmatch '^\[(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)\]') { return 'log-nostart' }
  $at = [datetime]::ParseExact($Matches[1], 'yyyy-MM-dd HH:mm:ss', [Globalization.CultureInfo]::InvariantCulture)
  if ($at -lt $started.AddSeconds(-10)) { return 'log-old' }
  for ($i = $from; $i -lt $lines.Count; $i++) {
    if ($lines[$i] -match 'LogOn\(\) called|\[Connecting|\[Connected|\[Logging On|\[Logged On') { return 'online' }
  }
  'ok'
}

function Pc-ReadShared([string]$p) {
  $fs = [IO.File]::Open($p, 'Open', 'Read', 'ReadWrite'); $sr = New-Object IO.StreamReader($fs)
  try { $sr.ReadToEnd() } finally { $sr.Dispose(); $fs.Dispose() }
}

function Pc-Steam {
  $ErrorActionPreference = 'Stop'
  try {
    $steam = @(Pc-Procs 'steam.exe')
    if ($steam.Count -ne 1 -or -not $steam[0].Path) { return 'offline=0 why=no-steam' }
    # a fresh Steam hasn't tried to connect yet, so its log can't say anything
    if (((Get-Date) - $steam[0].Started).TotalSeconds -lt 60) { return 'offline=0 why=just-started' }
    $dir = Split-Path -Parent $steam[0].Path
    $r = Pc-VdfOffline (Pc-ReadShared "$dir\config\loginusers.vdf")
    if ($r -eq 'ok') { $r = Pc-LogOffline ((Pc-ReadShared "$dir\logs\connection_log.txt") -split "`r?`n") $steam[0].Started }
    if ($r -eq 'ok') { "offline=1 since=$($steam[0].Started.ToString('yyyyMMddHHmmss', [Globalization.CultureInfo]::InvariantCulture))" } else { "offline=0 why=$r" }
  } catch { 'offline=0 why=unreadable' }
}

# every real Windows account's save folder, hashed. Accounts are numbers: their place among the profiles ordered by SID.
function Pc-Saves {
  $ErrorActionPreference = 'Stop'
  $me = Pc-Me; $n = 0
  $keys = @(Get-ChildItem 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList' |
    Where-Object { $_.PSChildName -match '^S-1-(5-21|12-1)-[0-9-]+$' } | Sort-Object PSChildName)
  foreach ($k in $keys) {
    $n++
    $profileDir = (Get-ItemProperty -LiteralPath $k.PSPath).ProfileImagePath
    $save = "$profileDir\AppData\LocalLow\RubberBandGames\Wobbly Life\Save"
    if (-not (Test-Path -LiteralPath $save)) { continue }
    $base = (Resolve-Path -LiteralPath $save).Path.TrimEnd('\')
    $files = @(Get-ChildItem -LiteralPath $save -Recurse -File -Force | Sort-Object FullName)
    "A $n own=$([int]($k.PSChildName -eq $me)) files=$($files.Count)"
    foreach ($f in $files) {
      $h = try { (Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash.ToLower() } catch { 'UNREADABLE' }
      "S $n $h $($f.FullName.Substring($base.Length + 1))"
    }
  }
}

if ($PcAction) {
  $ErrorActionPreference = 'Stop'
  $ProgressPreference = 'SilentlyContinue'   # progress text would come over ssh and glue itself to a line
  try {
    'BEGIN'
    switch ($PcAction) {
      'seat' { Pc-Seat $PcEdition; "locked=$(Pc-Locked)" }
      'steam' { Pc-Steam }
      'saves' { Pc-Saves }
      default { throw 'unknown action' }
    }
    'END'
  } catch { 'error' }   # no message: it can carry a path with an account's name
}
