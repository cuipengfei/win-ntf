#!/usr/bin/env bash
set -euo pipefail

base_url="http://127.0.0.1:${WIN_NTF_PORT:-9876}"

send() {
  local label="$1"
  local payload="$2"
  printf '\n--- %s ---\n' "$label"
  curl -i -sS -X POST "$base_url/notify" \
    -H 'Content-Type: application/json' \
    -d "$payload" | sed -n '1,8p'
}

send "win-ntf info badge event" '{"repo":"win-ntf","title":"ℹ️ Info","text":"Info badge event grouped under win-ntf.","variant":"info"}'
sleep 0.7
send "win-ntf success badge event" '{"repo":"win-ntf","title":"✅ Success","text":"Separate success badge event grouped under win-ntf.","variant":"success"}'
sleep 0.7
send "another-repo error badge event" '{"repo":"another-repo","title":"❌ Error","text":"Error badge event grouped under another-repo.","variant":"error"}'
