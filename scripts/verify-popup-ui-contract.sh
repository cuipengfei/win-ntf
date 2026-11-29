#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$repo_root"

xaml="src/WinNtf.App/DockWindow.xaml"
code="src/WinNtf.App/DockWindow.xaml.cs"
native="src/WinNtf.App/NativeMethods.cs"
manifest="src/WinNtf.App/app.manifest"
smoke="scripts/smoke-win.ps1"

fail() {
  printf 'FAIL %s\n' "$1" >&2
  exit 1
}

# --- DockWindow.xaml: zero-focus floating dock window baseline -------------

grep -q 'WindowStyle="None"' "$xaml" \
  || fail 'dock window must be borderless (WindowStyle="None")'

grep -q 'AllowsTransparency="True"' "$xaml" \
  || fail 'dock window must allow transparency'

grep -q 'ResizeMode="NoResize"' "$xaml" \
  || fail 'dock window must forbid resizing (enables true Edge Bar sizes)'

grep -q 'ShowActivated="False"' "$xaml" \
  || fail 'dock window must never activate on show'

grep -q 'Topmost="True"' "$xaml" \
  || fail 'dock window must stay topmost'

grep -q 'Title="win-ntf"' "$xaml" \
  || fail 'dock window must keep the "win-ntf" title used by the smoke probe'

if grep -q '<Button' "$xaml"; then
  fail 'dock window must not contain buttons (no legacy close control)'
fi

if grep -q 'TargetType="Button"' "$xaml"; then
  fail 'dock window must not keep legacy close button styling'
fi

# --- DockWindow.xaml.cs: activation-safe window procedure -----------------

grep -q 'WM_MOUSEACTIVATE' "$code" \
  || fail 'dock window must intercept WM_MOUSEACTIVATE'

grep -q 'MA_NOACTIVATE' "$code" \
  || fail 'dock window must answer clicks with MA_NOACTIVATE'

grep -Eq 'NativeMethods\.MoveAndSizeWindow[[:space:]]*\(' "$code" \
  || fail 'dock placement must call NativeMethods.MoveAndSizeWindow'

grep -q 'SetWindowPos' "$code" \
  || fail 'dock placement must use SetWindowPos'

grep -Eq 'NativeMethods\.MoveWindow[[:space:]]*\(' "$code" \
  || fail 'dock placement must call NativeMethods.MoveWindow'

grep -Eq 'NativeMethods\.SetToolWindowNoActivate[[:space:]]*\(' "$code" \
  || fail 'dock window must call NativeMethods.SetToolWindowNoActivate'

grep -q 'NativeMethods.IsLeftButtonDown' "$code" \
  || fail 'dock drag polling must use NativeMethods.IsLeftButtonDown'

if grep -q 'DragMove(' "$code"; then
  fail 'dock window must never call Window.DragMove (it steals focus)'
fi

# --- NativeMethods.cs: zero-focus extended styles and input polling -------

grep -q 'WS_EX_NOACTIVATE' "$native" \
  || fail 'dock window must set WS_EX_NOACTIVATE'

grep -q 'WS_EX_TOOLWINDOW' "$native" \
  || fail 'dock window must set WS_EX_TOOLWINDOW'

grep -q 'SetWindowPos' "$native" \
  || fail 'native interop must expose SetWindowPos placement'

grep -q 'GetAsyncKeyState' "$native" \
  || fail 'zero-focus drag polling must use GetAsyncKeyState'

grep -q 'SHQueryUserNotificationState' "$native" \
  || fail 'fullscreen retreat must poll SHQueryUserNotificationState'

# --- app.manifest: per-monitor DPI ----------------------------------------

grep -q 'PerMonitorV2' "$manifest" \
  || fail 'app manifest must declare PerMonitorV2 DPI awareness'

# --- smoke script still probes the dock -----------------------------------

grep -q 'Variant = "success"' "$smoke" \
  || fail 'smoke script must expose notification variant for UI screenshots'

grep -q '/state' "$smoke" \
  || fail 'smoke script must probe POST /state'

printf 'PASS popup UI contract\n'
