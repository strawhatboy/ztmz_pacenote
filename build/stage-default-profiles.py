#!/usr/bin/env python3
"""Stage the release manifest's immutable default stage scripts on any platform."""
import argparse
import hashlib
import io
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
import zipfile


def stage(destination, cache):
    manifest = json.loads((Path(__file__).parent / "release-resources.json").read_text())["profiles"]
    cache.mkdir(parents=True, exist_ok=True)
    if not (cache / "HEAD").exists():
        subprocess.run(["git", "init", "--bare", "--quiet", str(cache)], check=True)
    git = ["git", "-C", str(cache)]
    if subprocess.run(git + ["cat-file", "-e", manifest["commit"] + "^{commit}"], capture_output=True).returncode:
        subprocess.run(git + ["fetch", "--depth=1", manifest["repository"], manifest["commit"]], check=True)
    archive = subprocess.check_output(git + ["archive", "--format=zip", manifest["commit"], "--"] +
                                      ["default/" + game["name"] for game in manifest["games"]])
    with tempfile.TemporaryDirectory(prefix="ztmz-profiles-") as temporary:
        root = Path(temporary)
        with zipfile.ZipFile(io.BytesIO(archive)) as contents:
            contents.extractall(root)
        for game in manifest["games"]:
            source = root / "default" / game["name"]
            lines = sorted(hashlib.sha256(file.read_bytes()).hexdigest() + "  " + file.relative_to(source).as_posix()
                           for file in source.rglob("*") if file.is_file())
            digest = hashlib.sha256(("\n".join(lines) + "\n").encode()).hexdigest()
            if len(lines) != game["files"] or digest != game["sha256"]:
                raise ValueError(f"Default profile verification failed: {game['name']}")
        for game in manifest["games"]:
            shutil.copytree(root / "default" / game["name"], destination / game["name"], dirs_exist_ok=True)
            print(f"Verified default pacenotes: {game['name']} ({game['files']} files)")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("destination", type=Path)
    parser.add_argument("--cache", type=Path, default=Path(__file__).resolve().parent.parent / "artifacts/pacenote-scripts.git")
    args = parser.parse_args()
    stage(args.destination.resolve(), args.cache.resolve())
