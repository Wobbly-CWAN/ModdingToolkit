# Signs the Game Pass copy in to the Xbox account already on the laptop, without a person: tools/selftest/run --gp-signin
# (only with the owner's OK: it signs the owner's account in). cwan-run.ps1 'signin' starts it as the logged-in user (an
# interactive scheduled task); 'post' ends it. Runs for up to -Secs seconds. From scratch/hosttools-probe (2026-12-18,
# where it signed the copy in unattended).
#  - The Xbox sign-in window ("Welcome back, <gamertag>!") has one green "Let's go" button. Every 3 s the watcher takes a
#    screenshot, finds the largest block of that green (0,135,70), reads its text with Windows OCR, and clicks its middle
#    only when the text says "Let's go" and no console or the game itself is under that point.
#    Why not UI Automation alone: while the game runs, UI Automation doesn't see the live sign-in window (probes 4-6,
#    2026-12-18); it only sees one left over after the game closed. It stays as a second way in.
#  - Before it looks or clicks, it brings the window it needs to the front: the game while it waits at the title, the Xbox
#    window once that is up (a window behind the game or the console is neither seen nor clickable).
#  - While the game sits on "Press any key to continue" (the test kit's "sign-in: waiting at the title screen" line in the
#    copy's BepInEx log; SelfTestPlugin.WaitForSignIn logs it for every kit self-test on Game Pass) and no sign-in window is
#    up, it clicks the game window's lower-left corner every 8 s, which opens the sign-in.
#  - Stops once the kit logs "sign-in: done", when the copy's game has been gone for 30 s, or at -Secs.
# Log: -Log (default D:\cwan-test\go\gp\tmp\signin-watch.log).
# Test without a game: -TestImage <png> runs the green search and the OCR on that picture and prints the result.
param([int]$Secs = 600, [string]$BepLog = 'D:\cwan-test\go\gp\copy\BepInEx\LogOutput.log',
      [string]$Log = 'D:\cwan-test\go\gp\tmp\signin-watch.log', [string]$TestImage = '')

$ErrorActionPreference = 'Continue'
$Tmp = Split-Path -Parent $Log
function Say([string]$m) {
  $line = "{0:HH:mm:ss} {1}" -f (Get-Date), $m
  if ($TestImage) { $line } else { Add-Content -LiteralPath $Log -Value $line }
}

