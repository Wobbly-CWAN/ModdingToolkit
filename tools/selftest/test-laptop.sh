#!/usr/bin/env bash
# The laptop side's guards, checked on the real laptop slot without a game: each refusal of win/cwan-run.ps1 is
# triggered and must exit 2 with nothing changed (both copies' plugins, the backups, the state files, the tasks, the out
# folder). Runs as the real runner does (unelevated through lim-run.cmd) and holds the laptop lock while it works.
# What it can't trigger here: "nobody is logged in" (someone always is while the slot is in use); the real runs cover
# the snapshots, the restore, the prefs import and the backup cleanup.
# SKIP_GP_PREPOST=1 leaves out gp-pre-post, the one step that runs a real Game Pass pre and post (it reads the Xbox save
# cache and LocalLow and writes into go\backups); go\backups isn't listed either then.
# Usage: [SKIP_GP_PREPOST=1] tools/selftest/test-laptop.sh [pc]   (default laptop: WINHOST or WIN_HOST in local.env is its
# address; another name of WIN_PCS takes its address, folder and lock from its row, and leaves out the Game Pass checks)
set -u
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
tk_repo=$(cd "$here/../.." && pwd)
. "$tk_repo/local.env"
. "$here/lib/common.sh"
. "$here/lib/pcs.sh"
pc=${1:-laptop}
is_win "$pc" || { echo "test-laptop: '$pc' is neither laptop nor a PC named in WIN_PCS" >&2; exit 2; }
pcs_check "$pc" || exit 2
pc_row "$pc"
WINHOST=${pc_host:?set WIN_HOST in local.env}; WIN_SSH=$pc_ssh; WIN_KEY_ALIAS=$pc_alias; R_WIN_ROOT=$pc_root; R_WIN_SEAT=$pc_seat; R_WIN_PROFILES=$pc_profiles
lock=$pc_lock
if ! held "$pc"; then
  declare -a says=("CWAN_LOCKS_HELD=${CWAN_LOCKS_HELD:-} $pc"); [ "$pc" != laptop ] || says+=(CWAN_WIN_LOCK_HELD=1)
  if [ "$pc" != laptop ] && any_held; then
    exec flock -n -E 2 "$lock" env "${says[@]}" bash "$0" "$@"   # never waits with another PC's lock held
  fi
  flock -n "$lock" true || echo "waiting for the $pc lock $lock"
  exec flock "$lock" env "${says[@]}" bash "$0" "$@"
fi
edition=steam
. "$here/lib/winssh.sh" || exit 2
G=$pc_root

