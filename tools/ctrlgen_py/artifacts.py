"""Writes what a reader wants of a vehicle: each node's fields, blocks, commands and graphs, and what each link carries."""
import math

from model import BANNER, BOOL, Record, real


def artifacts(vehicle, ns):
    """Returns every artifact's text by its path."""
    files = {}
    every = [(i, f"{ns}/{node.name}" + (f"/{i.name}" if i is not node else "")) for node in vehicle.nodes for i in [node] + node.tasks]
    for node, folder in every:
        for block in node.blocks:
            if block.kind == "machine":
                files[f"{folder}/{block.name}.dot"] = diagram(block.machine)
            if block.kind == "commands":
                files[f"{folder}/node_commands.txt"] = commands(block)
        files[f"{folder}/node_graph.dot"] = graph(node)
        files[f"{folder}/node_state.txt"] = state(node)
        files[f"{folder}/node_blocks.txt"] = blocks(node)
    budget = ""
    for service in vehicle.services:
        if service.limit is None:
            continue
        sends = [(node.name, block) for node, _ in every for block in node.blocks if block.kind == "send" and block.service is service]
        frames = [(name, frame, frame.size * 8.0 * 1e9 / frame.period) for name, block in sends for frame in block.message.frames]
        budget += f"{service.name}: {rounded(sum(bits for _, _, bits in frames))} bit/s{f' of {service.limit}' if service.limit > 0 else ''}\n"
        for name, frame, bits in frames:
            budget += f"\t{name}.{frame.name}: {frame.size} bytes every {frame.period} ns, {rounded(bits)} bit/s\n"
    if budget:
        files[f"{ns}/budget.txt"] = f"{BANNER}\n{budget}"
    return files


def rounded(value):
    """Returns a real number as the nearest whole one, a half going up."""
    return math.floor(value + 0.5)


def kind(block):
    """Returns what a block is, as its node's dispatch says it."""
    if block.kind == "defined":
        return f"block {block.instance.definition.name}"
    if block.kind == "mux":
        return f"block {block.definition.name}"
    if block.kind == "receive":
        return f"share_rx {block.message.name} from {block.peer}"
    if block.kind == "send":
        return f"share_tx {block.message.name} to {block.peer}" if block.peer else f"telemetry {block.message.name}"
    return block.kind


def shown(value, type):
    """Returns a value as a model writes it."""
    if isinstance(value, bool):
        return "true" if value else "false"
    if isinstance(value, float):
        return real(value)
    return type.enum.members[value] if type.enum else str(value)


def ports(bindings):
    """Returns a block's ports as a reader sees them: what each is bound to, its type, its name in the block and its field."""
    result = []
    for binding in bindings:
        if binding.items is not None:
            for index, item in enumerate(binding.items):
                result += ports([Record(**{**vars(item), "local": f"{binding.local}[{index}]"})])
        elif binding.constant is not None:
            value = ", ".join(shown(i, binding.type) for i in binding.constant)
            result.append(Record(name=f"= [{value}]" if binding.type.is_array else f"= {value}", type=binding.type, local=binding.local, field=None))
        else:
            name = binding.field + "".join(f"[{i}]" for i in binding.indices)
            result.append(Record(name=name, type=binding.type, local=binding.local, field=binding.field))
    return result


def inputs(block):
    """Returns the ports a block reads, the fields that gate it after them."""
    read = block.inputs
    if block.kind == "send":
        names = ["CycleTime"] + [device.name for device in block.message.devices]
        read = [i for i in read if i.local in names]
    result = ports(read)
    return result + [Record(name=gate, type=BOOL, local="gate", field=gate) for gate in block.gates if not any(i.field == gate for i in result)]


def written(block):
    """Returns the ports a block writes: those that are its own state, then its outputs."""
    every = ports(block.outputs)
    count = len(every)
    if block.kind == "defined":
        first, last = count - len(block.instance.resolved.state), count
    elif block.kind == "machine":
        first, last = 0, 5
    elif block.kind == "alarms":
        first, last = len(block.alarms), count - len(block.values)
    elif block.kind in ("receive", "commands"):
        kept = [i.local == "Rejected" or i.local.startswith("Receipt.") for i in every]
        return [i for i, own in zip(every, kept) if own], [i for i, own in zip(every, kept) if not own]
    else:
        first, last = 0, 0
    return every[first:last], every[:first] + every[last:]


