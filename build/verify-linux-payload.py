#!/usr/bin/env python3
"""Validate the common Linux application payload for both delivery formats."""
import json
import sys
from pathlib import Path


def verify(directory: Path, native_aot: bool = False) -> list[str]:
    manifest = json.loads(Path(__file__).with_name("linux-payload.json").read_text())
    if native_aot:
        manifest.remove("FluentAvalonia.dll")  # Linked into the application executable.
    return [relative for relative in manifest if not (directory / relative).exists()]


if __name__ == "__main__":
    missing = verify(Path(sys.argv[1]), "--native-aot" in sys.argv[2:])
    if missing:
        sys.exit("Missing Linux publish payload:\n" + "\n".join(missing))
    print("Verified complete Linux application payload")