Add-Type -AssemblyName System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type -ReferencedAssemblies System.Drawing @'
using System; using System.Drawing; using System.Drawing.Imaging; using System.Runtime.InteropServices;
public static class SwIn {
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, UIntPtr e);
  [StructLayout(LayoutKind.Sequential)] public struct PT { public int X; public int Y; }
  [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(PT p);
  [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint flags);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  public static IntPtr TopAt(int x, int y) { var p = new PT { X = x, Y = y }; return GetAncestor(WindowFromPoint(p), 2); }
  public static uint PidAt(int x, int y) { var p = new PT { X = x, Y = y }; var h = GetAncestor(WindowFromPoint(p), 2); uint pid; GetWindowThreadProcessId(h, out pid); return pid; }
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc f, IntPtr l);
  public static int XboxWindowCount() {
    int n = 0;
    EnumWindows((h, l) => { if (IsWindowVisible(h)) { var sb = new System.Text.StringBuilder(64); GetWindowText(h, sb, 64); if (sb.ToString() == "Xbox") n++; } return true; }, IntPtr.Zero);
    return n;
  }
  public static IntPtr XboxWindow() {
    IntPtr found = IntPtr.Zero;
    EnumWindows((h, l) => { if (IsWindowVisible(h)) { var sb = new System.Text.StringBuilder(64); GetWindowText(h, sb, 64); if (sb.ToString() == "Xbox") { found = h; return false; } } return true; }, IntPtr.Zero);
    return found;
  }

  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
  [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
  [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint a, uint b, bool attach);
  [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L; public int T; public int R; public int B; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  public static int[] Rect(IntPtr h) { RECT r; return GetWindowRect(h, out r) ? new[] { r.L, r.T, r.R, r.B } : null; }

  // Windows only lets the foreground owner hand the foreground on. A tap of Alt (what a user's keypress does) and joining
  // the foreground thread's input lift that for this process; SW_RESTORE first if the window is minimised.
  public static bool Focus(IntPtr h) {
    if (h == IntPtr.Zero) return false;
    if (GetForegroundWindow() == h) return true;
    if (IsIconic(h)) ShowWindow(h, 9);
    uint pid; uint fg = GetWindowThreadProcessId(GetForegroundWindow(), out pid), me = GetCurrentThreadId();
    bool joined = fg != 0 && fg != me && AttachThreadInput(me, fg, true);
    keybd_event(0x12, 0, 0, UIntPtr.Zero); keybd_event(0x12, 0, 2, UIntPtr.Zero);
    BringWindowToTop(h); SetForegroundWindow(h);
    if (joined) AttachThreadInput(me, fg, false);
    return GetForegroundWindow() == h;
  }

  public static Bitmap Screen() {
    int w = GetSystemMetrics(0), h = GetSystemMetrics(1);
    var b = new Bitmap(w, h, PixelFormat.Format24bppRgb);
    using (var g = Graphics.FromImage(b)) g.CopyFromScreen(0, 0, 0, 0, new Size(w, h));
    return b;
  }

  // The largest 8x8-cell block where most pixels are near (r,g,b); returns x,y,w,h in pixels, or null.
  public static int[] FindColorBlock(Bitmap src, int r0, int g0, int b0, int tol) {
    const int C = 8;
    var bmp = src.PixelFormat == PixelFormat.Format24bppRgb ? src : src.Clone(new Rectangle(0, 0, src.Width, src.Height), PixelFormat.Format24bppRgb);
    int W = bmp.Width, H = bmp.Height, cw = W / C, ch = H / C;
    var hit = new bool[cw, ch];
    var d = bmp.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
    var px = new byte[d.Stride * H]; Marshal.Copy(d.Scan0, px, 0, px.Length); bmp.UnlockBits(d);
    for (int cy = 0; cy < ch; cy++) for (int cx = 0; cx < cw; cx++) {
      int m = 0;
      for (int y = cy * C; y < cy * C + C; y += 2) for (int x = cx * C; x < cx * C + C; x += 2) {
        int i = y * d.Stride + x * 3;
        if (Math.Abs(px[i + 2] - r0) <= tol && Math.Abs(px[i + 1] - g0) <= tol && Math.Abs(px[i] - b0) <= tol) m++;
      }
      hit[cx, cy] = m >= 10;   // of 16 samples
    }
    var seen = new bool[cw, ch]; int[] best = null; int bestN = 0;
    var q = new System.Collections.Generic.Queue<int>();
    for (int sy = 0; sy < ch; sy++) for (int sx = 0; sx < cw; sx++) {
      if (!hit[sx, sy] || seen[sx, sy]) continue;
      int n = 0, x0 = sx, x1 = sx, y0 = sy, y1 = sy; seen[sx, sy] = true; q.Enqueue(sy * cw + sx);
      while (q.Count > 0) {
        int v = q.Dequeue(), x = v % cw, y = v / cw; n++;
        x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
        int[] nx = { x - 1, x + 1, x, x }, ny = { y, y, y - 1, y + 1 };
        for (int k = 0; k < 4; k++) if (nx[k] >= 0 && ny[k] >= 0 && nx[k] < cw && ny[k] < ch && hit[nx[k], ny[k]] && !seen[nx[k], ny[k]]) { seen[nx[k], ny[k]] = true; q.Enqueue(ny[k] * cw + nx[k]); }
      }
      if (n > bestN) { bestN = n; best = new[] { x0 * C, y0 * C, (x1 - x0 + 1) * C, (y1 - y0 + 1) * C }; }
    }
    if (!object.ReferenceEquals(bmp, src)) bmp.Dispose();
    return best;
  }

  // The block's light text as black on white, three times larger: what Windows OCR reads best.
  public static Bitmap TextCrop(Bitmap src, int x, int y, int w, int h) {
    var o = new Bitmap(w * 3, h * 3, PixelFormat.Format24bppRgb);
    for (int j = 0; j < h * 3; j++) for (int i = 0; i < w * 3; i++) {
      var c = src.GetPixel(Math.Min(src.Width - 1, x + i / 3), Math.Min(src.Height - 1, y + j / 3));
      int lum = (c.R * 299 + c.G * 587 + c.B * 114) / 1000;
      o.SetPixel(i, j, lum > 150 ? Color.Black : Color.White);
    }
    return o;
  }
}
'@
[void][SwIn]::SetProcessDPIAware()

# Windows OCR (WinRT) from Windows PowerShell 5.1.
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null = [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType = WindowsRuntime]
$null = [Windows.Graphics.Imaging.BitmapDecoder, Windows.Graphics, ContentType = WindowsRuntime]
$null = [Windows.Storage.StorageFile, Windows.Storage, ContentType = WindowsRuntime]
$AsTask = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
function Await($op, [Type]$t) { $task = $AsTask.MakeGenericMethod($t).Invoke($null, @($op)); [void]$task.Wait(15000); $task.Result }
$Ocr = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()
if (-not $Ocr) { $Ocr = [Windows.Media.Ocr.OcrEngine]::TryCreateFromLanguage((New-Object Windows.Globalization.Language 'en-US')) }

function OcrText([System.Drawing.Bitmap]$bmp) {
  $f = Join-Path $Tmp 'signin-ocr.png'
  $bmp.Save($f, [System.Drawing.Imaging.ImageFormat]::Png)
  $file = Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync($f)) ([Windows.Storage.StorageFile])
  $stream = Await ($file.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
  try {
    $dec = Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
    $sb = Await ($dec.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
    (Await ($Ocr.RecognizeAsync($sb)) ([Windows.Media.Ocr.OcrResult])).Text
  } finally { $stream.Dispose() }
}

# The button: the largest block of (0,135,70), at least 150x16 and four times wider than tall (shot 114 s of the fourth
# probe: 472x32 at 724,818 on a 1920x1080 screen, and nothing else on screen had that colour).
function FindLetsGoOnScreen([System.Drawing.Bitmap]$shot) {
  $b = [SwIn]::FindColorBlock($shot, 0, 135, 70, 14)
  if (-not $b) { return $null }
  $x, $y, $w, $h = $b
  if ($w -lt 150 -or $h -lt 16 -or $w -lt 4 * $h) { return $null }
  $crop = [SwIn]::TextCrop($shot, $x, $y, $w, $h)
  try { $text = OcrText $crop } finally { $crop.Dispose() }
  [pscustomobject]@{ X = $x; Y = $y; W = $w; H = $h; Text = "$text"; IsLetsGo = ("$text" -match '(?i)\ble.{0,3}s?\s*go\b') }   # OCR read it "Lefs go" once (live run, 2026-12-18)
}

if ($TestImage) {
  $img = New-Object System.Drawing.Bitmap $TestImage
  $r = FindLetsGoOnScreen $img
  if ($r) { "green block {0},{1} {2}x{3}, OCR '{4}', Let's go: {5}" -f $r.X, $r.Y, $r.W, $r.H, $r.Text, $r.IsLetsGo } else { 'no green button' }
  $img.Dispose(); exit 0
}

Set-Content -LiteralPath $Log -Value ("{0:HH:mm:ss} watching for {1} s; OCR {2}" -f (Get-Date), $Secs, $(if ($Ocr) { $Ocr.RecognizerLanguage.LanguageTag } else { 'unavailable' }))

$NoClick = 'conhost|OpenConsole|WindowsTerminal|cmd|powershell|pwsh'
$GamePids = { @(Get-Process -Name 'Wobbly Life*' -ErrorAction SilentlyContinue | ForEach-Object { [uint32]$_.Id }) }
$GameWindow = { $g = Get-Process -Name 'Wobbly Life*' -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero } | Select-Object -First 1; if ($g) { $g.MainWindowHandle } else { [IntPtr]::Zero } }
$script:focusNote = @{}
function FocusWin([IntPtr]$h, [string]$what) {
  if ($h -eq [IntPtr]::Zero) { return $false }
  $ok = [SwIn]::Focus($h)
  $k = "$what $ok"
  if (-not $script:focusNote.ContainsKey($k)) { $script:focusNote[$k] = 1; Say ("{0} {1}" -f $what, $(if ($ok) { 'brought to the front' } else { "couldn't be brought to the front" })) }
  $ok
}
function OwnerAt([int]$x, [int]$y) { $p = [SwIn]::PidAt($x, $y); [pscustomobject]@{ Pid = $p; Name = (Get-Process -Id $p -ErrorAction SilentlyContinue).ProcessName } }

function Click([int]$x, [int]$y) {
  [SwIn]::SetCursorPos($x, $y); Start-Sleep -Milliseconds 200
  [SwIn]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 80; [SwIn]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
}

# UI Automation, the second way: works on a sign-in window whose game has closed. Any apostrophe in "Let's go".
function PressLetsGoByUia {
  try {
    $btnCond = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
    $all = [System.Windows.Automation.AutomationElement]::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)
    foreach ($w in $all) {
      if ($w.Current.Name -cne 'Xbox') { continue }
      foreach ($b in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, $btnCond)) {
        if ($b.Current.Name -match '^\s*Let.s go\s*$') { $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); return $true }
      }
    }
  } catch { Say ("UI Automation: {0}" -f $_.Exception.Message) }
  $false
}

