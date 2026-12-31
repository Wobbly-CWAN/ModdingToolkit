#!/usr/bin/env bash
# Offline test of tools/selftest/run on the Windows PCs: the list in local.env (WIN_PCS), its refusals, each PC's own lock
# and settings, and lib/laptop.sh's account, Steam and save checks. No game and no PC: a copy of run and lib/ in a temp
# folder with a local.env of its own and stand-ins for every ssh helper; ssh, scp and nc are stubs, every lock file and
# the pause file are in the temp folder. The PowerShell side (win/) is not tested here; see test-pccheck.ps1.
# Usage: tools/selftest/test-pcs.sh   (VERBOSE=1 prints each run's output)
set -u
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
T=$(mktemp -d /tmp/selftest-pcs-test.XXXX) || exit 1
trap 'kill $(jobs -p) 2>/dev/null; rm -rf "$T"' EXIT
mkdir -p "$T/repo/tools/selftest" "$T/work" "$T/bin" "$T/answers"
cp -r "$here/run" "$here/lib" "$T/repo/tools/selftest/"
for c in ssh scp; do printf '#!/bin/sh\necho "%s $*" >> "%s/net.calls"\nexit 1\n' "$c" "$T" > "$T/bin/$c"; chmod +x "$T/bin/$c"; done
printf '#!/bin/sh\nexit 0\n' > "$T/bin/nc"; chmod +x "$T/bin/nc"
export PATH="$T/bin:$PATH"
for v in $(compgen -v | grep -E '^(WIN|R|CWAN)_'); do unset "$v"; done
unset LOCK WINHOST TK KIT PLUGINS CFG GUEST_CFG EXPECT REJECT TIMEOUT REDIRECT_WAIT OUT AUTO COPY SLOT
export CWAN_DESK_LOCK="$T/desk.lock" R_WIN_LOCK="$T/laptop.lock" PAUSE="$T/pause"
printf 'MZ test \x01\x00\x0bcwan.mytest\x07My Test\x031.0\x00\x00 x' > "$T/MyTest.dll"; echo tk > "$T/tk.dll"
# the save list of our account; <hash of its second file>
list() { printf 'A 1 own=1 files=2\nS 1 %064d SaveSlot_1\\a.sav\nS 1 %064d SaveSlot_1\\b.sav\nEND\n' 1 "$1"; }
list 2 > "$T/saves.default"
# the stand-in ssh helpers: every call is logged with the PC's settings; the checks answer from $T/answers/<what>[.<n>]
# (the n-th call of that check), else "all fine"
cat > "$T/repo/tools/selftest/lib/winssh.sh" <<'STUB'
log() { echo "$*" >> "$T_DIR/calls"; }
winroot=${R_WIN_ROOT:-'D:\cwan-test\go'}; winfwd=${winroot//\\//}; WSSH=()
log "env on=$R_ON host=$WINHOST ssh=$WIN_SSH alias=$WIN_KEY_ALIAS root=$winroot lock=$R_WIN_LOCK steam=$R_WIN_STEAM seat=$R_WIN_SEAT held=${CWAN_LOCKS_HELD:-} winheld=${CWAN_WIN_LOCK_HELD:-}"
wl_push() { log push; }; wl_stage() { log stage; }; wl_psc() { :; }; wl_own() { :; }; wl_drop_fetched() { :; }
wl_get() { mkdir -p "$2/${1#out/}"; echo "[selftest] RESULT PASS" > "$2/${1#out/}/LogOutput.log"; }
wl_check() {
  local n f
  echo x >> "$T_DIR/n.$1"; n=$(wc -l < "$T_DIR/n.$1"); log "check $1"
  f="$T_DIR/answers/$1.$n"; [ -f "$f" ] || f="$T_DIR/answers/$1"
  [ ! -f "$T_DIR/answers/before" ] || cat "$T_DIR/answers/before"
  [ -f "$T_DIR/answers/nobegin" ] || printf 'BEGIN\r\n'
  if [ -f "$f" ]; then cat "$f"; else case $1 in seat) printf 'seat=1\r\nlocked=0\r\nEND\r\n';; steam) printf 'offline=1 since=20260101100000\nEND\n';; saves) cat "$T_DIR/saves.default";; esac; fi
  [ ! -f "$T_DIR/answers/after" ] || cat "$T_DIR/answers/after"
}
wl_lim() {
  log "lim $1"; WL_RC=0
  [ "$1" != post ] || { if [ -n "${POST_LOST:-}" ]; then WL_RC=98; else echo "real saves unchanged"; echo "post done"; WL_RC=${POST_RC:-0}; fi; }
}
wl_ro() {
  log "$*"
  if [ -n "${STATUS_SEQ:-}" ]; then   # one line per poll, the last one repeating
    echo x >> "$T_DIR/n.status"; sed -n "$(wc -l < "$T_DIR/n.status")p;\$p" "$T_DIR/answers/$STATUS_SEQ" | head -1; return
  fi
  if [ -f "$T_DIR/answers/status-seat" ] || [ -n "${NO_RESULT_LINE:-}" ]; then
    echo "running=1 saves=1 chain=1 loaded=1 task=Running ready=0 seat=$(cat "$T_DIR/answers/status-seat" 2>/dev/null || echo 1)"
  else printf 'running=0 saves=1 chain=1 loaded=1 task=Ready ready=0 seat=1\nresult=[selftest] RESULT PASS\n'; fi
}
STUB
local_env() {   # local_env [more lines]: the fake local.env
  {
    echo "WORK=\"$T/work\""; echo "COPY=\"$T/copy\""
    echo 'TWOPC_HOST_IP=desk.invalid'
    echo 'WIN_HOST=laptop.invalid'; echo 'WIN_SSH=lapssh'; echo 'WIN_KEY_ALIAS=lapkey'
    echo 'WIN_PCS="tv"'
    echo 'WIN_TV_HOST=tv.invalid'; echo 'WIN_TV_SSH=tvssh'; echo 'WIN_TV_KEY_ALIAS=tvkey'
    echo "WIN_TV_LOCK=\"$T/tv.lock\""
    printf '%s\n' "$@"
  } > "$T/repo/local.env"
}
pass=0; fail=0
fresh() { rm -f "$T/calls" "$T"/n.* "$T"/answers/* "$T/net.calls"; rm -rf "$T/work/selftest-runs"; o=""; calls=""; why=""; }
# go [VAR=value ...] -- [run options]: sets o (output), rc and calls
go() {
  local -a envs=(); while [ "$1" != -- ]; do envs+=("$1"); shift; done; shift
  o=$(cd "$T" && timeout 60 env T_DIR="$T" "${envs[@]}" bash "$T/repo/tools/selftest/run" "$T/MyTest.dll" --tk "$T/tk.dll" "$@" 2>&1); rc=$?
  calls=$(cat "$T/calls" 2>/dev/null)
}
judge() {   # judge <name>: fails when $why was filled in
  [ ! -s "$T/net.calls" ] || why="$why ssh or scp was called;"
  if [ -z "$why" ]; then pass=$((pass+1)); echo "ok   $1"; else fail=$((fail+1)); echo "FAIL $1:$why"; sed 's/^/     | /' <<<"$o" | tail -25; sed 's/^/     c /' <<<"$calls" | tail -25; fi
  [ -z "${VERBOSE:-}" ] || sed 's/^/     | /' <<<"$o"
}
want_rc() { [ "$rc" = "$1" ] || why="$why exit $rc, wanted $1;"; }
has() { grep -q -- "$1" <<<"$o" || why="$why no '$1' in the output;"; }
called() { grep -q -- "$1" <<<"$calls" || why="$why no call '$1';"; }
not_called() { if grep -q -- "$1" <<<"$calls"; then why="$why '$1' was called;"; fi; }
count() { [ "$(grep -c -- "$1" <<<"$calls")" = "$2" ] || why="$why '$1' not $2 times;"; }
nothing_ran() { [ -z "$calls" ] || why="$why the backend ran;"; }
busy() { ! flock -n "$1" true; }
hold() { ( exec 6>>"$1"; flock 6; exec sleep 60 ) & holder=$!; until busy "$1"; do sleep 0.1; done; }
unhold() { kill $holder; wait $holder 2>/dev/null; }
local_env

# ---- the list and its settings ----
fresh; go -- --on tv; want_rc 0
called 'env on=tv host=tv.invalid ssh=tvssh alias=tvkey root=D:\\cwan-test\\go lock='"$T"'/tv.lock steam=offline seat=strict held= tv winheld=$'
order=$(grep -E '^(push|check [a-z]+|stage|lim [a-z]+)$' <<<"$calls" | tr '\n' ,)
[ "$order" = "push,check seat,check steam,check saves,stage,lim pre,check seat,check steam,lim launch,lim post,check saves,check seat,check steam," ] || why="$why order: $order;"
has 'RUNNER RESULT: PASS'; judge tv-pass
fresh; go -- --on laptop; want_rc 0
called 'env on=laptop host=laptop.invalid ssh=lapssh alias=lapkey root=D:\\cwan-test\\go lock='"$T"'/laptop.lock steam=any seat=report held= laptop winheld=1'
not_called '^check saves'; not_called '^check steam'; judge laptop-as-before
fresh; go -- --on tv --dry-run; want_rc 0; has 'run tv-steam-steamexe'; nothing_ran; judge tv-dry-run

usage_case() {   # usage_case <name> <text> <extra local.env line> -- [run options]
  local name=$1 text=$2 line=$3; shift 4
  fresh; local_env "$line"; go -- "$@"; want_rc 2; has "$text"; nothing_ran; judge "$name"; local_env
}
usage_case unknown-pc 'a PC named in WIN_PCS' '' -- --on attic
usage_case bad-name "isn't a PC name" 'WIN_PCS="tv T.V"' -- --on tv
usage_case reserved-name "isn't a PC name" 'WIN_PCS="tv desktop"' -- --on tv
usage_case no-host 'needs WIN_TV_HOST' 'WIN_TV_HOST=' -- --on tv
usage_case no-ssh 'needs WIN_TV_HOST' 'WIN_TV_SSH=' -- --on tv
usage_case no-alias 'needs WIN_TV_HOST' 'WIN_TV_KEY_ALIAS=' -- --on tv
usage_case bad-root 'its folder must be' "WIN_TV_ROOT='D:\\games'" -- --on tv
usage_case bad-laptop-root 'its folder must be' "WIN_ROOT='D:\\games'" -- --on laptop
usage_case bad-win-steam 'WIN_STEAM is any or offline' 'WIN_STEAM=online' -- --on laptop
usage_case same-host 'have the same host' 'WIN_TV_HOST=LAPTOP.invalid' -- --on tv
usage_case same-alias 'have the same alias' 'WIN_TV_KEY_ALIAS=lapkey' -- --on laptop
usage_case same-lock 'have the same lock' "WIN_TV_LOCK=$T/laptop.lock" -- --on tv
usage_case desk-lock 'have the same lock' "WIN_TV_LOCK=$T/desk.lock" -- --on tv
usage_case gp-on-tv 'Game Pass runs only on the laptop' '' -- --on tv --edition gp
usage_case both-on-tv 'Game Pass runs only on the laptop' '' -- --on tv --edition both
usage_case shots-desktop 'laptop options' '' -- --shots 30
usage_case partner-on-tv 'no two-machine runs' '' -- --on tv --partner desktop
usage_case partner-tv 'partner is desktop or laptop' '' -- --partner tv
fresh; go WINHOST=elsewhere.invalid -- --on tv; want_rc 2; has "WINHOST is the laptop's"; nothing_ran; judge foreign-winhost
fresh; go WINHOST=tv.invalid -- --on tv; want_rc 0; called 'env on=tv host=tv.invalid'; judge winhost-is-the-pc
fresh; go WINHOST=other.invalid -- --on laptop; want_rc 0; called 'env on=laptop host=other.invalid'; judge winhost-moves-the-laptop
# a row's settings come from local.env only, and nothing makes another PC lenient
fresh; go R_WIN_SEAT=report R_WIN_STEAM=any R_WIN_ROOT=x WIN_STEAM=any -- --on tv; want_rc 0
called 'root=D:\\cwan-test\\go lock='"$T"'/tv.lock steam=offline seat=strict'; judge settings-from-the-row
# the backend alone, handed half a row: refused, not the laptop's lock or folder
fresh
o=$(T_DIR="$T" R_ON=tv R_EDITION=steam R_OUT="$T/work/x" R_GUID=cwan.mytest R_TEST="$T/MyTest.dll" R_NAME=n R_WINHOST=tv.invalid R_TK="$T/tk.dll" bash "$T/repo/tools/selftest/lib/laptop.sh" 2>&1); rc=$?; calls=$(cat "$T/calls" 2>/dev/null)
want_rc 2; has 'incomplete settings'; nothing_ran; judge half-a-row

# ---- locks ----
fresh; hold "$T/laptop.lock"; go -- --on tv; want_rc 0; unhold; judge tv-while-laptop-busy
fresh; hold "$T/tv.lock"; go -- --on laptop; want_rc 0; unhold; judge laptop-while-tv-busy
fresh; hold "$T/tv.lock"; go CWAN_WIN_LOCK_HELD=1 -- --on tv; want_rc 2; has "not waiting with another PC's lock held"; nothing_ran; unhold; judge win-lock-held-is-not-tv
fresh; hold "$T/tv.lock"; go CWAN_LOCKS_HELD=laptop -- --on tv; want_rc 2; has 'another run holds the tv lock'; nothing_ran; unhold; judge held-other-one-try
fresh; hold "$T/tv.lock"; go LOCK="$T/inner.lock" -- --on tv; want_rc 2; has 'another run holds the tv lock'; unhold; judge held-desktop-one-try
fresh; go CWAN_LOCKS_HELD=laptop -- --on tv; want_rc 0; called 'held=laptop tv winheld=$'; busy "$T/tv.lock" && why="$why tv's lock is still held;"; judge held-other-free
fresh; hold "$T/tv.lock"; go CWAN_LOCKS_HELD=tv -- --on tv; want_rc 0; unhold; judge locks-held-skips-tv
fresh; hold "$T/laptop.lock"; go CWAN_LOCKS_HELD=laptop -- --on laptop; want_rc 0; unhold; judge locks-held-skips-laptop
fresh; flock -o "$T/tv.lock" sleep 3 & until busy "$T/tv.lock"; do sleep 0.1; done; go -- --on tv; want_rc 0; has 'waiting for the tv lock'; wait; judge tv-waits
fresh; go CWAN_LOCKS_HELD=desktop -- --on tv; want_rc 2; has 'also passes LOCK'; judge desktop-held-without-lock
fresh; go CWAN_LOCKS_HELD=desktop LOCK="$T/desk.lock" -- --on tv; want_rc 2; has 'also passes LOCK'; judge desktop-held-shared-lock

# ---- the checks on a strict PC ----
refused_case() {   # refused_case <name> <check> <answer (printf)> <text>
  fresh; printf "$3" > "$T/answers/$2"; go -- --on tv; want_rc 2; has "$4"; has 'RUNNER RESULT: REFUSED'
  not_called '^stage'; not_called '^lim'; judge "$1"
}
for w in nobody unsure other-account second-account steam-owner; do refused_case "seat-$w" seat "seat=0 why=$w\nlocked=0\nEND\n" "why=$w"; done
refused_case seat-no-end seat 'seat=1\n' 'why=no-answer'
refused_case seat-nothing seat '' 'why=no-answer'
refused_case seat-twice seat 'seat=1\nseat=0 why=unsure\nEND\n' 'account check'
refused_case seat-error seat 'error\n' 'why=no-answer'
refused_case steam-online steam 'offline=0 why=online\nEND\n' "isn't certainly offline"
refused_case steam-no-end steam 'offline=1\n' "isn't certainly offline"
refused_case steam-nothing steam '' "isn't certainly offline"
h=$(printf '%064d' 7); one="A 1 own=1 files=1\nS 1 $h a.sav\n"
refused_case saves-unreadable saves "A 1 own=1 files=2\nS 1 $h a.sav\nS 1 UNREADABLE b.sav\nEND\n" 'a save file is unreadable'
refused_case saves-short saves "A 1 own=1 files=2\nS 1 $h b.sav\nEND\n" 'the list is incomplete'
refused_case saves-no-end saves "$one" 'no END line'
refused_case saves-error saves 'error\n' 'saves on the tv'
# the laptop only reports the account check; Steam is looked at only when its row says offline
fresh; printf 'seat=0 why=second-account\nEND\n' > "$T/answers/seat"; printf 'offline=0 why=online\nEND\n' > "$T/answers/steam"; go -- --on laptop; want_rc 0; has 'only reported'; called '^lim launch'; judge laptop-reports
fresh; : > "$T/answers/seat"; go -- --on laptop; want_rc 0; called '^lim launch'; judge laptop-no-answer-goes-on
fresh; local_env WIN_STEAM=offline; printf 'offline=0 why=online\nEND\n' > "$T/answers/steam"; go -- --on laptop; want_rc 2; not_called '^stage'; judge laptop-offline-row; local_env

# ---- changes during the run ----
fresh; printf 'seat=0 why=other-account\nEND\n' > "$T/answers/seat.2"; go -- --on tv; want_rc 2; not_called '^lim launch'; called '^lim post'; has 'RUNNER RESULT: REFUSED'; judge seat-lost-before-launch
fresh; printf 'offline=0 why=online\nEND\n' > "$T/answers/steam.2"; go -- --on tv; want_rc 2; not_called '^lim launch'; called '^lim post'; judge steam-online-before-launch
fresh; printf 'seat=0 why=other-account\nEND\n' > "$T/answers/seat.2"; go POST_RC=1 -- --on tv; want_rc 1; judge refused-at-launch-bad-restore
fresh; echo 0 > "$T/answers/status-seat"; go -- --on tv; want_rc 1; has 'another account came to the screen'; called '^lim post'; count '^status' 2; judge seat-lost-during-run
fresh; echo 0 > "$T/answers/status-seat"; go -- --on laptop --no-result --secs 7; want_rc 0; has 'ran 7s'; judge laptop-run-goes-on
fresh; list 9 > "$T/answers/saves.2"; go -- --on tv; want_rc 1; has "OUR ACCOUNT'S SAVES ON THE tv CHANGED"; has 'SaveSlot_1.b.sav'; has 'RUNNER RESULT: FAIL'; judge saves-changed
fresh; printf 'error\n' > "$T/answers/saves.2"; printf 'error\n' > "$T/answers/saves.3"; go -- --on tv; want_rc 1; has 'not confirmed unchanged'; judge saves-no-list-after
fresh; printf 'offline=0 why=online\nEND\n' > "$T/answers/steam.3"; go -- --on tv; want_rc 1; has 'Steam went online during the run'; judge steam-online-after
fresh; : > "$T/answers/steam.3"; go -- --on tv; want_rc 1; has 'Steam went online during the run'; judge steam-unknown-after
fresh; printf 'seat=0 why=nobody\nEND\n' > "$T/answers/seat.3"; go -- --on tv; want_rc 0; has 'after the run: seat=0 why=nobody'; judge seat-after-is-evidence

# ---- paused with a lock held ----
paused_case() {   # paused_case <name> <VAR=value>: refused at once, no call
  fresh; : > "$T/pause"; local t0=$SECONDS; go "$2" -- --on tv; rm -f "$T/pause"
  want_rc 2; has 'not waiting with a lock held'; nothing_ran; [ $((SECONDS - t0)) -le 2 ] || why="$why it waited;"; judge "$1"
}
paused_case paused-locks-held CWAN_LOCKS_HELD=tv
paused_case paused-thinkpad-held R_TP_LOCK="$T/tp.lock"
paused_case paused-shared-desk-lock LOCK="$T/desk.lock"

# ---- the status poll ----
fresh; go -- --on tv; want_rc 0; called '^status -Seat$'; not_called '^status$'; judge strict-asks-for-the-seat
fresh; go -- --on laptop; want_rc 0; called '^status$'; not_called 'Seat'; judge laptop-status-as-before
busy_line='running=1 saves=1 chain=1 loaded=1 task=Running ready=0'
for s in '' ' seat=na'; do
  fresh; echo "$busy_line$s" > "$T/answers/lines"; go STATUS_SEQ=lines -- --on tv; want_rc 1; has 'another account came to the screen'; called '^lim post'; judge "status-without-seat${s// /-}"
done
# no answer in the middle of a strict run
fresh; printf '%s seat=1\nTIMED OUT\n' "$busy_line" > "$T/answers/lines"; go STATUS_SEQ=lines -- --on tv; want_rc 1; has 'the tv stopped answering'; called '^lim post'; called '^check saves'; judge no-answer-mid-run
fresh; go POST_LOST=1 -- --on tv; want_rc 1; count '^lim post' 2; has 'tmp.state.json makes the next run refuse: run post when it answers'; judge post-lost-says-what-to-do
fresh; go -- --on tv; want_rc 0; grep -q 'run post when it answers' <<<"$o" && why="$why advice on a good run;"; judge no-advice-after-post

# ---- no toolkit ----
fresh; go -- --on tv --tk none; want_rc 2; has '--tk none is refused on the tv'; not_called '^push'; not_called '^check'; not_called '^stage'; not_called '^lim'; judge tv-without-toolkit
fresh; go -- --on laptop --tk none; want_rc 0; called '^lim launch'; judge laptop-without-toolkit

# ---- Steam restarted or just started ----
later='offline=1 since=20260101100500\nEND\n'
fresh; printf "$later" > "$T/answers/steam.2"; go -- --on tv; want_rc 2; has 'Steam was restarted during the run'; not_called '^lim launch'; called '^lim post'; judge steam-restarted-before-launch
fresh; printf "$later" > "$T/answers/steam.3"; go -- --on tv; want_rc 1; has 'Steam was restarted during the run'; called '^lim launch'; judge steam-restarted-during-run
refused_case steam-no-since steam 'offline=1\nEND\n' "isn't certainly offline"
refused_case steam-bad-since steam 'offline=1 since=2026\nEND\n' "isn't certainly offline"
refused_case steam-just-started steam 'offline=0 why=just-started\nEND\n' 'why=just-started'
fresh; printf 'offline=1\nEND\n' > "$T/answers/steam.3"; go -- --on tv; want_rc 1; judge steam-no-since-after

# ---- lines around an answer ----
fresh; printf 'WARNING: connection is not using a post-quantum key exchange\r\n' > "$T/answers/before"; printf '#< progress\r\n' > "$T/answers/after"; go -- --on tv; want_rc 0; has 'RUNNER RESULT: PASS'; judge lines-around-the-answer
fresh; : > "$T/answers/nobegin"; go -- --on tv; want_rc 2; has 'why=no-answer'; not_called '^stage'; judge no-begin
fresh; printf 'error\n' > "$T/answers/saves.2"; go -- --on tv; want_rc 0; has 'reading it once more'; has "our account's saves on the tv unchanged"; count '^check saves' 3; judge saves-read-twice
fresh; printf 'error\n' > "$T/answers/saves.2"; list 9 > "$T/answers/saves.3"; go -- --on tv; want_rc 1; has "OUR ACCOUNT'S SAVES ON THE tv CHANGED"; has 'b.sav'; judge saves-second-read-changed

# ---- only our own account's saves: any other list refuses before anything is staged ----
saves_case() {   # saves_case <name> <text> <printf format of the list>
  fresh; printf "$3" 1 2 > "$T/answers/saves"; go -- --on tv; want_rc 2; has "$2"; not_called '^stage'; not_called '^lim'; judge "$1"
}
saves_case second-account-line 'more than one account is listed' 'A 1 own=1 files=1\nS 1 %064d a.sav\nA 2 own=0 files=0\nEND\n'
saves_case account-not-ours 'the listed account is not ours' 'A 1 own=0 files=2\nS 1 %064d a.sav\nS 1 %064d b.sav\nEND\n'
saves_case no-account-line 'no list of our account' 'END\n'
saves_case files-without-account 'no list of our account' 'S 1 %064d a.sav\nS 1 %064d b.sav\nEND\n'

# ---- static: pc-check.ps1 reads our own ProfileList key only and never lists profiles ----
fresh; f="$here/win/pc-check.ps1"; code=$(grep -v '^[[:space:]]*#' "$f")
grep 'ProfileList' <<<"$code" | grep -qvF 'ProfileList\$me"' && why="$why ProfileList is used without our own SID;"
[ "$(grep -c 'ProfileList\\$me"' <<<"$code")" = 1 ] || why="$why our own ProfileList key isn't read exactly once;"
grep -qiE 'c:[\\/]+users|SystemDrive|Win32_UserProfile|Get-LocalUser|HKEY_USERS|HKU:' <<<"$code" && why="$why it can reach other profiles;"
judge pc-check-own-profile-only

# ---- test-laptop.sh's checks (lib/common.sh run_checks, with a stand-in wl_check; test-laptop.sh itself is not run) ----
checks() {   # checks <strict|report>: o = its output and the counts
  o=$(T_DIR="$T" bash -c '. "$1"; wl_check() { echo BEGIN; cat "$T_DIR/answers/$1" 2>/dev/null || case $1 in seat) printf "seat=1\nEND\n";; steam) printf "offline=1 since=20260101100000\nEND\n";; saves) cat "$T_DIR/saves.default";; esac; }
    pass=0; fail=0; run_checks $2 tv; echo "counts $pass $fail"' _ "$here/lib/common.sh" "$1" 2>&1); rc=$?; calls=""
}
fresh; checks strict; want_rc 0; has 'counts 3 0'; has "our account's saves on the tv: 2 files"; judge run-checks-strict
fresh; printf 'seat=0 why=unsure\nEND\n' > "$T/answers/seat"; printf 'offline=1\nEND\n' > "$T/answers/steam"; printf 'END\n' > "$T/answers/saves"; checks strict; has 'counts 0 3'; has 'no list of our account'; judge run-checks-strict-fail
fresh; printf 'seat=0 why=unsure\nEND\n' > "$T/answers/seat"; checks report; has 'counts 0 0'; has 'why=unsure'; has "whole, our account's saves on the tv: 2 files"; judge run-checks-report

# ---- win/ and the helpers' folder ----
fresh
grep -q 'D:\\cwan-test' "$here/win/lim-run.cmd" && why="$why lim-run.cmd names a fixed folder;"
[ "$(grep -c $'\r$' "$here/win/lim-run.cmd")" = "$(wc -l < "$here/win/lim-run.cmd")" ] || why="$why lim-run.cmd lost its CRLF endings;"
printf '%s\n' 'R_WIN_ROOT="E:\cwan-test\go" WINHOST=x.invalid WIN_SSH=s R_WIN_SEAT=strict edition=steam' > "$T/w.sh"
o=$(bash -c '. "$1"; . "$2" || exit 9; wl_psc() { echo "PSC $1"; }; wl_ro status; wl_check seat; echo "SSH ${WSSH[*]}"; echo "FWD $winfwd"' _ "$T/w.sh" "$here/lib/winssh.sh" 2>&1); rc=$?
want_rc 0; has "PSC & 'E:\\\\cwan-test\\\\go\\\\scripts\\\\cwan-run.ps1' status -Edition steam"; has "PSC & 'E:\\\\cwan-test\\\\go\\\\scripts\\\\pc-check.ps1' seat -PcEdition steam"; has 'StrictHostKeyChecking=yes'; has 'FWD E:/cwan-test/go'
bash -c 'WINHOST=x.invalid WIN_SSH=s R_WIN_ROOT="D:\games" edition=steam; . "$1"' _ "$here/lib/winssh.sh" >/dev/null 2>&1 && why="$why a bad folder was accepted;"
judge win-folder
echo "-- $pass passed, $fail failed"
[ $fail = 0 ]
