#!/bin/bash
# The smoke test under Sway with a real screen-sharing portal: the path Hyprland uses too.
# Needs sway, pipewire, wireplumber, xdg-desktop-portal and xdg-desktop-portal-wlr. For CI, as a normal user.
#   dbus-run-session -- linux/scripts/portal-smoke-test.sh result.txt
set -u
result=$(realpath "$1")
export HOME=$(mktemp -d) XDG_RUNTIME_DIR=$(mktemp -d) XDG_CURRENT_DESKTOP=sway XDG_SESSION_TYPE=wayland
export WLR_BACKENDS=headless WLR_RENDERER=pixman WLR_LIBINPUT_NO_DEVICES=1 LIBGL_ALWAYS_SOFTWARE=1
trap 'kill $(jobs -p) 2>/dev/null' EXIT

mkdir -p "$HOME/.config/xdg-desktop-portal-wlr" "$HOME/.config/xdg-desktop-portal"
printf '[screencast]\nchooser_type=none\noutput_name=HEADLESS-1\n' > "$HOME/.config/xdg-desktop-portal-wlr/config"
printf '[preferred]\ndefault=wlr\n' > "$HOME/.config/xdg-desktop-portal/portals.conf"
echo 'for_window [app_id="dogbrowser"] floating enable' > "$HOME/sway.conf"

cp "$(command -v sway)" "$HOME/sway"  # without its file capabilities, which containers refuse
"$HOME/sway" --unsupported-gpu -c "$HOME/sway.conf" > "$HOME/sway.log" 2>&1 &
sleep 3
WAYLAND_DISPLAY=$(cd "$XDG_RUNTIME_DIR" && ls | grep -E '^wayland-[0-9]+$' | head -1)
export WAYLAND_DISPLAY
pipewire > "$HOME/pipewire.log" 2>&1 & sleep 1
wireplumber > "$HOME/wireplumber.log" 2>&1 & sleep 1
/usr/lib/xdg-desktop-portal-wlr > "$HOME/portal-wlr.log" 2>&1 & sleep 1
/usr/lib/xdg-desktop-portal > "$HOME/portal.log" 2>&1 & sleep 2

QT_QPA_PLATFORM=wayland DOG_TEST_PORTAL=1 timeout 150 dogbrowser --data-dir "$HOME/dog" --smoke-test "$result"
code=$?
cat "$result"
[ $code -eq 0 ] || tail -n 20 "$HOME"/*.log
exit $code