# The copy's log is the previous run's until the game starts and BepInEx rewrites it. Trust it once it was written
# after the running game started (the watcher usually starts after the game, so the log is already this run's), or once
# it got shorter than at the start, or appeared.
$script:fresh = -not (Test-Path -LiteralPath $BepLog)
$script:lastLen = if ($script:fresh) { 0 } else { (Get-Item -LiteralPath $BepLog).Length }
function GameState {
  if (-not (Test-Path -LiteralPath $BepLog)) { $script:fresh = $true; $script:lastLen = 0; return 'nolog' }
  $item = Get-Item -LiteralPath $BepLog
  $len = $item.Length
  if ($len -lt $script:lastLen) { $script:fresh = $true }
  $script:lastLen = $len
  if (-not $script:fresh) {
    $g = Get-Process -Name 'Wobbly Life*' -ErrorAction SilentlyContinue | Select-Object -First 1
    try { if ($g -and $item.LastWriteTime -ge $g.StartTime) { $script:fresh = $true } } catch { }
  }
  if (-not $script:fresh) { return 'oldlog' }
  # the kit's lines: "sign-in: waiting at the title screen (...)", "sign-in: loading the save data", ..., "sign-in: done"
  $p = @(Get-Content -LiteralPath $BepLog -Tail 400 -ErrorAction SilentlyContinue | Where-Object { $_ -match '\] sign-in: ' }) | Select-Object -Last 1
  if ($p -match 'sign-in: done') { return 'menu' }
  if ($p -match 'sign-in: waiting at the title screen') { return 'title' }
  return 'other'
}

