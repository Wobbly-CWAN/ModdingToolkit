#!/usr/bin/env bash
# The laptop backend of tools/selftest/run: one run on the Windows test slot (WIN_SSH in local.env), Steam or Game Pass.
# Started by run with its settings in R_* variables; not meant to be called by hand. A port of
# scratch/toolkit-work/win/run-win-tk.sh (with Graphics Overhaul's wl.sh helpers) and of the Game Pass harness
# scratch/gp-research/step2/win (run2.sh, gprun.sh, gp.sh), driving win/cwan-run.ps1 on the laptop.
#
# The laptop's rules: the SSH session is elevated, so anything that writes runs unelevated as the logged-in user
# (runas /trustlevel through lim-run.cmd) and files we copy over are given to that user; everything stays in
# D:\cwan-test\go\; no system, registry or service changes (the game's own prefs key is exported and put back).
#
# Guards (cwan-run.ps1 does the laptop side; test-laptop.sh checks the refusals without a game):
#   lock       /tmp/wobbly-life-selftest-win.lock, waited on (plain flock, no -o: the run keeps it until its cleanup ends,
#              even if the flock wrapper is killed; ssh closes extra fds, so ControlPersist masters don't inherit it). Callers that
#              already hold it set CWAN_WIN_LOCK_HELD=1. Graphics runs never queue behind it (their own rule).
#   strict     refuse a toolkit or kit DLL with IgnoresAccessChecksTo
#   state      refuse while go\tmp\state.json or go\gp\tmp\state.json exists (an earlier run of this runner, go.ps1,
#              go-tk.ps1 or gp.ps1 didn't put things back)
#   game       refuse while any Wobbly Life process runs on the laptop
#   steam      Steam edition: refuse when the Steam client isn't running there
#   session    refuse when nobody is logged in to a desktop (the game needs one)
#   account    win/pc-check.ps1 (read only), before anything is staged and again right before the launch: the ssh account
#              is the one at the screen, no other account is signed in, and (Steam edition) Steam is that account's. On the
#              laptop it is only reported; on every other PC it refuses, and two polls in a row without it end the run
#   offline    a PC whose Steam must be offline (WIN_STEAM=offline; always on PCs other than the laptop): refused unless
#              the account's settings and Steam's connection log both say so; checked again after the run (a change fails it)
#   all saves  PCs other than the laptop: the save folders of every Windows account are hashed before and after, read
#              only; the count of accounts must match local.env and a difference fails the run (nothing is put back)
#   leftovers  refuse when the copy has plugins other than ModdingToolkit (Game Pass: any patchers too)
#   snapshot   Steam: the real saves (zip + hashes, the counts must match), the copy's saves, config, toolkit folder;
#              Game Pass: LocalLow\RubberBandGames and the package folder (zip + hashes), config, toolkit folder;
#              both: the game's prefs key (reg export)
#   redirect   both editions: the game is ended when "saves go to" is missing after R_REDIRECT_WAIT or a plugin failed to
#              load. Game Pass also fails (and is ended at once) on an Xbox save container line in Player.log;
#              a --no-result probe keeps going on a fail line its own --expect matches (run 6's message box)
#   verify     on every exit: post ends the game, deletes the tasks, removes the deployed plugins, puts the toolkit,
#              config and copy saves back (hash-checked), checks the real saves (never written: a change fails the run and
#              keeps the backup; Game Pass: LocalLow and the package folder are verify-only), imports the prefs back when
#              they changed, and keeps the newest 10 backup sets; the laptop's out\<name> is deleted once the fetched copy
#              matches it (file count and sizes)
#   loader     Game Pass with --gp-loader: the copy's loader is recorded first and put back after the run, with its interop
#   sign-in    Game Pass: keys are refused unless the log says "sign-in guard on" (sign-in waits for the owner's OK);
#              --gp-signin (the default on Game Pass; the owner, 2026-12-19) starts win/signin-watch.ps1, which signs the copy in to the account
#              already on the laptop (clicks the title, then the Xbox window's "Let's go"); post ends it
set -u
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)

