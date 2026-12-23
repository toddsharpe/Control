#!/usr/bin/env python3
"""Check a tree ctrlgen wrote against the files the generator's tests pin, byte for byte, on any platform.

  python3 tools/golden.py build/check        every pinned file, under build/check

The pinned files are tools/ctrlgen.tests/target/demo: part of what tools/ctrlgen.tests/target/model generates into the
namespace demo, which the tests hold ctrlgen to.
"""
import os
import sys


def main():
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    target = os.path.join(root, "tools", "ctrlgen.tests", "target")
    wrong = []
    count = 0
    for folder, _, names in os.walk(os.path.join(target, "demo")):
        for name in sorted(names):
            pinned = os.path.join(folder, name)
            path = os.path.relpath(pinned, target).replace(os.sep, "/")
            count += 1
            try:
                with open(pinned, "rb") as expected, open(os.path.join(sys.argv[1], path), "rb") as actual:
                    if expected.read() != actual.read():
                        wrong.append(f"changed: {path}")
            except FileNotFoundError:
                wrong.append(f"missing: {path}")
    if count == 0:
        sys.exit(f"no pinned files under {target}")
    if wrong:
        sys.exit("\n".join(sorted(wrong)))
    print(f"golden: all {count} pinned files match under {sys.argv[1]}")


if __name__ == "__main__":
    main()
