# Shared by tools/selftest/run and its backends (desktop.sh, laptop.sh). Source it.

# lock_wait <seconds> <fd>: flock -w on an fd this shell holds open; its status. Use it for every wait: a TERM, INT or HUP
# to the script alone would end a shell waiting on a foreground flock (INT: be ignored until the wait ends) and leave
# the flock behind, still in line. Here the signal ends the flock first and then acts on the shell as it would have, the
# caller's own trap included. Only the wait is covered: a lock already held stays held as before. SIGKILL can't be
# trapped: the flock then stays in line until it gets the lock (let go at once) or times out.
lock_wait() {
  local old pid="" sig="" rc s
  old=$(trap -p INT TERM HUP)
  for s in INT TERM HUP; do trap "sig=$s; [ -z \"\$pid\" ] || kill \"\$pid\" 2>/dev/null" $s; done
  flock -w "$1" "$2" & pid=$!
  [ -z "$sig" ] || kill "$pid" 2>/dev/null   # a signal before pid was set
  wait "$pid"; rc=$?
  [ -z "$sig" ] || wait "$pid" 2>/dev/null   # the signal cut the first wait short
  trap - INT TERM HUP; eval "$old"
  [ -z "$sig" ] || { kill -s "$sig" "$BASHPID"; return 1; }
  return $rc
}

# held <desktop|laptop|thinkpad|name>: this run's caller says it holds that PC's lock: the name is a word of
# CWAN_LOCKS_HELD, or the older sign of it is there (the laptop: CWAN_WIN_LOCK_HELD; the desktop: LOCK naming another
# file than the shared lock; the ThinkPad: R_TP_LOCK).
held() {
  local list=" ${CWAN_LOCKS_HELD:-} "
  list=${list//[$'\n\t']/ }
  [[ "$list" == *" $1 "* ]] && return 0
  case $1 in
    laptop) [ -n "${CWAN_WIN_LOCK_HELD:-}" ];;
    desktop) [ -n "${LOCK:-}" ] && [ "$LOCK" != "${CWAN_DESK_LOCK:-/tmp/wobbly-life-selftest.lock}" ];;
    thinkpad) [ -n "${R_TP_LOCK:-}" ];;
    *) return 1;;
  esac
}
# any_held: the caller holds some PC's lock
any_held() { local list=${CWAN_LOCKS_HELD:-}; [ -n "${list//[[:space:]]/}" ] || held laptop || held desktop || held thinkpad; }

# ---- a Windows PC's read-only checks (win/pc-check.ps1 through wl_check, lib/winssh.sh). No whole answer means no. ----
# pc_check <seat|steam|saves> [time limit]: the lines after BEGIN up to END; what ssh or PowerShell print around them is cut
pc_check() { WL_TIMEOUT=${2:-120} wl_check "$1" | tr -d '\r' | sed -n '/^BEGIN$/,/^END$/p' | sed '1d' | grep -a -v '^[[:space:]]*$'; }
# answer <text> <key>: the answer's "<key>=..." line(s), or "<key>=0 why=no-answer" when the END line is missing
answer() { if [ "$(tail -n1 <<<"$1")" = END ]; then grep -a "^$2=" <<<"$1" || echo "$2=0 why=no-answer"; else echo "$2=0 why=no-answer"; fi; }
# offline_answer <answer>: Steam is offline, with the start time of the steam.exe that was looked at
offline_answer() { [[ "$1" =~ ^offline=1\ since=[0-9]{14}$ ]]; }
# saves_problem <list>: prints what is wrong with it, nothing when it is whole and as local.env (R_WIN_PROFILES) expects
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
# run_checks <strict|report>: the three checks a run makes, for test-laptop.sh. strict: prints ok or FAIL for each and
# counts it in pass and fail; report: only prints the answers.
run_checks() {
  local mode=$1 s f why
  _judged() { if [ "$mode" != strict ]; then echo "     $1: $3"; elif [ "$2" = 1 ]; then pass=$((pass+1)); echo "ok   $1: $3"; else fail=$((fail+1)); echo "FAIL $1: $3"; fi; }
  s=$(answer "$(pc_check seat)" seat); _judged "account check" "$([ "$s" = seat=1 ] && echo 1)" "$s"
  s=$(answer "$(pc_check steam)" offline); _judged "Steam check" "$(offline_answer "$s" && echo 1)" "$s"
  f=$(mktemp); pc_check saves 600 > "$f"
  if [ "$mode" = strict ]; then
    why=$(saves_problem "$f") || why="the list couldn't be read"
    _judged "save list" "$([ -z "$why" ] && echo 1)" "${why:-$(grep -c '^A ' "$f") accounts, $(grep -c '^S ' "$f") files}"
  else
    _judged "save list" "" "$([ "$(tail -n1 "$f")" = END ] && echo whole || echo 'NOT whole'), $(grep -c '^S ' "$f") files, accounts: $(grep -a '^A ' "$f" | tr '\n' ';')"
  fi
  rm -f "$f"; unset -f _judged
}

# split_list <text>: one item per line from a list given with newlines or ';' (EXPECT, REJECT, PLUGINS).
split_list() { printf '%s\n' "$1" | tr ';' '\n' | sed '/^$/d'; }