def state(node):
    """Returns a node's fields and their types."""
    width = max([len(field.name) for field in node.fields], default=0)
    return f"{BANNER}\n" + "".join(f"{field.name.ljust(width)}  {field.type.schema}\n" for field in node.fields)


def commands(block):
    """Returns the commands a node takes and the service they come on."""
    service = block.service
    text = f"{BANNER}\n{service.name} {'.'.join(map(str, service.address))}:{service.port}\n"
    width = max([len(command.name) for command in block.commands], default=0)
    for command in block.commands:
        members = f"  {' '.join(command.type.enum.members)}" if command.type.enum else ""
        text += f"{command.name.ljust(width)}  {command.type.primitive}{members}\n"
    return text


def blocks(node):
    """Returns a node's blocks in the order they run, each with what it reads, holds and writes."""
    listed = [(block, [("inputs", inputs(block)), ("state", written(block)[0]), ("outputs", written(block)[1])]) for block in node.blocks]
    every = [port for _, groups in listed for _, group in groups for port in group]
    names = max([len(port.name) for port in every], default=0)
    types = max([len(port.type.schema) for port in every], default=0)
    text = f"{BANNER}\n"
    for block, groups in listed:
        text += f"{block.name}: {kind(block)}\n"
        for title, group in groups:
            text += f"\t{title}\n"
            for port in group:
                type = port.type.schema if port.local == port.name else f"{port.type.schema.ljust(types)}  {port.local}"
                text += f"\t\t{port.name.ljust(names)}  {type}\n"
    return text


def graph(node):
    """Returns a node's blocks as a graph: an edge for the fields one block reads of another, and for each frame in or out."""
    writers = {}
    for index, block in enumerate(node.blocks):
        for port in ports(block.outputs):
            if port.field is not None:
                writers.setdefault(port.field, index)
    text = f"{BANNER}\ndigraph {node.name}\n{{\n\trankdir=LR;\n\tnode [shape=box];\n"
    outside = {}
    links = ""
    for block in node.blocks:
        text += f"\t{block.name} [shape=ellipse];\n" if block.kind == "mux" else f"\t{block.name};\n"
        if block.kind == "send":
            name = block.peer or block.service.name
            outside[f"to_{name}"] = name
            links += f"\t{block.name} -> to_{name} [label=\"{block.message.name}\"];\n"
        elif block.kind in ("commands", "receive"):
            name, label = ("operator", block.service.name) if block.kind == "commands" else (block.peer, block.message.name)
            outside[f"from_{name}"] = name
            links += f"\tfrom_{name} -> {block.name} [label=\"{label}\"];\n"
    for id, name in outside.items():
        text += f"\t{id} [label=\"{name}\", shape=plaintext];\n"
    for index, block in enumerate(node.blocks):
        read = {}
        for port in inputs(block):
            if port.field in writers and writers[port.field] != index:
                read.setdefault(writers[port.field], {})[port.field] = None
        for writer in sorted(read):
            style = ", style=dashed" if writer > index else ""
            text += f"\t{node.blocks[writer].name} -> {block.name} [label=\"{'\\n'.join(read[writer])}\"{style}];\n"
    return text + links + "}\n"


def diagram(machine):
    """Returns a state machine as a graph: its states, and an edge for each transition with what raises its command."""
    text = f"{BANNER}\ndigraph {machine.name}\n{{\n"
    for state in machine.states:
        text += f"\t{state.name} [label=\"{state.name}{'\\n' + state.phase if state.phase else ''}\"];\n"
    for state in machine.states:
        for command, target in state.transitions:
            trigger = next((i for i in machine.triggers if i.command == command), None)
            when = ""
            if trigger and trigger.conditions:
                when = "\\n" + ("\\nor " if trigger.any else "\\n").join(f"{i.field} {i.op} {i.written}" for i in trigger.conditions)
            text += f"\t{state.name} -> {target} [label=\"{command}{when}\"];\n"
    return text + "}\n"