. "$here/common.sh"
die() { echo "REFUSED: $*" >&2; echo "RUNNER RESULT: REFUSED"; exit 2; }
expected_fail() { local p; while IFS= read -r p; do [ -n "$p" ] && grep -qE -- "$p" <<<"$1" && return 0; done < <(split_list "${R_EXPECT:-}"); return 1; }

N=${R_NAME:?}; edition=${R_EDITION:?}; out=${R_OUT:?}; guid=${R_GUID:?}; DLL=${R_TEST:?}
TO=${R_TIMEOUT:-2400}; redirect_wait=${R_REDIRECT_WAIT:-90}; secs=${R_SECS:-0}
[[ "$N" =~ ^[A-Za-z0-9_.-]+$ && "$guid" =~ ^[A-Za-z0-9_.-]+$ && "$TO" =~ ^[0-9]+$ ]] || die "bad name, guid or timeout"
WINHOST=${R_WINHOST:?set WIN_HOST in local.env (the laptop address; DHCP moves it)}
WIN_SSH=${R_WIN_SSH:-}; WIN_KEY_ALIAS=${R_WIN_KEY_ALIAS:-}
lock=${R_WIN_LOCK:-/tmp/wobbly-life-selftest-win.lock}
# the PC: every setting's default means the laptop. Any other PC is strict and offline, whatever the settings say, and
# brings its whole row (never the laptop's lock or folder by default).
R_ON=${R_ON:-laptop}; pcseat=report; pcsteam=${R_WIN_STEAM:-any}
if [ "$R_ON" != laptop ]; then
  pcseat=strict; pcsteam=offline
  [[ "$R_ON" =~ ^[a-z][a-z0-9]*$ ]] && [ -n "${R_WIN_LOCK:-}" ] && [ -n "${R_WIN_ROOT:-}" ] && [ -n "$WIN_SSH" ] && [ -n "$WIN_KEY_ALIAS" ] \
    && [[ "${R_WIN_PROFILES:-}" =~ ^[1-9][0-9]*$ ]] && [ "$edition" = steam ] || die "incomplete settings for the PC '$R_ON'"
fi
[ "$pcsteam" = any ] || [ "$pcsteam" = offline ] || die "bad Steam setting '$pcsteam' for the $R_ON"
export R_WIN_SEAT=$pcseat
mkdir -p "$out"

# ---- the PC's lock: wait for it, hold it for the whole run ----
# Never wait while the caller holds another PC's lock (the laptop excepted, which waits as it always has): one try.
if ! held "$R_ON"; then
  if [ "$R_ON" != laptop ] && any_held; then
    exec {pcfd}>>"$lock"
    flock -n "$pcfd" || die "another run holds the $R_ON lock $lock; not waiting with another PC's lock held"
    export CWAN_LOCKS_HELD="${CWAN_LOCKS_HELD:-} $R_ON"
  else
    flock -n "$lock" true || echo "waiting for the $R_ON lock $lock (another session's run)"
    declare -a says=("CWAN_LOCKS_HELD=${CWAN_LOCKS_HELD:-} $R_ON"); [ "$R_ON" != laptop ] || says+=(CWAN_WIN_LOCK_HELD=1)
    exec flock -F "$lock" env "${says[@]}" bash "$0"
  fi
fi
[ -z "${R_PAUSE:-}" ] || [ ! -e "$R_PAUSE" ] || die "paused while waiting for the lock ($R_PAUSE exists)"

. "$here/winssh.sh" || die "bad test folder for the $R_ON"

