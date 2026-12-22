"""Package the staged AlmaLinux relay, Apache examples, website and releases."""
from pathlib import Path
import argparse
import base64
import hashlib
import json
import re
import tarfile

root = Path(__file__).resolve().parents[1]
staged = root / "dist/wingman-server"
destination = root / "dist/WingMan-server-almalinux8-x64.tar.gz"

def permissions(info):
    info.uid = info.gid = 0
    info.uname = info.gname = "root"
    info.mode = 0o755 if info.isdir() or info.name.endswith("/wingman-relay") else 0o644
    return info

parser = argparse.ArgumentParser()
group = parser.add_mutually_exclusive_group(required=True)
group.add_argument("--unsigned", action="store_true")
group.add_argument("--version")
args = parser.parse_args()

# The publishing workspace may contain old releases, private operator notes
# and unrelated working files. Bundle only the public deliverables.
files = [
    "wingman-relay", "wingman.service", "apache-wingman.inc.conf",
    "WINGMAN-DEPLOYMENT.md", "WINGMAN-USAGE.md", "THIRD-PARTY-NOTICES.md",
    "GORILLA-LICENSE.txt", "GO-LICENSE.txt", "web/WingMan.msi",
    "web/index.html", "web/wingman-logo-concept.png", "web/WingMan.ico",
    "web/WingMan-source.zip", "web/LICENSE.txt",
]
if args.version:
    envelope = json.loads((staged / "releases/latest.json").read_bytes())
    release = json.loads(base64.b64decode(envelope["payload"], validate=True))
    if not re.fullmatch(r"[0-9]+(?:\.[0-9]+){2,3}", args.version) or release["version"] != args.version:
        raise ValueError("Unexpected release version")
    filename = f"WingMan-{args.version}-win-x64.zip"
    if release["file"] != filename:
        raise ValueError("Unexpected release filename")
    with (staged / "releases" / filename).open("rb") as src:
        if hashlib.file_digest(src, "sha256").hexdigest() != release["sha256"].lower():
            raise ValueError("Update digest mismatch")
    files.extend(["releases/latest.json", "releases/" + filename])
runtime = "web/runtime/msfs2024-1.7.3/"
if (staged / runtime).is_dir():
    files.extend([runtime + "SimConnect.dll", runtime + "MSFS SDK EULA.pdf"])
with tarfile.open(destination, "w:gz") as archive:
    for name in ["web", "releases", *files]:
        path = staged / name
        if not path.resolve().is_relative_to(staged.resolve()) or path.is_symlink():
            raise ValueError("Invalid staging path")
        archive.add(path, arcname="wingman-server/" + name, recursive=False, filter=permissions)
digest = hashlib.file_digest(destination.open("rb"), "sha256").hexdigest()
destination.with_suffix(destination.suffix + ".sha256").write_bytes((digest + "  " + destination.name + "\n").encode("ascii"))
print(destination)
