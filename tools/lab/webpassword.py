#!/usr/bin/env python3
"""Checks that a running XG does nothing for somebody who does not know the web password.

  webpassword.py <url> <version> <web password> <log of XG>

Reads all functions the web page can call from XG itself, so new ones are covered
without a change here, and calls each of them without and with a wrong password.
XG answers the browser the same way if a call is refused or fails, so the log of the
lab build has to show that every single call was refused.
"""
import hashlib
import json
import re
import sys
import threading
import time
import urllib.error
import urllib.parse
import urllib.request

URL, VERSION, PASSWORD, LOG = sys.argv[1:5]
OPENER = urllib.request.build_opener(urllib.request.ProxyHandler({}))
failures = 0


def report(ok, text):
    global failures
    failures += not ok
    print(("ok:   " if ok else "FAIL: ") + text)


def http(path, cookie=None, data=None, method=None, headers=None):
    request = urllib.request.Request(URL + path, data=data, method=method, headers=dict(headers or {}))
    if cookie:
        request.add_header("Cookie", "xg.password=" + cookie)
    try:
        with OPENER.open(request, timeout=130) as response:
            return response.status, response.read().decode("utf-8", "replace")
    except urllib.error.HTTPError as error:
        return error.code, error.read().decode("utf-8", "replace")


class Browser:
    """A SignalR client over long polling, like the web page."""

    def __init__(self, hubs, cookie=None):
        self.cookie, self.events, self.next = cookie, [], 0
        self.data = json.dumps([{"name": hub.lower()} for hub in hubs])
        self.token = None
        self.token = json.loads(self.request("negotiate"))["ConnectionToken"]
        self.received(self.request("connect"))
        self.request("start")
        threading.Thread(target=self.poll, daemon=True).start()

    def request(self, action, data=None, **query):
        query.update(transport="longPolling", clientProtocol="1.4", connectionData=self.data)
        if self.token:
            query["connectionToken"] = self.token
        status, body = http("/signalr/%s?%s" % (action, urllib.parse.urlencode(query)), self.cookie, data)
        if status != 200:
            raise RuntimeError("%s: %d %s" % (action, status, body[:200]))
        return body

    def received(self, body):
        message = json.loads(body)
        self.cursor = message.get("C", getattr(self, "cursor", None))
        self.events += message.get("M", [])

    def poll(self):
        while True:
            try:
                self.received(self.request("poll", messageId=self.cursor))
            except Exception:
                time.sleep(0.5)

    def call(self, hub, method, *arguments):
        number = str(self.next)
        self.next += 1
        body = json.dumps({"H": hub.lower(), "M": method, "A": arguments, "I": number})
        return json.loads(self.request("send", urllib.parse.urlencode({"data": body}).encode()))


def calls():
    """How the calls so far ended: (answered, failed or refused, function)"""
    time.sleep(0.5)
    with open(LOG, encoding="utf-8", errors="replace") as log:
        return [(result, function.lower()) for result, function in re.findall(r"LAB hub call (\w+) (\S+)", log.read())]


ZERO = "00000000-0000-0000-0000-000000000000"
# XG looks at the arguments before the password, so they need the right type
ARGUMENTS = {"aCount": 1, "aPage": 1, "aSize": 0, "aDays": 1, "aOfflineBots": True, "aShowOfflineBots": True, "aReplaceKnown": True,
             "aGuid": ZERO, "aParentGuid": ZERO, "aKey": ZERO, "aSession": ZERO, "aResult": ZERO,
             "aBot": ZERO, "aConfig": {}}


script = http("/signalr/hubs")[1]
functions = []
for block in re.split(r"(?=proxies\['\w+'\] = )", script)[1:]:
    hub = re.match(r"proxies\['(\w+)'\]", block).group(1)
    for parameters, method in re.findall(r"\w+: function \(([^)]*)\) \{.*?\$\.merge\(\[\"(\w+)\"\]", block, re.S):
        names = [name.strip() for name in parameters.split(",") if name.strip()]
        functions.append((hub, method, [ARGUMENTS.get(name, "x") for name in names]))
        if method == "SaveBot":
            functions[-1] = (hub, method, [{}])
