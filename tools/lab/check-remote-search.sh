#!/usr/bin/env bash
# Checks private searches (remote search) against bots that answer "!search" or
# "XDCC SEARCH", also ones that never announce their packs, on two networks.
#
#   tools/lab/check-remote-search.sh <xg build dir>
#
# Expected: every search sends exactly one private message and nothing else, the
# answers stay out of XG's packets and of the Newznab API, a result can be
# downloaded like any other packet, an outdated one does no harm, and the
# configured bots survive a restart.
set -euo pipefail
XG="$1"
LAB="$(cd "$(dirname "$0")" && pwd)"
STATE="$(mktemp -d)"
SCENARIO="$LAB/scenarios/remote-search.json"
K="0b1f5e2a-6c3d-4e7f-9a8b-1c2d3e4f5a6b"
U="http://127.0.0.1:15556"
A=127.0.0.1
B=localhost
export NO_PROXY=127.0.0.1 no_proxy=127.0.0.1
trap '"$LAB/stop.sh" "$STATE"' EXIT
FAILED=0

ok() { echo "ok   $1"; }
fail() { echo "FAIL $1"; FAILED=1; }
# check <text> <expected> <got>
check() { if [[ "$2" == "$3" ]]; then ok "$1"; else fail "$1: expected '$2', got '$3'"; fi; }
cmd() { echo "$1" >>"$STATE/cmd"; }
wait_for() {
	for i in $(seq 1 "$3"); do
		grep -q "$1" "$2" 2>/dev/null && return 0
		sleep 1
	done
	fail "no '$1' after $3 seconds"
	return 1
}
# everything XG sent to users and channels, without passwords and requests to join
sent() { python3 - "$STATE/irc.log" <<'PY'
import json, sys
for line in open(sys.argv[1]):
    try:
        e = json.loads(line)
    except ValueError:
        continue
    if e.get("event") == "user_privmsg" and not e["text"].startswith("\x01"):
        print("%d %s %s" % (e["network"], e["target"], e["text"]))
PY
}
# output of a lab command
answer() {
	local before; before=$(wc -l <"$STATE/xg.log")
	cmd "$1"
	for i in $(seq 1 20); do
		sleep 0.5
		tail -n +$((before + 1)) "$STATE/xg.log" | grep "^LAB $2" && return 0
	done
	return 0
}
sessions() { answer "searches" "\(session\|result\|searches\)"; }
wait_session() {
	for i in $(seq 1 45); do
		sessions >"$STATE/sessions"
		grep "^LAB session $1 " "$STATE/sessions" | head -1 | grep -q "Searching\|Receiving" || break
	done
	grep "^LAB session $1 " "$STATE/sessions" | head -1 | cut -d' ' -f3-
}
newznab() { curl -sS "$U/newznab/api?t=search&q=$1&apikey=$K" | grep -c "<item>" || true; }
packets() { answer packets packet | sort; }

start() {
	"$LAB/run.sh" "$XG" "$SCENARIO" "$STATE" >/dev/null
	grep -q "LAB started" "$STATE/xg.log"
}
if ! start; then
	"$LAB/stop.sh" "$STATE"
	start || { echo "FAIL: XG did not start"; tail -20 "$STATE/xg.log"; exit 1; }
fi
cmd "join $A 16667 #garden"
cmd "join $B 16668 #lab"
for i in $(seq 1 40); do
	[[ $(grep -c '"event": "user_joined"' "$STATE/irc.log") -ge 3 ]] && break
	sleep 1
done
sleep 4

check "the announced packs are there, the others are not" 5 "$(packets | wc -l)"
check "nothing found by Newznab" 0 "$(newznab teapots)"
check "XG only asked for the announced pack list" "" "$(sent | grep -v "16668 LAB-LISTER XDCC LIST" || true)"
packets >"$STATE/packets"

answer "search-bot $A #lab LAB-QUIET PrivateSearch" search-bot >/dev/null
answer "search-bot $A #lab LAB-IROFFER XdccSearch" search-bot >/dev/null
answer "search-bot $A #lab LAB-EMPTY XdccSearch" search-bot >/dev/null
answer "search-bot $A #lab LAB-OLD XdccSearch" search-bot >/dev/null
answer "search-bot $A #lab LAB-GHOST XdccSearch" search-bot >/dev/null
answer "search-bot $B #lab LAB-QUIET PrivateSearch" search-bot >/dev/null
answer "search-bot $B #lab LAB-LISTER PrivateSearch" search-bot >/dev/null

check "a bot sending its list is not searched" "LAB search $B LAB-LISTER ListRunning" "$(answer "search $B LAB-LISTER plates" search)"
check "a bot that is not there is not searched" "LAB search $A LAB-GHOST BotNotInChannel" "$(answer "search $A LAB-GHOST teapots" search)"
check "search sent" "LAB search $A LAB-QUIET None" "$(answer "search $A LAB-QUIET teapots" search)"
check "the same nick on the other network" "LAB search $B LAB-QUIET None" "$(answer "search $B LAB-QUIET teapots" search)"
check "the same search is not sent again" "LAB search $A LAB-QUIET None from memory" "$(answer "search $A LAB-QUIET TEAPOTS" search)"
check "network limit" "LAB search $A LAB-IROFFER Cooldown" "$(answer "search $A LAB-IROFFER cups" search)"
sleep 5
check "search sent" "LAB search $A LAB-IROFFER None" "$(answer "search $A LAB-IROFFER cups" search)"
sleep 5
check "search sent" "LAB search $A LAB-EMPTY None" "$(answer "search $A LAB-EMPTY teapots" search)"
sleep 5
check "search sent" "LAB search $A LAB-OLD None" "$(answer "search $A LAB-OLD teapots" search)"