backups_list="\$b = @(Get-ChildItem '$G\\backups' -Name | Sort-Object); 'backups ' + \$b.Count + ' ' + (\$b | Select-Object -Last 1)"
[ "${SKIP_GP_PREPOST:-0}" = 1 ] && backups_list=""
# what must not change: state files, both copies' plugins and patchers, backups, out\, our tasks, the loader record
snapshot() {
  wl_psc "
'state steam ' + (Test-Path '$G\\tmp\\state.json'); 'state gp ' + (Test-Path '$G\\gp\\tmp\\state.json')
'loader-prev ' + (Test-Path '$G\\gp\\tmp\\loader-prev.txt')
'plugins steam ' + ((Get-ChildItem '$G\\copy\\BepInEx\\plugins' -Name -ErrorAction SilentlyContinue) -join ',')
'plugins gp ' + ((Get-ChildItem '$G\\gp\\copy\\BepInEx\\plugins' -Name -ErrorAction SilentlyContinue) -join ',')
'patchers gp ' + ((Get-ChildItem '$G\\gp\\copy\\BepInEx\\patchers' -Name -ErrorAction SilentlyContinue) -join ',')
'toolkit steam ' + (Get-FileHash '$G\\copy\\BepInEx\\plugins\\ModdingToolkit\\ModdingToolkit.dll' -ErrorAction SilentlyContinue).Hash
'config steam ' + @(Get-ChildItem '$G\\copy\\BepInEx\\config' -File -ErrorAction SilentlyContinue).Count
$backups_list
'out ' + ((Get-ChildItem '$G\\out' -Name | Sort-Object) -join ',')
foreach (\$t in 'CWAN-RUN-selftest','CWAN-RUN-shot') { cmd /c \"schtasks /query /tn \$t >nul 2>&1\"; 'task ' + \$t + ' ' + (\$LASTEXITCODE -eq 0) }
" | tr -d '\r'
}
# a staged run (DLL names only; nothing here is ever launched): stage <edition> [file to leave out]
stage_dir=$(mktemp -d /tmp/test-laptop-stage.XXXX)
# on every exit: a fake state file left on the PC would make the next run refuse
drop_fake_states() { wl_psc "foreach (\$p in '$G\\tmp\\state.json','$G\\gp\\tmp\\state.json') { if ((Test-Path \$p) -and ((Get-Content \$p -Raw) -match 'runnerTest')) { Remove-Item -LiteralPath \$p; 'removed a fake state file' } }"; }
trap 'trap "" INT TERM HUP; drop_fake_states; rm -rf "$stage_dir"' EXIT
trap 'exit 130' INT TERM HUP
stage() {
  rm -rf "$stage_dir/runner"; mkdir "$stage_dir/runner"; local S=$stage_dir/runner
  printf 'MZ fake' > "$S/RunnerFake.dll"; printf 'MZ fake' > "$S/ModdingToolkit.dll"
  echo "RunnerFake=RunnerFake.dll" > "$S/deployed.txt"; printf 'Wobbly Life.exe' > "$S/exe.txt"; printf '%s' "$1" > "$S/edition.txt"
  printf '[SelfTest]\nAuto = true\n' > "$S/selftest.cfg"; printf 'cwan.runnerfake' > "$S/selftest-guid.txt"; printf 'Runner Fake' > "$S/testplugin.txt"
  [ -n "${2:-}" ] && rm -f "$S/$2"
  wl_stage "$S" || { echo "staging failed"; exit 1; }
}
pass=0; fail=0; skipped=0
[ "$pc_gp" = 1 ] || { skipped=1; echo "SKIPPED the Game Pass checks: $pc has no Game Pass copy"; }
# check <name> <want rc> <text the output must have> <edition> <action args...>
check() {
  local name=$1 want=$2 text=$3; edition=$4; shift 4
  local f; f=$(mktemp); LIMWAIT=120 wl_lim "$@" > "$f"; local rc=$WL_RC o now; o=$(cat "$f"); rm -f "$f"; now=$(snapshot)
  local ok=1 why=""
  [ "$rc" = "$want" ] || { ok=0; why="exit $rc, wanted $want"; }
  grep -q -- "$text" <<< "$o" || { ok=0; why="$why; no '$text' in the output"; }
  [ "$now" = "$before" ] || { ok=0; why="$why; the laptop changed: $(diff <(echo "$before") <(echo "$now") | head -6 | tr '\n' ' ')"; }
  if [ $ok = 1 ]; then pass=$((pass+1)); echo "ok   $name (exit $rc)"; else fail=$((fail+1)); echo "FAIL $name: $why"; echo "$o" | sed 's/^/     | /' | tail -12; fi
}
ps_ok() { wl_psc "$1" | tr -d '\r'; }

echo "$pc $WINHOST"
wl_push || { echo "FAIL push/parse"; exit 1; }
echo "ok   parse (cwan-run.ps1 has no parse errors on the laptop)"; pass=$((pass+1))
# the account, Steam and save checks (read only): a PC other than the laptop must pass them
run_checks "$([ "$pc_seat" = strict ] && echo strict || echo report)"
before=$(snapshot)
grep -q 'state steam False' <<< "$before" && grep -q 'state gp False' <<< "$before" || { echo "a run's state file exists on the laptop: not testing (another run in progress or left over)"; echo "$before"; exit 1; }
echo "$before" | sed 's/^/  before: /'

stage steam
check game-running 2 'a Wobbly Life process is running' steam pre rtest -GameName explorer
check steam-missing 2 'Steam is not running' steam pre rtest -SteamName nosuchprocessxyz
check launch-without-pre 2 'pre has not run' steam launch
check post-without-state 0 'no state file' steam post
# a leftover state file (another run didn't finish): both editions refuse
ps_ok "Set-Content '$G\\tmp\\state.json' '{\"runnerTest\":1}'" >/dev/null; before=$(snapshot)
check state-left 2 'an earlier run left' steam pre rtest
if [ "$pc_gp" = 1 ]; then
stage gp
check state-other 2 'other copy is in progress' gp pre rtest
fi
ps_ok "if ((Get-Content '$G\\tmp\\state.json' -Raw) -match 'runnerTest') { Remove-Item '$G\\tmp\\state.json' }" >/dev/null
if [ "$pc_gp" = 1 ]; then
ps_ok "Set-Content '$G\\gp\\tmp\\state.json' '{\"runnerTest\":1}'" >/dev/null; before=$(snapshot)
check gp-state-left 2 'an earlier run left' gp pre rtest
stage steam
check gp-state-other 2 'other copy is in progress' steam pre rtest
ps_ok "if ((Get-Content '$G\\gp\\tmp\\state.json' -Raw) -match 'runnerTest') { Remove-Item '$G\\gp\\tmp\\state.json' }" >/dev/null
fi
# leftover plugins
ps_ok "New-Item -ItemType Directory '$G\\copy\\BepInEx\\plugins\\RunnerTestLeftover' | Out-Null" >/dev/null; before=$(snapshot)
check leftover-plugin 2 'leftover plugins' steam pre rtest
ps_ok "Remove-Item '$G\\copy\\BepInEx\\plugins\\RunnerTestLeftover'" >/dev/null
if [ "$pc_gp" = 1 ]; then
stage gp
ps_ok "New-Item -ItemType Directory -Force '$G\\gp\\copy\\BepInEx\\plugins\\RunnerTestLeftover' | Out-Null" >/dev/null; before=$(snapshot)
check gp-leftover-plugin 2 'leftover plugins' gp pre rtest
ps_ok "Remove-Item '$G\\gp\\copy\\BepInEx\\plugins\\RunnerTestLeftover'" >/dev/null
fi
before=$(snapshot)
# the stage
stage steam deployed.txt; check no-deployed 2 'no deployed.txt' steam pre rtest
stage steam selftest.cfg; check staged-file-missing 2 'missing staged file' steam pre rtest
stage gp; check edition-mismatch 2 'the stage is for gp' steam pre rtest
# Game Pass: without CWAN\instance.json pre refuses, and a no-instance run refuses while an earlier one's file is aside
if [ "$pc_gp" = 1 ]; then
I="$G\\gp\\copy\\CWAN\\instance.json"
ps_ok "Move-Item '$I' '$G\\gp\\tmp\\instance.json.runnertest'" >/dev/null; before=$(snapshot)
stage gp; check gp-no-instance-json 2 'no CWAN/instance.json' gp pre rtest
ps_ok "Move-Item '$G\\gp\\tmp\\instance.json.runnertest' '$I'" >/dev/null
ps_ok "Set-Content '$G\\gp\\tmp\\instance.json.aside' 'runnertest'" >/dev/null; before=$(snapshot)
stage gp; : > "$stage_dir/runner/no-instance.txt"; wl_stage "$stage_dir/runner"
check gp-aside-left 2 'still aside' gp pre rtest
ps_ok "if ((Get-Content '$G\\gp\\tmp\\instance.json.aside' -Raw) -match 'runnertest') { Remove-Item '$G\\gp\\tmp\\instance.json.aside' }" >/dev/null
# Game Pass: pre and post with no game run leave instance.json in place, and LocalLow is listed without the copies' saves
if [ "${SKIP_GP_PREPOST:-0}" = 1 ]; then
  skipped=$((skipped+1)); echo "SKIPPED gp-pre-post (SKIP_GP_PREPOST=1): no Game Pass pre/post was run"
else
stage gp; o=$(LIMWAIT=600 wl_lim pre rtestprepost; LIMWAIT=600 wl_lim post)
if grep -q 'pre done' <<< "$o" && grep -q 'post done, rc=0' <<< "$o" && ps_ok "Test-Path '$I'" | grep -q True \
    && ps_ok "\$f = Get-ChildItem '$G\\backups' -Filter 'gp-locallow-*.sha256' | Sort-Object Name | Select-Object -Last 1; @(Get-Content \$f.FullName | Where-Object { \$_ -match '  Wobbly Life\\\\CWAN\\\\' }).Count" | grep -qx 0; then
  pass=$((pass+1)); echo "ok   gp-pre-post"
else fail=$((fail+1)); echo "FAIL gp-pre-post"; echo "$o" | sed 's/^/     | /' | tail -15; fi
fi
fi
before=$(snapshot)
# Game Pass: keys need the sign-in guard line; loaders
if [ "$pc_gp" = 1 ]; then
if ps_ok "if (Test-Path '$G\\gp\\copy\\BepInEx\\LogOutput.log') { (Get-Content '$G\\gp\\copy\\BepInEx\\LogOutput.log' -Raw).Contains('sign-in guard on') } else { 'False' }" | grep -q True; then
  echo "skip keys-guard: the Game Pass copy's last log has the guard line"
else check keys-guard 2 "no 'sign-in guard on' line" gp keys abc; fi
check loader-unknown-stage 2 'no loader stage' gp loaderprep nosuchstage
check loader-without-prep 2 'loaderprep has not run' gp loader fork794
ps_ok "Set-Content '$G\\gp\\tmp\\loader-prev.txt' 'runnertest'" >/dev/null; before=$(snapshot)
check loader-left 2 "didn't put the loader back" gp loaderprep fork794
ps_ok "if ((Get-Content '$G\\gp\\tmp\\loader-prev.txt' -Raw) -match 'runnertest') { Remove-Item '$G\\gp\\tmp\\loader-prev.txt' }" >/dev/null
fi
before=$(snapshot)
# the bash side: a toolkit with IgnoresAccessChecksTo is refused before the laptop is touched
bad=$(mktemp /tmp/bad-tk.XXXX.dll); printf 'x IgnoresAccessChecksToAttribute x' > "$bad"
fake=$(mktemp /tmp/fake-test.XXXX.dll); printf 'MZ \x01\x00\x0fcwan.runnerfake\x0bRunner Fake\x031.0\x00\x00' > "$fake"
o=$("$tk_repo/tools/selftest/run" "$fake" --on "$pc" --tk "$bad" --out "$stage_dir/o" 2>&1); rc=$?
rm -f "$bad" "$fake"
now=$(snapshot)
if [ $rc = 2 ] && grep -q IgnoresAccessChecksTo <<< "$o" && [ "$now" = "$before" ]; then pass=$((pass+1)); echo "ok   strict (exit 2)"; else fail=$((fail+1)); echo "FAIL strict: exit $rc"; echo "$o" | tail -5; fi
wl_psc "Remove-Item -Recurse -Force '$G\\stage\\runner' -ErrorAction SilentlyContinue" >/dev/null
echo "-- $pass passed, $fail failed$([ $skipped = 0 ] || echo ", $skipped SKIPPED")"
[ $fail = 0 ]
