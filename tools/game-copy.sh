# Sourced by the scripts that run or ship a build. Sets PUCK (the game), DLL (this checkout's build) and B, the folder
# Puck loads a mod from: it is named after the game's own build (B1572 for 1572.5) and a DLL anywhere else is ignored.
#   copy_game DIR            a new throwaway game copy in DIR with this checkout's build, default mod settings and its own HOME,
#                            so a run never reads or writes your Puck settings and never signs in to Steam or Puck as you
#   run_game LOG ENV=... -- [game args]     starts it, from inside DIR, as a batchmode game (T = timeout in seconds)
PUCK="${PUCK_DIR:-$HOME/.local/share/Steam/steamapps/common/Puck}"
DLL="${DLL:-$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)/src/bin/Release/netstandard2.1/PuckControl.dll}"
B="${PUCK_BUILD:-$(grep -aoP '(?<![0-9.])[0-9]{4}\.[0-9]{1,3}(?![0-9.a-z])' "$PUCK/Puck_Data/globalgamemanagers" | head -1)}"; B="B${B%%.*}"
[[ "$B" =~ ^B[0-9]+$ ]] || { echo "can't read Puck's build number from $PUCK (set PUCK_BUILD=1572)" >&2; exit 1; }
copy_game() {
  local d=$1; rm -rf "${d:?}"; mkdir -p "$d"
  # Only the game runtime. Leave logs, ban lists, backups and local mod data behind.
  (cd "$PUCK" && find . -mindepth 1 -maxdepth 1 \( -name Puck -o -name Puck_Data -o -name '*.so*' -o -name steam_appid.txt \) -exec cp -a --reflink=auto -t "$d" {} +)
  mv "$d/Puck" "$d/pc-puck" && mv "$d/Puck_Data" "$d/pc-puck_Data"   # ananicy-cpp forces "Puck" to nice -5, ahead of the user's own games
  mkdir -p "$d/Plugins/PuckControl/$B" "$d/home/.config/unity3d/NS7/Puck"
  cp "$DLL" "$d/Plugins/PuckControl/$B/PuckControl.dll"
  local on; on=$(printf '{"PuckControl":{"IsEnabled":true,"ForceEnabledVersion":null}}' | base64 -w0)
  printf '<unity_prefs version_major="1" version_minor="1">\n\t<pref name="modSettings" type="string">%s</pref>\n\t<pref name="isFirstLaunch" type="int">0</pref>\n\t<pref name="isTutorialCompleted" type="int">1</pref>\n</unity_prefs>\n' "$on" > "$d/home/.config/unity3d/NS7/Puck/prefs"
}
run_game() {
  local log=$1; shift; local e=(); while [[ $# -gt 0 && $1 != -- ]]; do e+=("$1"); shift; done; shift
  env -u XDG_CONFIG_HOME HOME="$PWD/home" "${e[@]}" \
    ALSA_CONFIG_PATH=/dev/null PULSE_SERVER=unix:/nonexistent \
    timeout "${T:-400}" nice -n 19 ./pc-puck -batchmode "$@" -logFile "$log" >/dev/null 2>&1
}