check "results of a bot that announces nothing" "$A LAB-QUIET \"teapots\" Finished None results=3 truncated=False" "$(wait_session "$A LAB-QUIET")"
check "results of the other network" "LAB result $B LAB-QUIET #12 None Teapots.From.Another.Network.mkv" "$(grep "result $B LAB-QUIET" "$STATE/sessions" || true)"
check "truncated results" "$A LAB-IROFFER \"cups\" Finished None results=2 truncated=True" "$(wait_session "$A LAB-IROFFER")"
check "empty result" "$A LAB-EMPTY \"teapots\" NothingFound None results=0 truncated=False" "$(wait_session "$A LAB-EMPTY")"
check "unsupported command" "$A LAB-OLD \"teapots\" Failed Unsupported results=0 truncated=False" "$(wait_session "$A LAB-OLD")"
check "a search changes no packet" "" "$(packets | diff "$STATE/packets" - || true)"
check "and is not used for Newznab" "0 3" "$(newznab teapots) $(newznab cups)"
check "exactly one private message for each search" "16667 LAB-EMPTY XDCC SEARCH teapots
16667 LAB-IROFFER XDCC SEARCH cups
16667 LAB-OLD XDCC SEARCH teapots
16667 LAB-QUIET !search teapots
16668 LAB-QUIET !search teapots" "$(sent | grep -v "LAB-LISTER XDCC LIST" | sort)"

# the search showed a description, the file has another name; #500 is gone;
# LAB-IROFFER is in both channels and its packets are stored in one of them
DL="$STATE/home/.config/XG/dl"
check "download" "LAB search-get LAB-QUIET 500 None" "$(answer "search-get $A LAB-QUIET 500" search-get | sed 's/ *$//')"
wait_for '"event": "bot_invalid_pack"' "$STATE/irc.log" 20 || true
check "download" "LAB search-get LAB-QUIET 12 None" "$(answer "search-get $A LAB-QUIET 12" search-get | sed 's/ *$//')"
check "download" "LAB search-get LAB-QUIET 900 None" "$(answer "search-get $A LAB-QUIET 900" search-get | sed 's/ *$//')"
check "download of an announced pack" "LAB search-get LAB-IROFFER 2 None" "$(answer "search-get $A LAB-IROFFER 2" search-get | sed 's/ *$//')"
for i in $(seq 1 90); do
	[[ -f "$DL/Pottery.2014.720p.mkv" && -f "$DL/Teapots.S02E01.720p.mkv" && -f "$DL/Cups.S01E02.720p.mkv" ]] && break
	sleep 1
done
PYTHONPATH="$LAB" python3 - "$DL" <<'PY' || FAILED=1
import os, sys
from fakeirc import file_bytes
ok = True
for name, size in (("Pottery.2014.720p.mkv", 3145728), ("Teapots.S02E01.720p.mkv", 2097152), ("Cups.S01E02.720p.mkv", 2097152)):
    path = os.path.join(sys.argv[1], name)
    good = os.path.exists(path) and open(path, "rb").read() == file_bytes(name, size)
    print(("ok   " if good else "FAIL ") + "downloaded " + name)
    ok = ok and good
sys.exit(0 if ok else 1)
PY
sessions >"$STATE/sessions"
check "state of the results" "#12 Completed
#500 Stopped
#900 Completed" "$(grep "result $A LAB-QUIET" "$STATE/sessions" | cut -d' ' -f5,6 | sort)"
check "the outdated pack is gone, the others are not" "#12 #900" "$(packets | grep LAB-QUIET | cut -d' ' -f4 | sort | xargs)"
check "the announced packs are the same" 5 "$(packets | grep -cv LAB-QUIET)"
check "a downloaded result is not used for Newznab either" 0 "$(newznab teapots)"
# (a pack can be requested twice, if the bot still had the offer of the one before)
check "only the downloads were requested" "16667 LAB-IROFFER XDCC SEND 2
16667 LAB-QUIET XDCC SEND 12
16667 LAB-QUIET XDCC SEND 500
16667 LAB-QUIET XDCC SEND 900" "$(sent | grep "XDCC SEND" | sort -u)"
check "no message to a channel" "" "$(sent | grep "^[0-9]* #" || true)"
check "no other pack list requested" "" "$(sent | grep "XDCC LIST" | grep -v LAB-LISTER || true)"

# restart; also a bot that never announces anything is still configured
for p in $(pgrep -f "XgLab.exe"); do kill "$p" 2>/dev/null || true; done
sleep 3
before=$(sent | wc -l)
LAB_XG_ONLY=1 start || fail "XG did not start again"
for i in $(seq 1 40); do
	[[ $(grep -c '"event": "user_joined"' "$STATE/irc.log") -ge 6 ]] && break
	sleep 1
done
sleep 5
check "nothing is searched after a restart" "" "$(sent | tail -n +$((before + 1)) | grep -v "LAB-LISTER XDCC LIST" || true)"
check "search after a restart" "LAB search $A LAB-QUIET None" "$(answer "search $A LAB-QUIET spoons" search)"
check "results after a restart" "$A LAB-QUIET \"spoons\" Finished None results=1 truncated=False" "$(wait_session "$A LAB-QUIET")"

if grep -q "FATAL" "$STATE/xg.log"; then
	fail "XG logged fatal errors:"; grep "FATAL" "$STATE/xg.log" | head -5
fi
[[ $FAILED == 0 ]] || { echo "logs: $STATE"; exit 1; }
