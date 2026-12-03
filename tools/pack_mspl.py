"""Packs a plugin folder into a .mspl file.

    python tools/pack_mspl.py plugins/example                 -> plugins/example.mspl
    python tools/pack_mspl.py plugins/example out/example.mspl

Included: manifest.json, data.json, world/ (Python files and any data files),
mod/*.dll and anything else at the top level. Left out: mod/src (the C#
project), __pycache__, build output (bin/, obj/) and dot files.
"""
import json
import os
import sys
import zipfile

SKIP_DIRS = {"__pycache__", "bin", "obj", ".git", ".vs"}


def wanted(rel: str) -> bool:
    parts = rel.split("/")
    if any(p in SKIP_DIRS or p.startswith(".") for p in parts):
        return False
    if parts[0] == "mod":
        return len(parts) == 2 and not parts[1].lower().endswith((".pdb", ".xml"))
    return not rel.endswith((".pyc", ".pyo"))


def pack(folder: str, out: str) -> str:
    manifest_path = os.path.join(folder, "manifest.json")
    if not os.path.isfile(manifest_path):
        raise SystemExit(f"{folder} has no manifest.json")
    with open(manifest_path, encoding="utf-8-sig") as file:
        manifest = json.load(file)
    for name in ("data.json",):
        path = os.path.join(folder, name)
        if os.path.isfile(path):
            with open(path, encoding="utf-8-sig") as file:
                json.load(file)  # fail early on broken JSON

    files = []
    for root, dirs, names in os.walk(folder):
        dirs[:] = sorted(d for d in dirs if d not in SKIP_DIRS and not d.startswith("."))
        for name in sorted(names):
            full = os.path.join(root, name)
            rel = os.path.relpath(full, folder).replace(os.sep, "/")
            if wanted(rel):
                files.append((full, rel))

    os.makedirs(os.path.dirname(os.path.abspath(out)), exist_ok=True)
    with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as archive:
        for full, rel in files:
            archive.write(full, rel)
    print(f"{out}: {manifest.get('name', manifest.get('id'))} {manifest.get('version', '')}, {len(files)} files")
    for _, rel in files:
        print("  " + rel)
    return out


if __name__ == "__main__":
    if len(sys.argv) not in (2, 3):
        raise SystemExit(__doc__)
    source = sys.argv[1].rstrip("/\\")
    pack(source, sys.argv[2] if len(sys.argv) == 3 else source + ".mspl")
