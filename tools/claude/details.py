#!/usr/bin/env python3
"""Write the details pages, docs/details/*.md, from the demo's YAML and the C++ a build generates from it.

  python3 tools/claude/details.py          after ./build.sh

Each page is pyro1's: its seq machine, its pyro_telemetry, and its init and dispatch. The text around the code is kept
here; the code is cut from the files themselves, so a rename only needs this run again.
"""
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
GEN = os.path.join(ROOT, "build", "gen", "demo")
INTRO = "The C++ comes from `build/gen/demo` after `./build.sh`, with its dox comments left out."


def read(path):
    with open(os.path.join(ROOT, path) if not os.path.isabs(path) else path) as file:
        return file.read().splitlines()


def gen(path):
    return read(os.path.join(GEN, path))


def strip_dox(lines):
    """The lines without their Doxygen blocks."""
    out, inside = [], False
    for line in lines:
        if line.strip().startswith("/**"):
            inside = True
        if not inside:
            out.append(line)
        if inside and line.strip().endswith("*/"):
            inside = False
    return out


def indent(line):
    return len(line) - len(line.lstrip("\t"))


def block(lines, start):
    """The lines from the first that starts with start, stripped, to the brace closing it, without dox, dedented to it."""
    lines = strip_dox(lines)
    at = next(i for i, line in enumerate(lines) if line.strip().startswith(start))
    depth, end = indent(lines[at]), None
    for i in range(at + 1, len(lines)):
        if lines[i].strip().startswith("}") and indent(lines[i]) == depth:
            end = i
            break
    return [line[depth:] for line in lines[at:end + 1]]


def line(lines, start):
    """The first line that starts with start, stripped."""
    return next(i.strip() for i in lines if i.strip().startswith(start))


def without(lines, start, note):
    """A block's lines with the inner block starting with start, and a blank after it, put as one note at its indent."""
    at = next(i for i, l in enumerate(lines) if l.strip().startswith(start))
    depth = indent(lines[at])
    end = next(i for i in range(at + 1, len(lines)) if lines[i].strip().startswith("}") and indent(lines[i]) == depth)
    if end + 1 < len(lines) and not lines[end + 1].strip():
        end += 1
    if at > 0 and lines[at - 1].strip().startswith("template"):
        at -= 1
    return lines[:at] + ["\t" * depth + f"// … {note}"] + lines[end + 1:]


def yaml(path, drop_comment=True):
    lines = read(path)
    if drop_comment and lines and lines[0].startswith("#"):
        lines = lines[1:]
    return [f"# {path}"] + lines


def fence(language, lines):
    return f"```{language}\n" + "\n".join(lines) + "\n```"


def page(name, parts):
    with open(os.path.join(ROOT, "docs", "details", name), "w") as file:
        file.write("\n\n".join(parts) + "\n")


def state_machine():
    machine = block(gen("pyro1/Machines.h"), "struct seq")
    run = block(gen("pyro1/Node.h"), "static void Run(")
    page("StateMachine.md", [
        "# A state machine",
        f"This page shows pyro1's `seq` machine, from its YAML to the C++ ctrlgen writes for it. {INTRO} [StateMachines.md](../StateMachines.md) has the rules.",
        "## The model",
        fence("yaml", yaml("src_demo/nodes/pyro/sm/seq_sm.yaml")),
        fence("yaml", ["# src_demo/nodes/pyro/pyro_node.yaml", line(read("src_demo/nodes/pyro/pyro_node.yaml"), "period:"), "dispatch:", "  - machine: seq", "  # …"]),
        "## Its enums: `pyro/Types.h`",
        fence("cpp", block(gen("pyro/Types.h"), "enum class seq_State") + [""] + block(gen("pyro/Types.h"), "enum class seq_Command")),
        "## Its fields: `pyro1/State.h`",
        "The machine keeps its state and outputs in the node's `Inputs`:",
        fence("cpp", block(gen("pyro1/State.h"), "struct seq_t")),
        "## The machine: `pyro1/Machines.h`",
        "At a 20 ms period, `time: 500_000_000` is tick 25. seq has no phases, so the code has no step 3.",
        fence("cpp", machine),
        "## Binding: `pyro1/Calcs.h`",
        "The node's `Views` binds the machine's views to its fields once, at compile time:",
        fence("cpp", [line(gen("pyro1/Calcs.h"), "seq_in{"), line(gen("pyro1/Calcs.h"), "seq_out{")]),
        "## Running: `pyro1/Node.h`",
        "The machine runs where the node's dispatch lists it:",
        fence("cpp", run[:2] + ["\t// …", next(i for i in run if "seq::Run(" in i), "\t// …", "}"]),
        "## The drawing: `pyro1/seq.dot`",
        fence("dot", gen("pyro1/seq.dot")),
    ])


