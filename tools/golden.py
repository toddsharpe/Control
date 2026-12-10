#!/usr/bin/env python3
"""Check a tree ctrlgen wrote against the golden list, as sha256sum -c does, on any platform.

  python3 tools/golden.py build/gen          every file the list names, under build/gen

The list is tools/ctrlgen.tests/golden.sha256: each file the demo and the test model generate, by its SHA-256.
"""
import hashlib
import os
import sys


def main():
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    wrong = []
    with open(os.path.join(root, "tools", "ctrlgen.tests", "golden.sha256")) as lines:
        for line in filter(None, (i.rstrip("\n") for i in lines)):
            digest, path = line.split("  ", 1)
            try:
                with open(os.path.join(sys.argv[1], path), "rb") as file:
                    if hashlib.sha256(file.read()).hexdigest() != digest:
                        wrong.append(f"changed: {path}")
            except FileNotFoundError:
                wrong.append(f"missing: {path}")
    if wrong:
        sys.exit("\n".join(wrong))
    print(f"golden: every file matches under {sys.argv[1]}")


if __name__ == "__main__":
    main()
