#!/usr/bin/env python3
"""Check that the code the details pages quote is the code the repository holds, line for line and in order.

  python3 tools/claude/check_details.py                 docs/details/*.md, after a build
  python3 tools/claude/check_details.py <page.md> ...    the pages given

A YAML block names its file on its first line, as # src_demo/nodes/pyro/seq_sm.yaml, and must be in it. Any other block,
the generated C++ and the .dot among them, must be in some file under build/gen or src_demo/runtime. A line holding …
stands for what a page leaves out, and indentation is not compared.
"""
import glob
import os
import re
import sys


def lines(path):
    """A file's lines, each stripped."""
    with open(path) as file:
        return [line.strip() for line in file.read().splitlines()]


def missing(want, have):
    """The first line wanted that is not in what a file has after the lines before it, or None when every one is."""
    at = 0
    for line in want:
        while at < len(have) and have[at] != line:
            at += 1
        if at == len(have):
            return line
        at += 1
    return None


def main():
    root = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
    pages = sys.argv[1:] or sorted(glob.glob(os.path.join(root, "docs", "details", "*.md")))
    sources = [path for pattern in ("build/gen/**/*.h", "build/gen/**/*.dot", "src_demo/runtime/*.h") for path in glob.glob(os.path.join(root, pattern), recursive=True)]
    if not any("build/gen" in i for i in sources):
        sys.exit("check_details.py: nothing under build/gen; run ./build.sh first")
    known = {path: lines(path) for path in sources}

    wrong = []
    for page in pages:
        with open(page) as file:
            blocks = re.findall(r"```(\w+)\n(.*?)```", file.read(), re.S)
        for number, (language, body) in enumerate(blocks, 1):
            raw = body.splitlines()
            want = [line.strip() for line in raw if line.strip() and "…" not in line]
            where = f"{os.path.relpath(page, root)} block {number}"
            if language == "yaml":
                quoted = os.path.join(root, raw[0].lstrip("# ").strip())
                if not os.path.isfile(quoted):
                    wrong.append(f"{where}: no file {os.path.relpath(quoted, root)}")
                    continue
                line = missing(want[1:], lines(quoted))
                if line is not None:
                    wrong.append(f"{where}: {os.path.relpath(quoted, root)} has no {line!r} there")
            elif not any(missing(want, have) is None for have in known.values()):
                first = min((missing(want, have) for have in known.values()), key=lambda i: want.index(i))
                wrong.append(f"{where}: no file holds its lines in order, from {first!r} on")
    if wrong:
        sys.exit("\n".join(wrong))
    print(f"details: every quoted line is in its file, {len(pages)} pages")


if __name__ == "__main__":
    main()