def telemetry():
    header = strip_dox(gen("message/pyro_telemetry.h"))
    constants = [line(header, f"static constexpr {i}") for i in ("const char* NAME", "const char* SCHEMA_TEXT")]
    rest = [line(header, f"static constexpr {i}") for i in ("Control::hash_t HASH", "uint16_t FRAGMENTS", "size_t SIZE", "Control::nano_t PERIOD", "Control::nano_t PHASE")]
    message = ["struct pyro_telemetry", "{"] + ["\t" + i for i in constants] + ["\tstatic constexpr uint8_t SCHEMA[] = {", "\t\t// … the schema text, DEFLATE'd", "\t};"] + ["\t" + i for i in rest]
    message += ["", "\t// … Payload, for whatever reads the frame", ""] + ["\t" + i for i in block(header, "struct Inputs")] + ["", "\t// … Outputs, for a node that receives it", "};"]
    specs = gen("pyro1/Specs.h")
    messages = gen("pyro1/Messages.h")
    send = [line(messages, "template <Control::Transport T_transport>")] + block(messages, "void Sendpyro_telemetry(")
    node = gen("pyro1/Node.h")
    page("Telemetry.md", [
        "# A telemetry sender",
        f"This page shows pyro1 sending `pyro_telemetry`, from its YAML to the C++ ctrlgen writes for it. {INTRO} [Frames.md](../Frames.md) has the frame's layout.",
        "## The model",
        fence("yaml", yaml("src_demo/nodes/pyro/telem/pyro_telemetry_telem.yaml")),
        fence("yaml", ["# src_demo/imports/rocket_const.yaml", "constants:", "  # …", "  " + line(read("src_demo/imports/rocket_const.yaml"), "TelemetryPeriod:")]),
        fence("yaml", ["# src_demo/svc/services_svc.yaml", "services:", "  " + line(read("src_demo/svc/services_svc.yaml"), "- { name: telem_general,")]),
        fence("yaml", ["# src_demo/nodes/pyro/pyro_node.yaml", line(read("src_demo/nodes/pyro/pyro_node.yaml"), "period:"), "dispatch:", "  # …", "  " + line(read("src_demo/nodes/pyro/pyro_node.yaml"), "- telemetry: pyro_telemetry")]),
        "## The message: `message/pyro_telemetry.h`",
        "This header is the same whichever node sends the message:",
        fence("cpp", message),
        "## pyro1's spec: `pyro1/Specs.h`",
        "The divider is the message's 100 ms over the node's 20 ms:",
        fence("cpp", [line(specs, "inline constexpr Control::node_name_t NODE_NAME"), "", line(specs, "inline constexpr std::array<size_t, 2> SENDS"), ""] + block(specs, "struct pyro_telemetry")),
        "## Binding: `pyro1/Calcs.h`",
        "The node's `Views` binds each device to pyro1's field of the same name:",
        fence("cpp", [line(gen("pyro1/Calcs.h"), "pyro_telemetry_in{")]),
        "## Packing and sending: `pyro1/Messages.h`",
        "The payload starts after the 52-byte header:",
        fence("cpp", [i.strip() for i in messages if i.strip().startswith("static_assert")] + [""] + block(messages, "inline void Packpyro_telemetry(") + [""] + send),
        "## Sending: `pyro1/Node.h`",
        "The send is a step of pyro1's dispatch, where its file lists it:",
        fence("cpp", [line(node, "template <Control::Transport T_transport, typename T_links>")] + block(node, "static void Run(")),
    ])