$t0 = Get-Date; $lastKey = [datetime]::MinValue; $lastWin = [datetime]::MinValue; $lastScan = [datetime]::MinValue
$beat = Get-Date; $pressed = 0; $prevState = ''; $lastOcr = ''; $gameSeen = $null
trap { Say ("stopped on an error: {0}" -f $_); break }
while (((Get-Date) - $t0).TotalSeconds -lt $Secs) {
  try {
    $state = GameState
    if ($state -ne $prevState) { Say "game state: $state"; $prevState = $state }
    if ($state -eq 'menu') { Say 'the kit says the sign-in is done'; break }
    if (@(& $GamePids).Count -gt 0) {
      if (-not $gameSeen) { $gw = & $GameWindow; if ($gw -ne [IntPtr]::Zero) { [void](FocusWin $gw 'the game window') } }
      $gameSeen = Get-Date
    }
    elseif ($gameSeen -and ((Get-Date) - $gameSeen).TotalSeconds -ge 30) { Say 'the game closed'; break }
    if (((Get-Date) - $beat).TotalSeconds -ge 30) { $beat = Get-Date; Say "still watching ($state)" }

    if (((Get-Date) - $lastScan).TotalSeconds -ge 3) {
      $lastScan = Get-Date
      $xw = [SwIn]::XboxWindow()
      if ($xw -ne [IntPtr]::Zero) { $lastWin = Get-Date; [void](FocusWin $xw 'the Xbox window'); Start-Sleep -Milliseconds 500 }
      $shot = [SwIn]::Screen()
      try { $btn = FindLetsGoOnScreen $shot } finally { $shot.Dispose() }
      if ($btn) {
        $lastWin = Get-Date
        if ($btn.Text -ne $lastOcr) { $lastOcr = $btn.Text; Say ("green block {0},{1} {2}x{3}, OCR '{4}'" -f $btn.X, $btn.Y, $btn.W, $btn.H, $btn.Text) }
        if ($btn.IsLetsGo) {
          $cx = $btn.X + [int]($btn.W / 2); $cy = $btn.Y + [int]($btn.H / 2); $o = OwnerAt $cx $cy
          if ((& $GamePids) -contains $o.Pid -or $o.Name -match $NoClick) { Say ("not clicking {0},{1}: {2} is there" -f $cx, $cy, $o.Name) }
          else { Click $cx $cy; $pressed++; Say ("clicked Let's go at {0},{1} ({2})" -f $cx, $cy, $o.Name); Start-Sleep -Seconds 4; continue }
        }
      }
    }
    if (PressLetsGoByUia) { $pressed++; $lastWin = Get-Date; Say "pressed Let's go (UI Automation)"; Start-Sleep -Seconds 4; continue }
    if ([SwIn]::XboxWindowCount() -gt 0) { $lastWin = Get-Date }

    # Click through the title only while no sign-in window is up, and not right after one closed.
    if ($state -eq 'title' -and ((Get-Date) - $lastKey).TotalSeconds -ge 8 -and ((Get-Date) - $lastWin).TotalSeconds -ge 10) {
      $lastKey = Get-Date
      $gw = & $GameWindow
      [void](FocusWin $gw 'the game window'); Start-Sleep -Milliseconds 300
      $r = if ($gw -ne [IntPtr]::Zero) { [SwIn]::Rect($gw) } else { $null }
      $tx, $ty = if ($r) { ($r[0] + 60), ($r[3] - 120) } else { 60, 960 }
      # Only on the game's own window: its BepInEx console belongs to the same process, and a click there starts a text
      # selection that blocks the game's log writes, freezing it (2026-12-19).
      $top = [SwIn]::TopAt($tx, $ty)
      if ($gw -ne [IntPtr]::Zero -and $top -eq $gw) { Click $tx $ty; Say ("title screen: clicked to continue at {0},{1}" -f $tx, $ty) }
      else { $o = OwnerAt $tx $ty; Say ("title screen: not clicking, another window ({0}) covers the game at {1},{2}" -f $o.Name, $tx, $ty) }
    }
  } catch { Say ("loop error: {0}" -f $_.Exception.Message) }
  Start-Sleep -Milliseconds 1000
}
Say ("stopped after {0:N0} s; Let's go pressed {1} time(s)" -f ((Get-Date) - $t0).TotalSeconds, $pressed)
