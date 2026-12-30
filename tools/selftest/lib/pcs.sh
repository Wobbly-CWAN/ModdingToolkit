# The Windows PCs tools/selftest/run knows. Source it after local.env. The laptop keeps its old variables; every other
# Windows PC is a row of local.env: its name in WIN_PCS and its settings in WIN_<NAME>_*.
#
# is_win <name>      the laptop, or a word of WIN_PCS
# pc_row <name>      sets pc_host pc_ssh pc_alias pc_root pc_lock pc_addr pc_steam pc_seat pc_profiles pc_gp. Another PC
#                    than the laptop is always pc_steam=offline, pc_seat=strict, pc_gp=0: no setting weakens that.
# pcs_check <pc>...  the settings are whole and unambiguous for a run on these Windows PCs; says why when not, returns 1

win_names() { local -a n=(); read -r -d '' -a n <<< "${WIN_PCS:-}"; [ ${#n[@]} = 0 ] || printf '%s\n' "${n[@]}"; }
is_win() {
  case "$1" in laptop) return 0;; desktop|thinkpad|"") return 1;; esac
  win_names | grep -qxF -- "$1"
}
pc_row() {
  local u v
  if [ "$1" = laptop ]; then
    pc_host=${WINHOST:-${WIN_HOST:-}}; pc_ssh=${WIN_SSH:-}; pc_alias=${WIN_KEY_ALIAS:-}
    pc_root=${WIN_ROOT:-'D:\cwan-test\go'}; pc_lock=${R_WIN_LOCK:-/tmp/wobbly-life-selftest-win.lock}
    pc_addr=${WIN_ADDR:-$pc_host}; pc_steam=${WIN_STEAM:-any}; pc_seat=report; pc_profiles=""; pc_gp=1
    return
  fi
  u=${1^^}
  v=WIN_${u}_HOST; pc_host=${!v:-}
  v=WIN_${u}_SSH; pc_ssh=${!v:-}
  v=WIN_${u}_KEY_ALIAS; pc_alias=${!v:-}
  v=WIN_${u}_ROOT; pc_root=${!v:-'D:\cwan-test\go'}
  v=WIN_${u}_LOCK; pc_lock=${!v:-/tmp/wobbly-life-selftest-$1.lock}
  v=WIN_${u}_ADDR; pc_addr=${!v:-$pc_host}
  v=WIN_${u}_PROFILES; pc_profiles=${!v:-}
  pc_steam=offline; pc_seat=strict; pc_gp=0
}
pcs_no() { echo "run: $*" >&2; return 1; }
pcs_check() {
  local p k val used_laptop=0
  local -A seen=()
  local -a names=()
  mapfile -t names < <(win_names)
  for p in "${names[@]}"; do
    [[ "$p" =~ ^[a-z][a-z0-9]*$ && "$p" != desktop && "$p" != laptop && "$p" != thinkpad ]] \
      || { pcs_no "WIN_PCS: '$p' isn't a PC name (lower-case letters and digits; not desktop, laptop or thinkpad)"; return 1; }
  done
  for p in "$@"; do [ "$p" = laptop ] && used_laptop=1; done
  # the other two machines' locks: a Windows PC must not share one of them
  seen["lock ${CWAN_DESK_LOCK:-/tmp/wobbly-life-selftest.lock}"]=desktop
  seen["lock ${R_TP_LOCK:-/tmp/wobbly-life-selftest-thinkpad.lock}"]=thinkpad
  for p in laptop "${names[@]}"; do
    pc_row "$p"
    # WINHOST is this run's address of the laptop, so it counts as the laptop's only in a run that uses the laptop
    [ "$p" != laptop ] || [ $used_laptop = 1 ] || pc_host=${WIN_HOST:-}
    if [ "$p" != laptop ]; then
      [ -n "$pc_host" ] && [ -n "$pc_ssh" ] && [ -n "$pc_alias" ] \
        || { pcs_no "$p needs WIN_${p^^}_HOST, WIN_${p^^}_SSH and WIN_${p^^}_KEY_ALIAS in local.env"; return 1; }
      [[ "$pc_profiles" =~ ^[1-9][0-9]*$ ]] \
        || { pcs_no "$p needs WIN_${p^^}_PROFILES in local.env (how many Windows accounts have Wobbly Life saves there)"; return 1; }
    fi
    [[ "$pc_root" =~ ^[A-Za-z]:\\cwan-test\\go$ ]] || { pcs_no "$p: its folder must be <drive>:\\cwan-test\\go, not '$pc_root'"; return 1; }
    [ "$pc_steam" = any ] || [ "$pc_steam" = offline ] || { pcs_no "WIN_STEAM is any or offline, not '$pc_steam'"; return 1; }
    for k in host alias lock; do
      case $k in host) val=${pc_host,,};; alias) val=${pc_alias,,};; lock) val=$pc_lock;; esac
      [ -n "$val" ] || continue
      [ -z "${seen["$k $val"]:-}" ] || { pcs_no "$p and ${seen["$k $val"]} have the same $k"; return 1; }
      seen["$k $val"]=$p
    done
  done
  if [ $used_laptop = 0 ] && [ -n "${WINHOST:-}" ]; then
    for p in "$@"; do
      pc_row "$p"
      [ "$WINHOST" = "$pc_host" ] || { pcs_no "WINHOST is the laptop's address for one run; it isn't $p's (unset it)"; return 1; }
    done
  fi
}
