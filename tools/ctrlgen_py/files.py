"""Finds a vehicle's files: the manifest and every YAML file it leads to, each read as plain lists, maps and text."""
import os

import yaml

KINDS = ("svc", "manifest", "const", "type", "enum", "node", "task", "telem", "share", "devices", "commands", "sm", "block", "alarms")
WHOLE = ("commands", "alarms")
IMPORTABLE = ("svc", "const", "type", "enum", "node", "task")
ENTRIES = {"commands": "commands", "alarms": "alarms", "telemetry": "telem", "share_tx": "share", "share_rx": "share", "machine": "sm", "block": "block"}


class File:
    """One file of the model: its path under the model's folder, its kind, its name, the node that owns it and what it says."""

    def __init__(self, path, model):
        base = os.path.basename(path)
        self.path = path
        self.kind = kind_of(base)
        self.owner = owner_of(path)
        self.name = base[:-len(".yaml")] if self.kind in WHOLE else base[:-len(f"_{self.kind}.yaml")]
        self.model = model


class Files:
    """Every file of a model by its path, in the order found, and the file each name in one leads to."""

    def __init__(self):
        self.by_path = {}
        self.links = {}

    def find(self, source, kind, name):
        """Returns the file a name in another file leads to."""
        return self.by_path.get(self.links.get((source.path, kind, name)))

    def of(self, kind):
        """Returns the files of one kind."""
        return [file for file in self.by_path.values() if file.kind == kind]


def items(value):
    """Returns a list as written, and one thing written alone as a list of it."""
    return value if isinstance(value, list) else [value] if value else []


def pairs(value):
    """Returns a map's names and values in the order written."""
    return list(value.items()) if isinstance(value, dict) else []


def dispatch(model):
    """Returns a dispatch list's entries: each one's key, the kind and name of the file it runs, and the entry."""
    result = []
    for entry in items(model.get("dispatch")):
        key = next(key for key in ENTRIES if key in entry)
        named = entry[key]
        result.append((key, ENTRIES[key], named["share"] if ENTRIES[key] == "share" else named, entry))
    return result


def kind_of(name):
    """Returns the kind a file's name ends with."""
    kind = name[:-len(".yaml")].rpartition("_")
    return kind[2] if name.endswith(".yaml") and kind[0] and kind[2] in KINDS else None


def owner_of(path):
    """Returns the node a file belongs to: the one whose folder it is in, or the one it describes."""
    parts = path.split("/")
    if len(parts) >= 3 and parts[0] == "nodes":
        return parts[1]
    return parts[-1][:-len("_node.yaml")] if kind_of(parts[-1]) == "node" else None


def candidates(kind, name, node):
    """Returns the paths a file of a kind may have, a node's own folders first."""
    file = f"{name}.yaml" if kind in WHOLE else f"{name}_{kind}.yaml"
    if kind == "node":
        return [f"nodes/{name}/{file}", f"node/{file}"]
    folders = ["blocks" if kind == "block" else kind] + (["imports"] if kind in IMPORTABLE else [])
    return [f"nodes/{node}/{folder}/{file}" for folder in folders if node] + [f"{folder}/{file}" for folder in folders]


def references(file, root):
    """Yields what a file names: the path each is looked for from, its kind and its name."""
    model = file.model
    for name in items(model.get("imports")):
        yield file.path, name.rpartition("_")[2], name.rpartition("_")[0]
    if file.kind == "manifest":
        for entry in items(model.get("nodes")):
            yield file.path, "node", entry["node"]
            node = next((path for path in candidates("node", entry["node"], None) if os.path.exists(os.path.join(root, path))), None)
            for _, kind, name, _ in dispatch(entry) if node else []:
                yield node, kind, name
    if file.kind == "node":
        for task in items(model.get("tasks")):
            yield file.path, "task", task
        yield file.path, "block", "Mux"
    if file.kind in ("node", "task"):
        for _, kind, name, _ in dispatch(model):
            yield file.path, kind, name
    if file.kind in ("telem", "share", "devices"):
        for device in items(model.get("devices")):
            if "include" in device:
                yield file.path, "devices", device["include"]


def block_files(root):
    """Returns every block's file by the block's name: the shared ones, then each node's own."""
    folders = ["blocks"]
    if os.path.isdir(os.path.join(root, "nodes")):
        folders += [f"nodes/{node}/blocks" for node in os.listdir(os.path.join(root, "nodes"))]
    paths = []
    for folder in folders:
        for at, _, names in os.walk(os.path.join(root, folder)):
            paths += [os.path.relpath(os.path.join(at, name), root).replace(os.sep, "/") for name in names if name.endswith("_block.yaml")]
    blocks = {}
    for path in sorted(paths):
        blocks.setdefault(os.path.basename(path)[:-len("_block.yaml")], []).append(path)
    return blocks


def load(manifest):
    """Returns every file a manifest leads to."""
    root = os.path.dirname(os.path.abspath(manifest))
    blocks = block_files(root)
    files = Files()
    queue = [os.path.basename(manifest)]
    seen = set(queue)
    while queue:
        path = queue.pop(0)
        with open(os.path.join(root, path), encoding="utf-8") as text:
            file = files.by_path[path] = File(path, yaml.load(text, Loader=yaml.BaseLoader) or {})
        for source, kind, name in references(file, root):
            owner = owner_of(source)
            if kind == "block":
                found = [i for i in blocks.get(name, []) if not i.startswith("nodes/") or owner and i.startswith(f"nodes/{owner}/")]
            else:
                found = [i for i in candidates(kind, name, owner) if os.path.exists(os.path.join(root, i))]
            if not found:
                continue
            files.links[source, kind, name] = found[0]
            if found[0] not in seen:
                seen.add(found[0])
                queue.append(found[0])
    return files