# ---- the PC's account, Steam and save checks (win/pc-check.ps1, read only). No whole answer means no. ----
pc_check() { WL_TIMEOUT=${2:-120} wl_check "$1" | tr -d '\r' | grep -a -v '^[[:space:]]*$'; }
# answer <text> <key>: the answer's "<key>=..." line(s), or "<key>=0 why=no-answer" when the END line is missing
answer() { if [ "$(tail -n1 <<<"$1")" = END ]; then grep -a "^$2=" <<<"$1" || echo "$2=0 why=no-answer"; else echo "$2=0 why=no-answer"; fi; }
# seat_gate: says what it found; returns 1 when the run must not go on
seat_gate() {
  local o s
  o=$(pc_check seat); s=$(answer "$o" seat)
  if [ "$s" = seat=1 ]; then echo "account check: $s $(grep -a '^locked=' <<<"$o")"
  elif [ "$pcseat" = report ]; then echo "account check (only reported on the $R_ON): $s"
  else echo "REFUSED: the account check on the $R_ON: $s"; return 1; fi
  [ "$pcsteam" = offline ] && [ "$edition" = steam ] || return 0
  s=$(answer "$(pc_check steam)" offline)
  [ "$s" = offline=1 ] || { echo "REFUSED: Steam on the $R_ON isn't certainly offline: $s"; return 1; }
  echo "Steam on the $R_ON is offline"
}
# saves_problem <list>: prints what is wrong with it, nothing when it is whole and as local.env expects
saves_problem() {
  awk -v want="${R_WIN_PROFILES:-0}" '
    ended { bad = "lines after END"; next }
    /^END$/ { ended = 1; next }
    /^S [0-9]+ UNREADABLE / { bad = "a save file is unreadable"; next }
    /^A [0-9]+ own=[01] files=[0-9]+$/ { split($3, o, "="); split($4, f, "="); if ($2 in n) bad = "an account is listed twice"; n[$2] = f[2]; acc++; own += o[2]; next }
    /^S [0-9]+ [0-9a-f]{64} ./ { got[$2]++; next }
    { bad = "no list" }
    END {
      if (!ended) bad = "no END line"
      else if (bad == "") {
        for (a in n) if (got[a] + 0 != n[a] + 0) bad = "the list is incomplete"
        for (a in got) if (!(a in n)) bad = "the list is incomplete"
        if (own != 1) bad = "the ssh account is not exactly one of the accounts with saves"
        if (acc != want + 0) bad = sprintf("%d accounts have saves there, local.env says %d", acc, want)
      }
      if (bad != "") print bad
    }' "$1"
}
saves_before() {
  local f="$out/saves-before.txt" why
  rm -f "$f" "$out/saves-after.txt"
  pc_check saves 600 > "$f"
  why=$(saves_problem "$f") || why="the list couldn't be read"
  [ -z "$why" ] || { echo "REFUSED: the saves on the $R_ON: $why"; return 1; }
  echo "saves listed: $(grep -c '^A ' "$f") accounts, $(grep -c '^S ' "$f") files (only the ssh account's get a backup; the others are compared only)"
}
saves_after() {
  local b="$out/saves-before.txt" a="$out/saves-after.txt" d n left=20 paths
  pc_check saves 600 > "$a"
  [ "$(tail -n1 "$a")" = END ] || { echo "!!! the saves on the $R_ON were not confirmed unchanged: no whole list after the run"; return 1; }
  if cmp -s <(LC_ALL=C sort "$b") <(LC_ALL=C sort "$a"); then echo "saves of all accounts on the $R_ON unchanged"; return 0; fi
  d=$(diff <(LC_ALL=C sort "$b") <(LC_ALL=C sort "$a") | sed -n 's/^[<>] //p')
  for n in $(awk '$1 == "A" || $1 == "S" { print $2 }' <<<"$d" | sort -u); do
    echo "!!! THE SAVES OF ACCOUNT $n CHANGED"
    paths=$(grep -a "^S $n " <<<"$d" | cut -d' ' -f4- | sort -u | head -n "$left")
    [ -z "$paths" ] || { sed 's/^/    /' <<<"$paths"; left=$((left - $(wc -l <<<"$paths"))); }
  done
  echo "!!! the saves on the $R_ON differ (lists: $b, $a). Nothing was put back; only the ssh account's folder has a backup from before."
  return 1
}

