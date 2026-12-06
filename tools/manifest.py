#!/usr/bin/env python3
"""Write the UBuild files that build a vehicle: an exe per node its manifest lists, each node fixed when it builds.

  python3 tools/manifest.py                   write them from build/gen/demo/model.json
  python3 tools/manifest.py --check           change nothing, and fail naming what differs

ctrlgen writes model.json from the manifest, naming each node by its type and its place among that type's, as motor1.
From it this writes exes/<Platform>/<Vehicle>/<node>_exe.json for each node, extending exes/<Platform>/<Vehicle>_exe.json
and naming ctrlgen's <namespace, lowercased>/<node>/Program.h as the node's program. It removes the recipe of a node the manifest
no longer lists, and rewrites the Exes list of the <Vehicle> project in Env_build.json. build.sh runs it before UBuild,
so a build builds the manifest's nodes; the files are kept in the repository so UBuild alone builds them too.
"""
import argparse
import json
import os
import re
import sys

MARK = "Written by tools/manifest.py"


def recipe(platform, vehicle, generated, node):
    """One node's recipe: the vehicle's shared one, with the node's program, under the model's generated folder, named."""
    return (
        "{\n"
        f"\t# {MARK} from the {vehicle} manifest; change the manifest, not this file.\n"
        f'\t"Name": "{node}",\n'
        f'\t"Extends": "{platform}/{vehicle}",\n'
        f'\t"Defines": [ "CONTROL_PROGRAM=\\"{generated}/{node}/Program.h\\"" ]\n'
        "}\n"
    )


def with_exes(env, platform, vehicle, toolchain, nodes):
    """Env_build.json's text with the vehicle project's Exes list holding one entry per node, or None when it has no such project."""
    pattern = re.compile(r'("Name":\s*"' + re.escape(vehicle) + r'",\s*\n(\s*)"Exes":\s*\[)(.*?)(\n\s*\])', re.S)
    match = pattern.search(env)
    if match is None:
        return None
    indent = match.group(2) + "\t"
    entries = ",\n".join(f'{indent}{{ "Name": "{platform}/{vehicle}/{node}", "Toolchain": "{toolchain}" }}' for node in nodes)
    return env[:match.start(3)] + ("\n" + entries if entries else "") + env[match.end(3):]


def main():
    root = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
    parser = argparse.ArgumentParser(description="write the UBuild files that build each node of a vehicle")
    parser.add_argument("--model", default=os.path.join(root, "build", "gen", "demo", "model.json"), help="the model.json ctrlgen wrote")
    parser.add_argument("--platform", default="Linux", help="the platform whose exes these are")
    parser.add_argument("--toolchain", default="Host", help="the toolchain the exes build with")
    parser.add_argument("--check", action="store_true", help="change nothing, and fail when anything would change")
    args = parser.parse_args()

    # Step 1: Read the vehicle the manifest lists; a model without one builds no node exes.
    with open(args.model) as f:
        model = json.load(f)
    vehicle = model.get("vehicle")
    if vehicle is None:
        return 0
    name, nodes, folder_name = vehicle["name"], vehicle["nodes"], model["namespace"].lower()

    base = os.path.join(root, "exes", args.platform, f"{name}_exe.json")
    if not os.path.isfile(base):
        print(f"manifest.py: no {os.path.relpath(base, root)}, the recipe every node of {name} extends", file=sys.stderr)
        return 1

    # Step 2: Work out every file as it should be: a recipe per node, none for a node the manifest dropped, and the project's list.
    folder = os.path.join(root, "exes", args.platform, name)
    wanted = {os.path.join(folder, f"{node}_exe.json"): recipe(args.platform, name, folder_name, node) for node in nodes}
    stale = []
    if os.path.isdir(folder):
        for file in sorted(os.listdir(folder)):
            path = os.path.join(folder, file)
            if file.endswith("_exe.json") and path not in wanted and MARK in open(path).read():
                stale.append(path)

    env_path = os.path.join(root, "Env_build.json")
    env = open(env_path).read()
    new_env = with_exes(env, args.platform, name, args.toolchain, nodes)
    if new_env is None:
        print(f'manifest.py: Env_build.json has no project named "{name}" with an "Exes" list; add one, which this then fills:', file=sys.stderr)
        print(f'\t\t{{\n\t\t\t"Name": "{name}",\n\t\t\t"Exes": [\n\t\t\t]\n\t\t}}', file=sys.stderr)
        return 1

    changes = [path for path, text in wanted.items() if not os.path.isfile(path) or open(path).read() != text]
    if new_env != env:
        changes.append(env_path)

    # Step 3: Report what differs when checking, or write it.
    if args.check:
        for path in changes + stale:
            print(f"manifest.py: {os.path.relpath(path, root)} differs from the {name} manifest", file=sys.stderr)
        return 1 if changes or stale else 0

    os.makedirs(folder, exist_ok=True)
    for path in changes:
        with open(path, "w") as f:
            f.write(new_env if path == env_path else wanted[path])
    for path in stale:
        os.remove(path)
    for path in changes + stale:
        print(f"manifest.py: {'removed' if path in stale else 'wrote'} {os.path.relpath(path, root)}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