def node():
    manifest = read("src_demo/rocket_manifest.yaml")
    at = next(i for i, l in enumerate(manifest) if l.strip() == "- node: pyro")
    entry = [manifest[at]] + [l for l in manifest[at + 1:at + 10] if l.startswith("    ")][:3]
    state = gen("pyro1/State.h")
    calcs = gen("pyro1/Calcs.h")
    views = block(calcs, "struct Views")
    taken = [i for i, l in enumerate(views) if l.strip().startswith(("pyro_telemetry_in{", "pyro_to_fc_in{", "fc1_fc_to_pyro_out{"))]
    views = views[:taken[0]] + ["\t\t// … the messages' views"] + [l for i, l in enumerate(views) if i > taken[0] and i not in taken]
    functions = []
    for start in ("inline void RunBoardRead(", "inline void RunLatch(", "inline void InitBoardWrite(", "inline void RunBoardWrite("):
        functions += [""] + block(calcs, start)
    messages = gen("pyro1/Messages.h")
    struct = block(gen("pyro1/Node.h"), "struct Node")
    struct = without(struct, "static Control::rx_e Receive(", "Receive")
    struct = [l for i, l in enumerate(struct) if not (l.strip() == "" and i + 1 < len(struct) and struct[i + 1].strip() == "};")]
    runtime = read("src_demo/runtime/Node.h")
    constructor = block(runtime, "explicit Node(")
    statics = [line(runtime, f"static inline constinit {i}") for i in ("state_t state", "inputs_t inputs", "const views_t views")]
    cycle = ["void Cycle(const nano_t now)", "{", "\t// … cycle figures, then each waiting frame through T_node::Receive", "\t" + line(runtime, "T_node::Run("), "\tcycle++;", "}"]
    page("Node.md", [
        "# A node's init and dispatch",
        f"This page shows how pyro1 starts and runs its dispatch, from its YAML to the C++ ctrlgen writes for it. {INTRO} [Runtime.md](../Runtime.md) has the cycle.",
        "## The model",
        fence("yaml", yaml("src_demo/nodes/pyro/pyro_node.yaml")),
        fence("yaml", ["# src_demo/rocket_manifest.yaml", "nodes:", "  # …"] + entry),
        fence("yaml", yaml("src_demo/nodes/pyro/calc/BoardRead_calc.yaml")),
        fence("yaml", yaml("src_demo/nodes/pyro/calc/Latch_calc.yaml")),
        fence("yaml", yaml("src_demo/nodes/pyro/calc/BoardWrite_calc.yaml")),
        "## Fields: `pyro1/State.h`",
        "`State` holds what the node's calcs write. `Inputs` holds what generated code and the runtime write:",
        fence("cpp", block(state, "struct State") + [""] + block(state, "struct Inputs")),
        "## The calcs: `calc/Latch.h`, `calc/BoardWrite.h`",
        "A calc's ports keep the calc's own names, so one `Run` serves every instance:",
        fence("cpp", block(gen("calc/Latch.h"), "struct Latch")),
        fence("cpp", block(gen("calc/BoardWrite.h"), "struct BoardWrite")),
        "## Binding: `pyro1/Calcs.h`",
        "`Views` wires each port to a field of pyro1. A port with no `bind` takes the field of its own name, as `Latch_in`'s `seq.igniter.fire` does:",
        fence("cpp", block(calcs, "struct Memory") + [""] + views + functions),
        "## Init and dispatch: `pyro1/Node.h`",
        "`Init` starts each calc instance. `Run` runs the dispatch in its order, taking `fc_to_pyro` first and sending last:",
        fence("cpp", struct),
        "## Taking a share: `pyro1/Messages.h`",
        "A frame that comes is held in the `Inbox` until the step taking it copies it into pyro1's fields:",
        fence("cpp", block(messages, "struct Inbox") + [""] + block(messages, "inline void Unpackfc_to_pyro(") + [""] + block(messages, "inline void Takefc1_fc_to_pyro(")),
        "## Where they run: `src_demo/runtime/Node.h`",
        "This part is hand-written, not generated. `Control::Node<demo::pyro1::Node, …>` binds the views as the program compiles, calls `Init` once, then calls `Run` every cycle:",
        fence("cpp", constructor + [""] + cycle + [""] + statics),
    ])


def main():
    if not os.path.isdir(GEN):
        sys.exit("details.py: nothing under build/gen/demo; run ./build.sh first")
    state_machine()
    telemetry()
    node()
    print("details: wrote docs/details/StateMachine.md, Telemetry.md and Node.md")


if __name__ == "__main__":
    main()