hubs = sorted({hub for hub, _, _ in functions})
report(len(hubs) >= 11 and len(functions) >= 40, "found %d functions in %d hubs" % (len(functions), len(hubs)))

config = http("/%s/Resources/js/config/config.js" % VERSION, headers={"Accept-Language": "en"})[1]
salt = re.search(r"'SALT', '(\w+)'", config).group(1)
password = hashlib.sha256((salt + PASSWORD + salt).encode()).hexdigest()

report(http("/login", data=password.encode())[0] == 200, "the web password is accepted")
for path in ("/login", "/shutdown"):
    for wrong in (b"", b"wrong"):
        report(http(path, data=wrong)[0] == 403, "%s refuses %s" % (path, "a wrong password" if wrong else "no password"))

owner = Browser(hubs, password)
strangers = []
for name, cookie in (("no password", None), ("a wrong password", "0" * 64)):
    try:
        browser = Browser(hubs, cookie)
        report(False, "a connection is refused with " + name)
    except RuntimeError as error:
        report("401" in str(error), "a connection is refused with " + name)
        # a connection that names no hub gets nothing, but can still try to call the functions
        browser = Browser([], cookie)
    strangers.append(browser)
    answered, before = [], len(calls())
    for hub, method, arguments in functions:
        answer = browser.call(hub, method, *arguments)
        if "E" not in answer:
            answered.append("%s.%s: %s" % (hub, method, json.dumps(answer)[:100]))
    report(not answered, "no function answers with " + name + "".join("\n        " + a for a in answered))
    ended = {function: result for result, function in calls()[before:]}
    wrong = [f + ": " + ended.get(f, "not logged") for f in ("%s.%s" % (hub, method) for hub, method, _ in functions) if ended.get(f.lower()) != "refused"]
    report(not wrong, "every function is refused with " + name + "".join("\n        " + w for w in wrong))

for hub, arguments in (("configHub", ()), ("remoteSearchHub", ()), ("apiHub", (20, 1, "Name", "asc")), ("serverHub", (20, 1, "Name", "asc"))):
    answer = owner.call(hub, "Load", *arguments)
    report("E" not in answer and bool(answer.get("R")), "%s.Load works with the password" % hub + (" " + answer["E"] if "E" in answer else ""))
report(owner.call("configHub", "Load").get("R", {}).get("Password") == PASSWORD, "the settings are unchanged")

owner.call("apiHub", "Add", "event test")
time.sleep(3)
report(any("event test" in json.dumps(event) for event in owner.events), "events arrive with the password")
report(not any(stranger.events for stranger in strangers), "no events arrive without the password")

refused = []
for kind in ("servers", "channels", "bots", "packets", "files", "searches"):
    for method, path in (("GET", ""), ("PUT", ""), ("GET", "/" + ZERO), ("DELETE", "/" + ZERO), ("POST", "/" + ZERO + "/enable"), ("POST", "/" + ZERO + "/disable")):
        for headers in ({}, {"Authorization": ZERO}):
            status = http("/api/1.0/%s%s" % (kind, path), data=b"{}" if method in ("PUT", "POST") else None, method=method,
                          headers=dict(headers, **{"Content-Type": "application/json"}))[0]
            # not every kind of object has every function
            if status not in (401, 404, 405):
                refused.append("%s %s%s: %d" % (method, kind, path, status))
    if http("/api/1.0/" + kind)[0] not in (401, 404):
        refused.append(kind)
report(http("/api/1.0/packets")[0] == 401, "/api/1.0 asks for an API key")
report(not refused, "/api/1.0 does nothing without a valid API key " + " ".join(refused))
report("<error" in http("/newznab/api?t=search&q=a")[1], "the Newznab API needs an API key")
report('"status":false' in http("/sabnzbd/api?mode=queue&output=json")[1].replace(" ", ""), "the SABnzbd API needs an API key")

print("%d failures" % failures)
sys.exit(1 if failures else 0)