# ---- refuse before changing anything ----
tk=${R_TK:-}; kit=${R_KIT:-}; exe=${R_EXE:-Wobbly Life.exe}
[ -n "$tk" ] || die "the $R_ON needs --tk (a ModdingToolkit.dll, or none)"
notk=0; [ "$tk" = none ] && { notk=1; tk=""; }
[ "$kit" = none ] && kit=""
for f in ${tk:+"$tk"} ${kit:+"$kit"} "$DLL"; do [ -f "$f" ] || die "missing $f"; done
for f in ${tk:+"$tk"} ${kit:+"$kit"}; do flagged "$f" && die "$f carries IgnoresAccessChecksTo (a WobblyLifeDir build)"; done
declare -a plug_dirs=() plug_dlls=()
while IFS= read -r it; do
  d=${it%%=*}; f=${it#*=}
  [ "$d" != "$it" ] && [[ "$d" =~ ^[A-Za-z0-9_.-]+$ && "$(basename "$f")" =~ ^[A-Za-z0-9_.-]+\.dll$ ]] && [ -f "$f" ] || die "plugin item '$it' isn't <folder>=<existing dll> (letters, digits, _ . - only)"
  plug_dirs+=("$d"); plug_dlls+=("$f")
done < <(split_list "${R_PLUGINS:-}")
if [ -n "${R_GP_DLLS:-}" ]; then ls "$R_GP_DLLS"/Il2CppInterop.*.dll >/dev/null 2>&1 || die "no Il2CppInterop.*.dll in $R_GP_DLLS"; fi
[[ "${R_GP_LOADER:-x}" =~ ^[A-Za-z0-9_.-]+$ ]] || die "bad --gp-loader name"
for kv in ${R_KEYS:-}; do [[ "$kv" =~ ^[0-9]+:[a-z0-9]{1,16}$ ]] || die "--keys item '$kv' isn't <seconds>:<1-16 lowercase letters or digits>"; done
for s in ${R_SHOTS:-}; do [[ "$s" =~ ^[0-9]+$ ]] || die "--shots item '$s' isn't a number of seconds"; done

# ---- stage what goes to the laptop ----
stage=$(mktemp -d /tmp/selftest-win-stage.XXXXXX); mkdir "$stage/runner"
S=$stage/runner
tname=$(basename "$DLL" .dll)
cp "$DLL" "$S/$tname.dll"
if [ $notk = 1 ]; then echo "no toolkit in this run" > "$S/no-toolkit.txt"; else cp "$tk" "$S/ModdingToolkit.dll"; fi
: > "$S/deployed.txt"
if [ -n "$kit" ]; then cp "$kit" "$S/ModdingToolkit.Testing.dll"; echo "ModdingToolkit.Testing=ModdingToolkit.Testing.dll" >> "$S/deployed.txt"; fi
echo "$tname=$tname.dll" >> "$S/deployed.txt"
for i in "${!plug_dirs[@]}"; do
  b=$(basename "${plug_dlls[$i]}"); cp "${plug_dlls[$i]}" "$S/$b"; echo "${plug_dirs[$i]}=$b" >> "$S/deployed.txt"
done
printf '%s' "$exe" > "$S/exe.txt"
printf '%s' "$edition" > "$S/edition.txt"
printf '%s' "${R_RESULT_TAG:-selftest}" > "$S/tag.txt"
[ "${R_KEEP_COPY_SAVES:-0}" = 1 ] && : > "$S/keep-copy-saves.txt"
[ "${R_GP_NO_INSTANCE:-0}" = 1 ] && [ "$edition" = gp ] && : > "$S/no-instance.txt"
write_cfg "$S/selftest.cfg"
printf '%s' "$guid" > "$S/selftest-guid.txt"
while IFS= read -r entry; do
  [ -n "$entry" ] || continue
  g=${entry%%|*}; lines=${entry#*|}
  [ "$g" != "$entry" ] && [[ "$g" =~ ^[A-Za-z0-9_.-]+$ ]] && [ "$g" != "$guid" ] || { rm -rf "$stage"; die "guest cfg entry '${entry:0:60}' isn't <guid>|<lines>"; }
  printf '%b\n' "$lines" > "$S/guestcfg-$g.cfg"
  echo "guest config: $g.cfg"
done < <(guest_entries "${R_GUEST_CFG:-}")
test_plugin=$(plugin_name "$DLL" "$guid"); printf '%s' "$test_plugin" > "$S/testplugin.txt"
echo "$R_ON $WINHOST, $edition: test plugin ${test_plugin:-(name not read)}; exe $exe; toolkit $([ $notk = 1 ] && echo none || sha256sum "$tk" | cut -c1-16)"

pre_done=0; finished=0; start=0; result=""; post_rc=0; loader_prep=0
# On every exit: end the copy's game, put the copy back, check the real saves, delete the tasks, fetch the log and shots,
# put the Game Pass loader back.
undo() {
  local rc=$?
  trap '' INT TERM HUP PIPE; set +e; trap - EXIT   # a second signal must not cut the restore short
  rm -rf "$stage"
  local real_ok=1
  if [ $pre_done = 1 ]; then
    echo "--- putting the $R_ON back"
    LIMWAIT=900 wl_lim post > "$out/.post.txt" 2>&1; cat "$out/.post.txt"; post_rc=$WL_RC
    if [ "$post_rc" != 0 ] && ! grep -a -q 'post done' "$out/.post.txt"; then
      echo "post exit $post_rc before it finished; trying once more"; LIMWAIT=900 wl_lim post > "$out/.post2.txt" 2>&1; cat "$out/.post2.txt"; post_rc=$WL_RC
      cat "$out/.post2.txt" >> "$out/.post.txt"
    fi
    local t; t=$(mktemp -d); wl_get "out/$N" "$t" 2>&1 | tail -3
    if [ -d "$t/$N" ]; then cp -a "$t/$N/." "$out/" && echo "fetched the run's output into $out" && wl_drop_fetched "out/$N" "$out"; else echo "nothing to fetch"; fi
    if [ -n "${R_SHOTS:-}" ]; then
      mkdir -p "$out/shots"; wl_get out/runner-shots/. "$out/shots/" 2>/dev/null
      wl_psc "Remove-Item -Recurse -Force '$winroot\\out\\runner-shots' -ErrorAction SilentlyContinue" >/dev/null
      echo "screenshots: $(ls "$out/shots" 2>/dev/null | wc -l)"
    fi
    if [ "$edition" = steam ]; then grep -a -q 'real saves unchanged' "$out/.post.txt" && real_ok=0
    else grep -a -q 'locallow unchanged' "$out/.post.txt" && real_ok=0; fi
    cp "$out/.post.txt" "$out/post.txt"; rm -rf "$t" "$out/.post.txt" "$out/.post2.txt"
    [ "$post_rc" = 0 ] || { echo "!!! the restore on the $R_ON reported problems (see above)"; [[ $rc = 0 || $rc = 2 ]] && rc=1; }
    [ $real_ok = 0 ] || { echo "!!! the real saves were not confirmed unchanged: treat them as unverified"; [[ $rc = 0 || $rc = 2 ]] && rc=1; }
    if [ "$pcseat" = strict ]; then saves_after || { [[ $rc = 0 || $rc = 2 ]] && rc=1; }; fi
    echo "account check after the run: $(answer "$(pc_check seat)" seat)"
    if [ "$pcsteam" = offline ] && [ "$edition" = steam ]; then
      local s; s=$(answer "$(pc_check steam)" offline)
      [ "$s" = offline=1 ] || { echo "!!! Steam went online during the run, a cloud sync may follow ($s)"; [[ $rc = 0 || $rc = 2 ]] && rc=1; }
    fi
  fi
  if [ $loader_prep = 1 ]; then
    echo "--- putting the Game Pass copy's loader back"
    LIMWAIT=900 wl_lim loaderback; [ "$WL_RC" = 0 ] || { echo "!!! loaderback exit $WL_RC: the copy may be on another loader"; [[ $rc = 0 || $rc = 2 ]] && rc=1; }
  fi
  if [ $finished = 1 ]; then verdict "$out/LogOutput.log" || { [ $rc = 0 ] && rc=1; }; else [ $rc = 0 ] && rc=1; echo "the run didn't finish"; fi
  echo "RUNNER RESULT: $(case $rc in 0) echo PASS;; 2) echo REFUSED;; *) echo FAIL;; esac) (exit $rc)"
  exit $rc
}
refused() { finished=1; trap - EXIT; rm -rf "$stage"; echo "RUNNER RESULT: REFUSED"; exit 2; }
trap undo EXIT
on_signal() { trap '' INT TERM HUP; echo "interrupted"; exit 130; }
trap on_signal INT TERM HUP

# ---- the PC: reachable? ----
nc -z -w 5 "$WINHOST" 22 2>/dev/null || { (exec 3<>/dev/tcp/$WINHOST/22) 2>/dev/null; } || { echo "REFUSED: the $R_ON doesn't answer on $WINHOST:22"; refused; }
wl_push || { echo "REFUSED: couldn't push the scripts"; refused; }
seat_gate || refused
if [ "$pcseat" = strict ]; then saves_before || refused; fi
wl_stage "$S" || { echo "REFUSED: couldn't push the staged DLLs"; refused; }
echo "staged $tname"

# No signal from here until pre's answer is in: only then is it known whether the laptop has to be put back (a refused pre
# found another run's state, which is not ours to undo). run sends its TERM again every second, so none is lost.
trap '' INT TERM HUP
# ---- Game Pass: the loader for this run ----
if [ "$edition" = gp ] && [ -n "${R_GP_LOADER:-}" ]; then
  echo "--- loader"
  LIMWAIT=120 wl_lim loaderprep "$R_GP_LOADER"
  [ "$WL_RC" = 2 ] && { echo "loaderprep refused"; refused; }
  [ "$WL_RC" = 0 ] || { echo "loaderprep failed ($WL_RC)"; exit 1; }
  loader_prep=1
  if [ -n "${R_GP_DLLS:-}" ]; then
    LIMWAIT=120 wl_lim stagebak "$R_GP_LOADER"; [ "$WL_RC" = 0 ] || { echo "stagebak failed ($WL_RC)"; exit 1; }
    scp -q "${WSSH[@]}" "$R_GP_DLLS"/Il2CppInterop.*.dll "$WIN_SSH:$winfwd/gp/stage/$R_GP_LOADER/BepInEx/core/" || { echo "copying the Il2CppInterop DLLs failed"; exit 1; }
    wl_own "$winroot\\gp\\stage\\$R_GP_LOADER"
    wl_psc "Get-ChildItem '$winroot\\gp\\stage\\$R_GP_LOADER\\BepInEx\\core' -Filter 'Il2CppInterop.*.dll' | ForEach-Object { '  now {0} {1}' -f \$_.Name, \$_.VersionInfo.ProductVersion }"
  fi
  LIMWAIT=900 wl_lim loader "$R_GP_LOADER"; [ "$WL_RC" = 0 ] || { echo "the loader switch failed ($WL_RC)"; exit 1; }
fi

# ---- refuse / snapshot / deploy ----
echo "--- pre"
LIMWAIT=900 wl_lim pre "$N"
[ "$WL_RC" = 2 ] && { echo "pre refused"; [ $loader_prep = 1 ] && exit 2; refused; }
pre_done=1
[ "$WL_RC" = 0 ] || { echo "pre failed ($WL_RC)"; exit 1; }
trap on_signal INT TERM HUP

# ---- launch and watch ----
echo "--- launch"
seat_gate || exit 2   # the account or Steam changed since the first look: undo puts the PC back
LIMWAIT=120 wl_lim launch; [ "$WL_RC" = 0 ] || { echo "launch failed ($WL_RC)"; exit 1; }
# --gp-signin: the Xbox sign-in watcher (win/signin-watch.ps1) as the logged-in user; post ends it
if [ "$edition" = gp ] && [ "${R_GP_SIGNIN:-0}" = 1 ]; then
  LIMWAIT=60 wl_lim signin "${R_GP_SIGNIN_SECS:-900}" | tail -2; [ "$WL_RC" = 0 ] || echo "!!! the sign-in watcher didn't start ($WL_RC): the owner signs in by hand"
fi
start=$(date +%s); seat_lost=0; empties=0; ready_done=0; done_s=""; done_k=""; fail_seen=""; fail_shot=""; box_closed=""
while true; do
  sleep 3; el=$(( $(date +%s) - start ))
  st=$(WL_TIMEOUT=60 wl_ro status)
  if ! grep -q '^running=' <<<"$st"; then empties=$((empties+1)); [ $empties -ge 8 ] && { result="ABORTED: the $R_ON stopped answering"; break; }; continue; fi
  empties=0
  if [ "$pcseat" = strict ]; then   # two polls in a row without the ssh account alone at the screen end the run
    [ "$(grep -a -m1 '^running=' <<<"$st" | sed -n 's/.* seat=\([01]\).*/\1/p')" = 1 ] && seat_lost=0 || seat_lost=$((seat_lost+1))
    [ $seat_lost -ge 2 ] && { result="ABORTED: another account came to the screen"; break; }
  fi
  val() { sed -n "s/.* $1=\([A-Za-z0-9]*\).*/\1/p" <<<" $st" | head -1; }
  running=$(val running); saves=$(val saves); chain=$(val chain); loaded=$(val loaded); task=$(val task); ready=$(val ready); guard=$(val guard); invite=$(val invite)
  fail=$(sed -n 's/^fail=//p' <<<"$st" | head -1)
  if [ -n "$fail" ]; then
    if [ "${R_NO_RESULT:-0}" = 1 ] && expected_fail "$fail"; then
      [ -z "$fail_seen" ] && { fail_seen=$el; echo "expected fail line at ${el}s (an --expect matches it): ${fail:0:200}"; }
    else result="ABORTED: a plugin didn't load or the save redirect failed: ${fail:0:200}"; break; fi
  fi
  [ "${R_NO_RESULT:-0}" != 1 ] && grep -q '^result=' <<<"$st" && { result="RESULT after ${el}s"; break; }
  if [ $ready_done = 0 ] && [ "$ready" = 1 ]; then
    ready_done=1
    # the ready file: the time, then an EOS host's invite code; written whole, then moved in
    [ -n "${R_READY_FILE:-}" ] && { { date +%s; [ -n "$invite" ] && echo "invite code $invite"; } > "$R_READY_FILE.tmp"; mv "$R_READY_FILE.tmp" "$R_READY_FILE"; }
    echo "ready line at ${el}s${invite:+ (invite code $invite)}"; fi
  [ "$chain" = 1 ] && [ "$loaded" = 0 ] && { result="ABORTED: the test plugin ($test_plugin) didn't load: no 'Loading [$test_plugin ...]' by the end of the chainloader"; break; }
  [ $el -ge "$redirect_wait" ] && [ "$saves" != 1 ] && { result="ABORTED: no 'saves go to' line ${redirect_wait}s after launch (the toolkit didn't load?)"; break; }
  for s in ${R_SHOTS:-}; do if [ $el -ge "$s" ] && [[ " $done_s " != *" $s "* ]]; then done_s="$done_s $s"; LIMWAIT=60 wl_lim shot "$N-${el}s" | tail -1; fi; done
  # one poll after the shot of the message box: close it, and the game has 30 s to quit by itself
  if [ -n "$box_closed" ]; then
    [ "${running:-1}" = 0 ] && { result="the game quit $((el - box_closed))s after its message box closed"; break; }
    [ $el -ge $((box_closed + 30)) ] && { result="ABORTED: the game didn't quit within 30 s after its message box closed"; break; }
  elif [ -n "$fail_shot" ]; then LIMWAIT=60 wl_lim closebox | tail -1; box_closed=$el
  fi
  [ -n "$fail_seen" ] && [ -z "$fail_shot" ] && [ $el -ge $((fail_seen + 5)) ] && { fail_shot=1; LIMWAIT=60 wl_lim shot "$N-failbox-${el}s" | tail -1; }
  for kv in ${R_KEYS:-}; do s=${kv%%:*}; if [ $el -ge "$s" ] && [[ " $done_k " != *" $s "* ]]; then
    done_k="$done_k $s"
    if [ "$guard" = 1 ]; then echo "keys at ${el}s"; LIMWAIT=60 wl_lim keys "${kv#*:}" | tail -1
    else echo "keys at ${el}s skipped: no 'sign-in guard on' line in the log"; fi
  fi; done
  [ "$secs" -gt 0 ] && [ $el -ge "$secs" ] && { result="ran ${secs}s (probe run)"; break; }
  [ $el -ge "$TO" ] && { result="ABORTED: no RESULT line within ${TO}s"; break; }
  [ "${running:-0}" = 0 ] && [ $el -ge 60 ] && [ "$task" != Running ] && { result="the game closed without a RESULT line"; break; }
done
echo "$result"
case "$result" in RESULT*)   # the self-test quits by itself a few seconds after RESULT
  for i in $(seq 1 14); do st=$(WL_TIMEOUT=60 wl_ro status); grep -q '^running=0' <<<"$st" && break; sleep 2; done;; esac
echo "watched ${el}s"
case "$result" in ABORTED*) finished=1; exit 1;; esac
finished=1
exit 0
