"""Generates a vehicle's C++ and artifacts from its manifest as ctrlgen does, the same but for how each schema is compressed.

Usage: python3 tools/ctrlgen_py <manifest> -o <dir> -n <namespace> [--mtu <bytes>]
"""
import argparse
import os
import pathlib

from artifacts import artifacts
from cpp import Cpp
from files import load
from model import BANNER, Builder


def save(texts, root):
    """Writes the files that changed and removes the generated ones no longer made, returning how many of each."""
    written = removed = 0
    for path, text in texts.items():
        full = pathlib.Path(root, path)
        full.parent.mkdir(parents=True, exist_ok=True)
        if not full.exists() or full.read_bytes() != text.encode():
            full.write_bytes(text.encode())
            written += 1
    kept = {pathlib.Path(root, path) for path in texts}
    for top in {path.split("/")[0] for path in texts}:
        for full in [i for i in pathlib.Path(root, top).rglob("*") if i.is_file() and i not in kept and generated(i)]:
            full.unlink()
            removed += 1
            if not any(full.parent.iterdir()):
                os.removedirs(full.parent)
    return written, removed


def generated(path):
    """Returns whether ctrlgen made a file, which its first line says."""
    with open(path, encoding="utf-8", errors="replace") as file:
        return file.readline().rstrip("\n") == BANNER


def main():
    parser = argparse.ArgumentParser(prog="ctrlgen_py", description="Generates a vehicle's C++ and artifacts from its manifest.")
    parser.add_argument("manifest")
    parser.add_argument("-o", "--out", required=True)
    parser.add_argument("-n", "--namespace", required=True)
    parser.add_argument("--mtu", type=int, default=1472)
    arguments = parser.parse_args()
    files = load(arguments.manifest)
    vehicle = Builder(files, arguments.mtu).build()
    texts = Cpp(vehicle, files, arguments.namespace).run()
    texts.update(artifacts(vehicle, arguments.namespace))
    written, removed = save(texts, arguments.out)
    print(f"ctrlgen: {arguments.namespace}: vehicle {vehicle.name}, {len(vehicle.nodes)} physical nodes, {len(texts)} files, {written} written, {removed} removed")


if __name__ == "__main__":
    main()
