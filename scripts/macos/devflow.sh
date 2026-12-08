#!/usr/bin/env bash
# Drives a Debug build of the macOS app through its in-process DevFlow agent (docs/linux-port/macos-devflow.md).
#
# Debug builds of the macOS head embed the LeXtudio.DevFlow.Agent.Uno HTTP server (port 9345), which exposes
# a live UI tree, screenshots, synthetic tap/fill/key/scroll, and [DevFlowAction] methods.
# This wraps the HTTP surface so it can be scripted without hand-rolling leases.
#
# Usage: devflow.sh <command> [args]
#   run [project] [tfm]      Build + launch the app, wait until the agent answers. Opens a window.
#   stop                    Kill the running app.
#   status                  GET /api/v1/agent/status
#   tree [outfile]          GET /api/v1/ui/tree        (default: $STATE/tree.json)
#   screenshot [outfile]    GET /api/v1/ui/screenshot  (default: $STATE/screenshot.png)
#   actions                 GET /api/v1/invoke/actions
#   invoke <name> [json]    POST an action; [json] is the args array, e.g. '["x"]'
#   tap <elementId>         POST /api/v1/ui/actions/tap
#   fill <elementId> <text> POST /api/v1/ui/actions/fill
#   key <elementId> <key>   POST /api/v1/ui/actions/key
#   scroll <elementId> <dy> POST /api/v1/ui/actions/scroll
#   raw <METHOD> <path> [json]
#
# Env: DEVFLOW_AGENT_PORT (default 9345), UNO_PROJECT (default src/Files.App/Files.App.csproj),
#      UNO_TFM (default net10.0-desktop), DEVFLOW_STATE (default ${TMPDIR:-/tmp}/files-uno-devflow),
#      DEVFLOW_HOME (optional: a throwaway HOME for the app, so it does not touch your settings).
set -euo pipefail

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
port="${DEVFLOW_AGENT_PORT:-9345}"
base="http://localhost:${port}"
state="${DEVFLOW_STATE:-${TMPDIR:-/tmp}/files-uno-devflow}"
project="${UNO_PROJECT:-$repo/src/Files.App/Files.App.csproj}"
tfm="${UNO_TFM:-net10.0-desktop}"

mkdir -p "$state"
pidfile="$state/app.pid"
leasefile="$state/lease.id"
logfile="$state/app.log"

# Reuse one lease id per agent session; the agent rejects a different id while another holds it.
lease_id() {
	[[ -f "$leasefile" ]] || (uuidgen | tr 'A-Z' 'a-z' | tr -d '-') >"$leasefile"
	cat "$leasefile"
}

# Mutating endpoints require a claimed lease (AgentOptions.RequireMutationLease defaults true).
claim() {
	curl -s -m 5 -X POST "$base/api/v1/agent/lease" \
		-H 'Content-Type: application/json' \
		-d "{\"action\":\"claim\",\"leaseId\":\"$(lease_id)\",\"holderKind\":\"cli\",\"label\":\"devflow.sh\",\"force\":true}" >/dev/null
}

mutate() {
	claim
	curl -s -m 15 -X POST "$base$1" -H 'Content-Type: application/json' -H "X-DevFlow-Lease: $(lease_id)" -d "${2:-}"
}

ready() { curl -s -m 2 -o /dev/null "$base/api/v1/agent/status"; }

cmd_run() {
	local proj="${1:-$project}" vtf="${2:-$tfm}"
	echo "[devflow] building $proj ($vtf)"
	MSBUILDDISABLENODEREUSE=1 dotnet build "$proj" -c Debug -f "$vtf" -nodeReuse:false -m:2 >"$logfile" 2>&1
	local cfg
	cfg="$(/bin/ls "$(dirname "$proj")/bin/Debug/$vtf/"*.runtimeconfig.json 2>/dev/null | head -1 || true)"
	[[ -n "$cfg" ]] || { echo "[devflow] build output not found under $(dirname "$proj")/bin/Debug/$vtf" >&2; tail -20 "$logfile" >&2; exit 1; }
	local dll="${cfg%.runtimeconfig.json}.dll"
	echo "$dll" >"$state/app.dll"
	rm -f "$leasefile"
	echo "[devflow] launching (this opens a macOS window and steals focus)"
	if [[ -n "${DEVFLOW_HOME:-}" ]]; then
		mkdir -p "$DEVFLOW_HOME"
		export HOME="$DEVFLOW_HOME"
	fi
	FILES_DEVFLOW_AGENT=1 DEVFLOW_AGENT_PORT="$port" nohup dotnet "$dll" >>"$logfile" 2>&1 &
	echo $! >"$pidfile"
	for _ in $(seq 1 40); do
		if ready; then echo "[devflow] ready on $base (pid $(cat "$pidfile"))"; return 0; fi
		sleep 0.5
	done
	echo "[devflow] agent did not come up; see $logfile" >&2
	tail -20 "$logfile" >&2
	exit 1
}

cmd_stop() {
	if [[ -f "$pidfile" ]]; then
		kill "$(cat "$pidfile")" 2>/dev/null || true
		rm -f "$pidfile"
	fi
	if [[ -f "$state/app.dll" ]]; then
		pkill -f "$(basename "$(cat "$state/app.dll")")" 2>/dev/null || true
	else
		pkill -f "$(basename "${project%.csproj}").dll" 2>/dev/null || true
	fi
	echo "[devflow] stopped"
}

case "${1:-}" in
run) shift; cmd_run "$@" ;;
stop) cmd_stop ;;
status) curl -s -m 5 "$base/api/v1/agent/status" ;;
tree) curl -s -m 15 "$base/api/v1/ui/tree" -o "${2:-$state/tree.json}"; echo "${2:-$state/tree.json}" ;;
screenshot) curl -s -m 15 "$base/api/v1/ui/screenshot" -o "${2:-$state/screenshot.png}"; echo "${2:-$state/screenshot.png}" ;;
actions) curl -s -m 5 "$base/api/v1/invoke/actions" ;;
invoke) mutate "/api/v1/invoke/actions/$(jq -rn --arg name "$2" '$name | @uri')" "$(jq -cn --argjson args "${3:-[]}" '{args: $args}')" ;;
tap) mutate "/api/v1/ui/actions/tap" "$(jq -cn --arg id "$2" '{id: $id}')" ;;
fill) mutate "/api/v1/ui/actions/fill" "$(jq -cn --arg id "$2" --arg text "$3" '{elementId: $id, text: $text}')" ;;
key) mutate "/api/v1/ui/actions/key" "$(jq -cn --arg id "$2" --arg key "$3" '{elementId: $id, key: $key}')" ;;
scroll) mutate "/api/v1/ui/actions/scroll" "$(jq -cn --arg id "$2" --argjson dy "${3:-0}" '{elementId: $id, deltaY: $dy}')" ;;
raw) shift; curl -s -m 15 -X "$1" "$base$2" -H 'Content-Type: application/json' ${3:+-d "$3"} ;;
*)
	sed -n '2,26p' "${BASH_SOURCE[0]}"
	exit 2
	;;
esac
