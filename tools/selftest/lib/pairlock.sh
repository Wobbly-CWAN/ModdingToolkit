# Both PC locks for a two-machine run, taken before anything starts (run --partner and twopc.sh source this). A run that
# took the second PC's lock only after the first PC's game was up wasted the run whenever the second PC was busy.
# It covers the desktop and the Omen laptop only. A run that adds the ThinkPad
# (/tmp/wobbly-life-selftest-thinkpad.lock) or the TV PC must take every lock before starting anything, and never wait
# for one while holding another. The ThinkPad probably shares the Steam account: an online Steam run there can log the
# desktop's host out, and no lock covers that.
. "$(dirname "${BASH_SOURCE[0]}")/common.sh"   # lock_wait
#
# pair_lock <wait seconds> <inner lock file>
#   Desktop lock on fd 7, laptop lock on fd 8. Then exports CWAN_WIN_LOCK_HELD=1 (the laptop runner takes no lock) and
#   LOCK=<inner lock file> (the desktop runner takes that and not the shared one its parent holds). Returns 1 after a
#   REFUSED line, holding nothing.
#   Lock order: it never waits for one lock while holding the other. It waits for the laptop and tries the desktop; when
#   that is busy it lets go, waits for the desktop and tries the laptop.
#   A caller that already holds a lock says so: CWAN_WIN_LOCK_HELD=1 for the laptop, LOCK=<its own inner lock file, not
#   the shared one> for the desktop. It holds both: nothing is taken here. It holds one: the other is tried once and
#   refused when busy, even with a wait, since waiting would mean holding one.
#   Test overrides: CWAN_DESK_LOCK, R_WIN_LOCK.
# pair_child <desktop|laptop> <command...>
#   Only inside ( ... ). The subshell keeps its own PC's lock until the runner has ended, its cleanup included, also
#   after a TERM to the whole process group. The desktop runner gets neither fd, so the game can't inherit one; the
#   laptop runner keeps fd 8 (ssh closes extra fds). Don't call the runner with exec, and keep the lines after it: bash
#   would replace the subshell and drop the lock.
# Release: nothing unlocks by hand. A lock goes when the last process holding it ends. If the parent is killed, each
# PC's lock stays until that PC's runner has finished (twopc.sh's own `sleep 5` can hold both for up to 5 s more).
# Stopping run with TERM, INT or HUP also stops its runners (stop_run there); stopping twopc.sh alone doesn't.
# Never `flock -u` once a child has started: it would unlock for all of them.
# A caller that holds the locks itself keeps them only as long as its own shell lives; the group-TERM rule above is for
# locks taken here.
pair_lock() {
  local wait=$1 inner=$2 end left busy=""
  local desk=${CWAN_DESK_LOCK:-/tmp/wobbly-life-selftest.lock} win=${R_WIN_LOCK:-/tmp/wobbly-life-selftest-win.lock}
  local need_desk=1 need_win=1
  [ -n "${CWAN_WIN_LOCK_HELD:-}" ] && need_win=0
  [ -n "${LOCK:-}" ] && [ "$LOCK" != "$desk" ] && need_desk=0
  if [ $need_desk = 1 ]; then exec 7>>"$desk"; fi
  if [ $need_win = 1 ]; then exec 8>>"$win"; fi
  if [ $need_desk = 0 ] && [ $need_win = 0 ]; then :
  elif [ $need_desk = 0 ]; then flock -n 8 || busy="laptop ($win)"
  elif [ $need_win = 0 ]; then flock -n 7 || busy="desktop ($desk)"
  else
    end=$((SECONDS + wait))
    while :; do
      left=$((end - SECONDS)); [ $left -gt 0 ] || left=0
      lock_wait $left 8 || { busy="laptop ($win)"; break; }
      flock -n 7 && break
      flock -u 8
      left=$((end - SECONDS)); [ $left -gt 0 ] || left=0
      lock_wait $left 7 || { busy="desktop ($desk)"; break; }
      flock -n 8 && break
      flock -u 7
    done
  fi
  if [ -n "$busy" ]; then exec 7>&- 8>&-; echo "REFUSED: another run holds the $busy; nothing was started"; return 1; fi
  if [ $need_desk = 1 ]; then export LOCK=$inner; fi
  export CWAN_WIN_LOCK_HELD=1
}
pair_child() {
  local which=$1; shift
  if [ "$which" = desktop ]; then exec 8>&-; else exec 7>&-; fi
  trap : INT TERM HUP      # not '': ignored signals are inherited, and the runner couldn't trap them
  if [ "$which" = desktop ]; then "$@" 7>&- 8>&-; else "$@" 7>&-; fi   # the laptop runner keeps fd 8
  local rc=$?
  return $rc
}
