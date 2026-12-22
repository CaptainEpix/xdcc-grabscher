#!/usr/bin/env bash
# Checks that a lab build answers nobody who does not know the web password or
# an API key: every function of the web page, their events, and the APIs.
#
#   tools/lab/check-web-password.sh <xg build dir>
set -euo pipefail
XG="$1"
LAB="$(cd "$(dirname "$0")" && pwd)"
STATE="$(mktemp -d)"
U="http://127.0.0.1:15556"
export NO_PROXY=127.0.0.1 no_proxy=127.0.0.1
trap '"$LAB/stop.sh" "$STATE"' EXIT

ready() {
	for i in $(seq 1 30); do
		curl -sS -m 2 -o /dev/null "$U/sabnzbd/api?mode=version" 2>/dev/null && return 0
		sleep 1
	done
	return 1
}
"$LAB/run.sh" "$XG" "$LAB/scenarios/arr.json" "$STATE" >/dev/null
if ! ready; then
	# the first start can crash creating xgsnapshots.db, the second works
	"$LAB/stop.sh" "$STATE"; "$LAB/run.sh" "$XG" "$LAB/scenarios/arr.json" "$STATE" >/dev/null
	ready || { echo "FAIL: XG did not start"; tail -20 "$STATE/xg.log"; exit 1; }
fi

# / redirects to /<version>/Resources/index.html
VERSION="$(curl -sS -o /dev/null -w '%{redirect_url}' "$U/" | sed 's|.*//[^/]*/\([^/]*\)/.*|\1|')"
python3 "$LAB/webpassword.py" "$U" "$VERSION" "${XG_LAB_WEB_PASSWORD:-xgisgreat}" "$STATE/xg.log"
