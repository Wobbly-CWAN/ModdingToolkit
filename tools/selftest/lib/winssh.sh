# SSH helpers for the Windows laptop slot (from Graphics Overhaul's wl.sh and the toolkit's wl-tk.sh). Source it after
# setting WINHOST (the laptop address), WIN_SSH (its ssh alias), optionally WIN_KEY_ALIAS, and edition (steam|gp;
# wl_lim, wl_ro and wl_check pass it on). R_WIN_ROOT: the PC's test folder (default the laptop's). R_WIN_SEAT=strict: the
# host key must already be known.
win=$(cd "$(dirname "${BASH_SOURCE[0]}")/../win" && pwd)
WIN_SSH=${WIN_SSH:?set WIN_SSH in local.env (the ssh host alias of the laptop)}
winroot=${R_WIN_ROOT:-'D:\cwan-test\go'}
[[ "$winroot" =~ ^[A-Za-z]:\\cwan-test\\go$ ]] || { echo "not a test folder: '$winroot' (<drive>:\\cwan-test\\go)" >&2; return 1; }
winfwd=${winroot//\\//}
# HostName follows DHCP; WIN_KEY_ALIAS (optional) is the address the laptop's host key was first stored under
WSSH=(-o BatchMode=yes -o ConnectTimeout=10 -o HostName="$WINHOST" ${WIN_KEY_ALIAS:+-o "HostKeyAlias=$WIN_KEY_ALIAS"})
[ "${R_WIN_SEAT:-}" != strict ] || WSSH+=(-o StrictHostKeyChecking=yes)
CLIXML='CLIXML|<Objs|</Objs|<Obj |<TN|</TN|<MS|<I64|<PR|<AV|<AI|<Nil|<SR|<T>|</Obj|<S S='
# wl_ps <script.ps1>: runs a script ELEVATED (read-only or go\-only work), CLIXML noise filtered out
wl_ps() {
  local b; b=$(iconv -f UTF-8 -t UTF-16LE "$1" | base64 -w0)
  timeout "${WL_TIMEOUT:-300}" ssh "${WSSH[@]}" "$WIN_SSH" "powershell -NoProfile -NonInteractive -EncodedCommand $b" 2>&1 | { grep -a -v -E "$CLIXML" || true; }
}
wl_psc() { local t; t=$(mktemp --suffix=.ps1); printf '%s\n' "$1" > "$t"; wl_ps "$t"; rm -f "$t"; }
# give a folder under go\ to the logged-in user (files scp'd in by the elevated session belong to Administrators)
wl_own() { wl_psc "icacls '$1' /setowner (whoami) /T /C /Q | Out-Null" >/dev/null; }
wl_push() {
  scp -q "${WSSH[@]}" "$win/cwan-run.ps1" "$win/lim-run.cmd" "$win/signin-watch.ps1" "$win/pc-check.ps1" "$WIN_SSH:$winfwd/scripts/" || return 1
  wl_own "$winroot\\scripts"
  local e f
  for f in cwan-run.ps1 signin-watch.ps1 pc-check.ps1; do
    e=$(wl_psc "\$e=\$null; [void][System.Management.Automation.Language.Parser]::ParseFile('$winroot\\scripts\\$f',[ref]\$null,[ref]\$e); @(\$e).Count")
    [ "$(echo "$e" | tr -d '\r' | tail -1)" = 0 ] || { echo "$f has parse errors on the laptop: $e"; return 1; }
  done
}
# wl_stage <local dir>: replaces stage\runner with the dir's files
wl_stage() {
  wl_psc "\$d = '$winroot\\stage\\runner'; if (Test-Path \$d) { Remove-Item -LiteralPath \$d -Recurse -Force }" >/dev/null
  scp -q -r "${WSSH[@]}" "$1" "$WIN_SSH:$winfwd/stage/runner" || return 1
  wl_own "$winroot\\stage\\runner"
}
# wl_lim <action> [args]: cwan-run.ps1 UNELEVATED as the logged-in user; prints its output, sets WL_RC
wl_lim() {
  local args="-Edition $edition $*"
  [[ "$args" =~ ^[A-Za-z0-9\ _.-]+$ ]] || { echo "bad args: $args" >&2; WL_RC=99; return 99; }
  local t; t=$(mktemp); cat > "$t" <<PS
\$l = '$winroot\logs'
foreach (\$f in 'runner-last.log','runner-last.rc','runner-last.done') { Remove-Item -LiteralPath "\$l\\\$f" -ErrorAction SilentlyContinue }
runas /trustlevel:0x20000 "cmd /c $winroot\scripts\lim-run.cmd $args"
\$t0 = Get-Date
while (-not (Test-Path "\$l\runner-last.done") -and ((Get-Date) - \$t0).TotalSeconds -lt ${LIMWAIT:-900}) { Start-Sleep 1 }
if (-not (Test-Path "\$l\runner-last.done")) { "TIMED OUT after ${LIMWAIT:-900} s" }
Get-Content "\$l\runner-last.log" -ErrorAction SilentlyContinue
"@@rc=" + (Get-Content "\$l\runner-last.rc" -ErrorAction SilentlyContinue)
PS
  local o; o=$(WL_TIMEOUT=$(( ${LIMWAIT:-900} + 60 )) wl_ps "$t"); rm -f "$t"
  printf '%s\n' "$o" | grep -a -v '^@@rc='
  WL_RC=$(printf '%s\n' "$o" | grep -a '^@@rc=' | tail -1 | sed 's/^@@rc=//; s/[^0-9]//g')
  WL_RC=${WL_RC:-98}
}
# wl_ro <action>: cwan-run.ps1 elevated, read-only actions (status)
wl_ro() { wl_psc "& '$winroot\\scripts\\cwan-run.ps1' $* -Edition $edition"; }
# wl_check <seat|steam|saves>: win/pc-check.ps1 elevated, read only; a whole answer ends with END
wl_check() { wl_psc "& '$winroot\\scripts\\pc-check.ps1' $1 -PcEdition $edition"; }
wl_get() { scp -q -r "${WSSH[@]}" "$WIN_SSH:$winfwd/$1" "$2"; }
# wl_drop_fetched <folder under go\, with /> <local dir it was copied into>: deletes the laptop's folder only when every
# file there is in the local dir with the same size; says why when it keeps it
wl_drop_fetched() {
  local rel=$1 to=$2 d list n=0 size path
  [[ "$rel" =~ ^[A-Za-z0-9_.-]+(/[A-Za-z0-9_-][A-Za-z0-9_.-]*)+$ ]] || { echo "kept the laptop's $rel (odd name)"; return 1; }
  d="$winfwd/$rel"
  list=$(wl_psc "\$ErrorActionPreference = 'Stop'; \$ProgressPreference = 'SilentlyContinue'; \$f = @(Get-ChildItem -LiteralPath '$d' -Recurse -File -Force); \$f | ForEach-Object { 'F {0} {1}' -f \$_.Length, \$_.FullName.Substring('$d'.Length + 1) }; 'END ' + \$f.Count" | tr -d '\r')
  while read -r _ size path; do
    n=$((n + 1)); path=${path//\\//}
    [ -f "$to/$path" ] && [ "$(stat -c %s "$to/$path")" = "$size" ] || { echo "!!! kept the laptop's $rel: the fetched $path is missing or has another size"; return 1; }
  done < <(grep -a '^F ' <<<"$list")
  grep -a -qx "END $n" <<<"$list" || { echo "!!! kept the laptop's $rel: its file list didn't come through ($n files read)"; return 1; }
  wl_psc "Remove-Item -LiteralPath '$d' -Recurse -Force" >/dev/null
  echo "removed the laptop's $rel ($n files, all fetched)"
}