# guest_entries <text>: GUEST_CFG entries ('<guid>|<lines>') one per line; entries are separated by newlines or ';;'.
guest_entries() { printf '%s\n' "$1" | sed 's/;;/\n/g' | sed '/^$/d'; }

# plugin_name <dll> <guid>: the test's BepInPlugin name (BepInEx logs "Loading [<name> <version>]"); empty if unread.
plugin_name() { python3 -I "$(dirname "${BASH_SOURCE[0]}")/plugininfo.py" "$1" "$2" 2>/dev/null; }

# flagged <dll>: the DLL carries IgnoresAccessChecksTo (a WobblyLifeDir or publicized build). Such a toolkit hid
# private-access crashes that the released build (without the attribute) hit, so runs refuse it (today's behaviour,
# kept until the SDK puts the attribute in every build and the guard becomes "the tested DLL is the release build").
flagged() { grep -a -q IgnoresAccessChecksTo "$1" 2>/dev/null; }

# verdict <log>: prints the self-test's counts and failures and the checks below; returns 1 unless the run passed.
#   R_RESULT_TAG    the tag before RESULT (selftest: "[selftest] RESULT PASS")
#   R_NO_RESULT=1   a probe without a RESULT line: only EXPECT and REJECT decide
#   R_EXPECT, R_REJECT  regexes, newline or ';' separated
verdict() {
  local log=$1 vrc=0 tag=${R_RESULT_TAG:-selftest} p
  if [ ! -f "$log" ]; then echo "FAILED: no log from this run"; return 1; fi
  grep -a -oE "\[$tag\] (PASS|FAIL|SKIP)" "$log" | sort | uniq -c
  grep -a -E "\[$tag\] (FAIL|RESULT)" "$log" | cut -c1-400 | head -40
  if [ "${R_NO_RESULT:-0}" != 1 ]; then
    grep -a -q "\[$tag\] RESULT PASS" "$log" || { echo "FAILED: no RESULT PASS line"; vrc=1; }
  fi
  while IFS= read -r p; do
    grep -a -qE -- "$p" "$log" && echo "expected, found: $p" || { echo "FAILED: expected in the log: $p"; vrc=1; }
  done < <(split_list "${R_EXPECT:-}")
  while IFS= read -r p; do
    if grep -a -qE -- "$p" "$log"; then echo "FAILED: in the log: $(grep -a -E -- "$p" "$log" | head -1 | cut -c1-300)"; vrc=1; fi
  done < <(split_list "${R_REJECT:-}")
  # Information only (the Cheats runner printed it): load and access exceptions anywhere in the log.
  echo "load/access exceptions in the log: $(grep -a -cE 'MissingMethodException|TypeLoadException|MissingFieldException|MethodAccessException|FieldAccessException' "$log")"
  return $vrc
}

# write_cfg <file>: the test's cfg for this run. R_SECTION (SelfTest), R_AUTO (true), R_SLOT (5), R_ONLY, R_CFG (printf %b).
write_cfg() {
  local only=""
  [ -n "${R_ONLY:-}" ] && only="Only = ${R_ONLY}\n"
  printf '[%s]\nAuto = %s\nQuitWhenDone = %s\nSaveSlot = %s\n%b%b\n' "${R_SECTION:-SelfTest}" "${R_AUTO:-true}" "${R_AUTO:-true}" \
    "${R_SLOT:-5}" "$only" "${R_CFG:-}" > "$1"
}

# old_snapshots <folder> <kind> <copy name> <keep> [current]: the paths of this copy's snapshots of one kind that fall
# outside the newest <keep>, one per line. Only regular files (no links) named exactly <kind>-<copy name>.bak-<8 digits>-
# <6 digits>.tar.gz, the name compared literally (copy names hold dots and spaces and are prefixes of each other). Newest
# means the timestamp in the name, not the mtime. <current> (a path) is never listed. Prints nothing for a missing folder
# or a <keep> that isn't a positive number.
# real-steam-saves.bak-* are the owner's own saves and are NEVER pruned: that kind is refused here.
old_snapshots() {
  local LC_ALL=C dir=$1 kind=$2 copy=$3 keep=$4 current=${5:-} f prefix i
  local -a found=()
  [ -d "$dir" ] && [[ "$keep" =~ ^[1-9][0-9]*$ ]] && [ -n "$kind" ] && [ -n "$copy" ] || return 0
  case "$kind" in real-steam*) return 0;; esac
  prefix="$kind-$copy.bak-"
  for f in "$dir/$prefix"*; do   # the glob sorts by name, so oldest first
    [ -f "$f" ] && [ ! -L "$f" ] && [[ "${f#"$dir/$prefix"}" =~ ^[0-9]{8}-[0-9]{6}\.tar\.gz$ ]] && found+=("$f")
  done
  for ((i = 0; i < ${#found[@]} - keep; i++)); do
    [ "${found[i]}" = "$current" ] || printf '%s\n' "${found[i]}"
  done
}

# prune_snapshots <folder> <kind> <copy name> <keep> [current]: deletes what old_snapshots lists; prints how many went.
prune_snapshots() {
  local f n=0
  while IFS= read -r f; do
    [ -n "$f" ] && rm -f -- "$f" && n=$((n + 1))
  done < <(old_snapshots "$@")
  echo "$n"
}
