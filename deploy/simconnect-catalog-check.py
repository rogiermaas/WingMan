#!/usr/bin/env python3
"""Discover official SDK Core candidates without promoting untested DLLs."""

import json
import os
from pathlib import Path
import re
import sys
import tempfile
from urllib.parse import urljoin
from urllib.request import HTTPRedirectHandler, Request, build_opener


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None


OPENER = build_opener(NoRedirect)
BASE = "https://sdk.flightsimulator.com/"
CATALOGS = {"msfs2020": "files/", "msfs2024": "msfs2024/files/"}
PACKAGE = re.compile(r"installers/(?P<version>[0-9]+(?:\.[0-9]+){2,3})/[A-Za-z0-9_.-]+\.(?:zip|msi)")


def version(value):
    parts = tuple(int(part) for part in value.split("."))
    return parts + (0,) * (4 - len(parts))


def check_catalog(folder):
    base = urljoin(BASE, folder)
    with OPENER.open(base + "sdk.json", timeout=20) as response:
        body = response.read(1_048_577)
    if len(body) > 1_048_576:
        raise ValueError("SDK catalog exceeds size limit")
    candidates = []
    for game in json.loads(body)["game_versions"]:
        core = game.get("downloads_menu", {}).get("SDK Installer (Core)", {}).get("value", "")
        match = PACKAGE.fullmatch(core)
        if match:
            candidates.append((version(match.group("version")), version(game["version"]), match.group("version"), core))
    if not candidates:
        raise ValueError("No SDK Core packages found")
    _, _, release, path = max(candidates)
    url = base + path
    with OPENER.open(Request(url, method="HEAD"), timeout=20) as response:
        return {"sdk": release, "url": url, "etag": response.headers.get("ETag"),
                "last_modified": response.headers.get("Last-Modified")}


def main(path):
    snapshot = {}
    for simulator, folder in CATALOGS.items():
        snapshot[simulator] = check_catalog(folder)
    try:
        previous = json.loads(path.read_text(encoding="utf-8"))
    except FileNotFoundError:
        previous = {}
    if previous == snapshot:
        print("Official SimConnect SDK candidates unchanged")
        return
    with tempfile.NamedTemporaryFile(mode="w", encoding="utf-8", dir=str(path.parent), delete=False) as handle:
        temporary = handle.name
        json.dump(snapshot, handle, indent=2, sort_keys=True)
        handle.write("\n")
    try:
        os.replace(temporary, str(path))
    finally:
        if os.path.exists(temporary):
            os.unlink(temporary)
    for simulator, candidate in snapshot.items():
        if previous.get(simulator) != candidate:
            print("{} SDK Core {} recorded for native DLL compatibility review".format(simulator, candidate["sdk"]))


if __name__ == "__main__":
    main(Path(sys.argv[1]))
