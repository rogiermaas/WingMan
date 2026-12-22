"""Package corresponding WingMan source; deliberately excludes keys, logs and SDK binaries."""
from pathlib import Path
import os
import subprocess
import zipfile

root = Path(__file__).resolve().parents[1]
destination = root / "dist/wingman-server/web/WingMan-source.zip"
destination.parent.mkdir(parents=True, exist_ok=True)
directories = ["src", "relay", "installer", "deploy", "docs", "tools", "assets", "licenses", "tests", "design/wingman", ".github"]
files = [root / name for name in ["README.md", "LICENSE.txt", "THIRD-PARTY-NOTICES.md", "build.ps1", "build-wingman.ps1", ".gitignore"]]
if (root / ".git").exists():
    tracked = subprocess.check_output(["git", "ls-files", "-z", "--", *directories], cwd=root)
    files.extend(root / name.decode("utf-8") for name in tracked.split(b"\0") if name)
for directory in ([] if (root / ".git").exists() else directories):
    for folder, dirs, names in os.walk(root / directory):
        dirs[:] = [d for d in dirs if d.lower() not in {"bin", "obj", "__pycache__", "node_modules", ".git"}]
        for name in names:
            file = Path(folder) / name
            if file.is_file() and not file.is_symlink() and file.resolve().is_relative_to(root):
                files.append(file)
with zipfile.ZipFile(destination, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as archive:
    for file in sorted(set(files)):
        if file.is_symlink() or not file.resolve().is_relative_to(root):
            raise ValueError("Invalid source path")
        # Local application drafts and operator records are not release documentation.
        if file.is_relative_to(root / 'docs/signpath'): continue
        if file.name in {'FREE-CODE-SIGNING.md', 'WINGMAN-LIVE-DEPLOYMENT.md'}: continue
        if file.name in {"publish-final.py", "publish-update-test.py"}: continue
        if file.name.lower().endswith((".exe", ".dll", ".pdb", ".msi", ".jsonl")) or "private" in file.name.lower(): continue
        if file.suffix.lower() == ".pem" and file.name != "update-public.pem": continue
        archive.write(file, "WingMan/" + file.relative_to(root).as_posix())
print(destination)
