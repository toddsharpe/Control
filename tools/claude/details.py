#!/usr/bin/env python3
"""Write the details pages, docs/details/*.md, from the demo's YAML, the data a build generates from it and the runtime running it.

  python3 tools/claude/details.py          after ./build.sh

Each page is pyro1's: its seq machine, its pyro_telemetry, and its init and dispatch. The text around the code is kept
here; the code is cut from the files themselves, generated and hand-written, so a rename only needs this run again.
"""
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
GEN = os.path.join(ROOT, "build", "gen", "demo")
INTRO = "The generated C++ comes from `build/gen/demo` after `./build.sh` and is data alone, which the templates of `src_demo/runtime` turn into code as the program compiles; both are shown with their dox comments left out."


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


def alias(lines, start):
    """The lines of the alias that starts with start, stripped, to the line closing its list, without dox, dedented to it."""
    lines = strip_dox(lines)
    at = next(i for i, line in enumerate(lines) if line.strip().startswith(start))
    depth = indent(lines[at])
    end = at if lines[at].rstrip().endswith(";") else next(i for i in range(at + 1, len(lines)) if lines[i].strip() == ">;" and indent(lines[i]) == depth)
    return [line[depth:] for line in lines[at:end + 1]]


def only(lines, keep):
    """A list's lines with each run of entries that keep refuses put as one … at their indent."""
    out = [lines[0]]
    for entry in lines[1:-1]:
        if keep(entry):
            out.append(entry)
        elif "…" not in out[-1]:
            out.append("\t" * indent(entry) + "// …")
    return out + [lines[-1]]


def types(text):
    """How many types a Control::Types list on a line names."""
    inner = text[text.index("Control::Types<") + len("Control::Types<"):text.rindex(">>")]
    depth, count = 0, 1 if inner.strip() else 0
    for char in inner:
        depth += char in "<[" and 1 or char in ">]" and -1 or 0
        count += char == "," and depth == 0
    return count


def references(view):
    """How many references the view of a type holds, as generated data declares the type."""
    names = view.strip(":").split("::")[1:]
    if view == "Control::cycle_view_t":
        return 3
    if names[0] == "Calc":
        return sum(1 for i in block(gen(f"calc/{names[1]}.h"), f"struct {names[2]}") if "&" in i or "Control::List" in i)
    if names[0] == "Message":
        return types(line(gen(f"message/{names[1]}.h"), f"using {names[2]} ="))
    if names[0] == "Command":
        return types(line(gen(f"command/{names[1]}.h"), f"using {names[2]} ="))
    if names[1] in ("Overrides", "Receiver"):
        return types(line(block(gen(f"{names[0]}/Calcs.h"), f"struct {names[1]}"), f"using {names[2]} ="))
    return types(line(block(gen(f"{names[0]}/Machines.h"), f"struct {names[1]}"), f"using {names[2]} ="))


def bound(node, wanted):
    """A node's Views with only the views wanted and the wires binding them, the rest left out."""
    views = block(gen(f"{node}/Calcs.h"), "struct Views")
    at = next(i for i, l in enumerate(views) if l.strip().startswith("using wires_t"))
    members = [l for l in views[2:at] if l.strip()]
    wires = views[at + 1:-2]
    keep, first = [], 0
    for member in members:
        view, name = member.strip().rstrip(";").rsplit(" ", 1)
        count = references(view)
        keep += [name in wanted] * count
        first += count
    if first != len(wires):
        sys.exit(f"details.py: {node}'s views hold {first} references and its wires_t lists {len(wires)}")
    kept = iter(keep)
    shown = only(["", *members, ""], lambda l: l.strip().rstrip(";").rsplit(" ", 1)[1] in wanted)[1:-1]
    return views[:2] + shown + [""] + only([views[at], *wires, views[-2]], lambda _: next(kept)) + [views[-1]]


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
    runtime = read("src_demo/runtime/Machine.h")
    run = alias(gen("pyro1/Node.h"), "using run_t")
    page("StateMachine.md", [
        "# A state machine",
        f"This page shows pyro1's `seq` machine, from its YAML to the data ctrlgen writes for it and the runtime stepping it. {INTRO} [StateMachines.md](../StateMachines.md) has the rules.",
        "## The model",
        fence("yaml", yaml("src_demo/nodes/pyro/sm/seq_sm.yaml")),
        fence("yaml", ["# src_demo/nodes/pyro/pyro_node.yaml", line(read("src_demo/nodes/pyro/pyro_node.yaml"), "period:"), "dispatch:", "  - machine: seq", "  # …"]),
        "## Its enums: `pyro/Types.h`",
        fence("cpp", block(gen("pyro/Types.h"), "enum class seq_State") + [""] + block(gen("pyro/Types.h"), "enum class seq_Command")),
        "## Its fields: `pyro1/State.h`",
        "The machine keeps its state and outputs in the node's `Inputs`:",
        fence("cpp", block(gen("pyro1/State.h"), "struct seq_t")),
        "## The machine: `pyro1/Machines.h`",
        "At a 20 ms period, `time: 500_000_000` is tick 25. A trigger names the field it compares, and an event the output it sets, by its place in the machine's views. seq has no phases, so every state's is `Control::NoPhase`.",
        fence("cpp", machine),
        "## Binding: `pyro1/Calcs.h`",
        "The node's `Views` holds the machine's views, and its `wires_t` lists the field each of their references is bound to, in order, once, at compile time:",
        fence("cpp", bound("pyro1", ("seq_in", "seq_out"))),
        "## Running: `pyro1/Node.h`",
        "The machine is a step where the node's dispatch lists it:",
        fence("cpp", only(run, lambda l: "Control::Machine<" in l)),
        "## Stepping: `src_demo/runtime/Machine.h`",
        "This part is hand-written, not generated. `Control::Machine<seq>` steps the machine a cycle from its `triggers_t` and `states_t`, each a fold over the list, so it compiles to the comparisons and assignments the lists name:",
        fence("cpp", block(runtime, "static void Run(const inputs_t& in, const outputs_t& out, const cycle_t& cycle)")),
        "## The drawing: `pyro1/seq.dot`",
        fence("dot", gen("pyro1/seq.dot")),
    ])


def telemetry():
    header = strip_dox(gen("message/pyro_telemetry.h"))
    constants = [line(header, f"static constexpr {i}") for i in ("const char* NAME", "const char* SCHEMA_TEXT")]
    rest = [line(header, f"static constexpr {i}") for i in ("Control::hash_t HASH", "uint16_t FRAGMENTS", "size_t SIZE", "Control::nano_t PERIOD", "Control::nano_t PHASE")]
    message = ["struct pyro_telemetry", "{"] + ["\t" + i for i in constants] + ["\tstatic constexpr uint8_t SCHEMA[] = {", "\t\t// … the schema text, DEFLATE'd", "\t};"] + ["\t" + i for i in rest]
    message += ["", "\t// … Payload, for whatever reads the frame", "", "\t" + line(header, "using Inputs ="), "", "\t// … Outputs, for a node that receives it", ""]
    message += ["\t" + i for i in alias(header, "using send_t")] + ["", "\t" + line(header, "using take_t"), "", "\t" + line(header, "using gates_t"), "};"]
    specs = gen("pyro1/Specs.h")
    messages = gen("pyro1/Messages.h")
    runtime = read("src_demo/runtime/Message.h")
    send = block(runtime, "struct Send")
    send = send[:2] + ["\t// … Due, whether it is the message's cycle and each of its gates is true", ""] + ["\t" + i for i in [line(runtime, "template <Transport T_transport>")] + block(runtime, "static void Run(const typename T_spec::Inputs& in, const port_t<T_transport>& port, const cycle_t& cycle)")] + ["", "\t// … Run on a triple buffer, for a share with a task", "};"]
    node = gen("pyro1/Node.h")
    page("Telemetry.md", [
        "# A telemetry sender",
        f"This page shows pyro1 sending `pyro_telemetry`, from its YAML to the data ctrlgen writes for it and the runtime sending it. {INTRO} [Frames.md](../Frames.md) has the frame's layout.",
        "## The model",
        fence("yaml", yaml("src_demo/nodes/pyro/telem/pyro_telemetry_telem.yaml")),
        fence("yaml", ["# src_demo/imports/rocket_const.yaml", "constants:", "  # …", "  " + line(read("src_demo/imports/rocket_const.yaml"), "TelemetryPeriod:")]),
        fence("yaml", ["# src_demo/svc/services_svc.yaml", "services:", "  " + line(read("src_demo/svc/services_svc.yaml"), "- { name: telem_general,")]),
        fence("yaml", ["# src_demo/nodes/pyro/pyro_node.yaml", line(read("src_demo/nodes/pyro/pyro_node.yaml"), "period:"), "dispatch:", "  # …", "  " + line(read("src_demo/nodes/pyro/pyro_node.yaml"), "- telemetry: pyro_telemetry")]),
        "## The message: `message/pyro_telemetry.h`",
        "This header is the same whichever node sends the message. Its `Inputs` is a reference per part, and its `send_t` says where each starts in the frame, after the 52-byte header, and where it is in the payload, its bools last, eight to a byte:",
        fence("cpp", message),
        "## pyro1's spec: `pyro1/Specs.h`",
        "The divider is the message's 100 ms over the node's 20 ms:",
        fence("cpp", [line(specs, "inline constexpr Control::node_name_t NODE_NAME"), "", line(specs, "inline constexpr std::array<size_t, 2> SENDS"), ""] + block(specs, "struct pyro_telemetry")),
        "## Binding: `pyro1/Calcs.h`",
        "The node's `Views` holds the message's view, and its `wires_t` binds each part to pyro1's field of the same name:",
        fence("cpp", bound("pyro1", ("pyro_telemetry_in",))),
        "## Checking: `pyro1/Messages.h`",
        "Each type pyro1 packs is checked to take the bytes ctrlgen counted:",
        fence("cpp", [i.strip() for i in messages if i.strip().startswith("static_assert")]),
        "## Sending: `pyro1/Node.h`",
        "The send is a step of pyro1's dispatch, where its file lists it, a calc of the runtime's on the message's view and the service it goes on:",
        fence("cpp", alias(node, "using run_t")),
        "## Packing and sending: `src_demo/runtime/Message.h`",
        "This part is hand-written, not generated. `Control::Send<pyro_telemetry>` packs the frame by the message's `send_t`, a `Control::Put` per part at its offset, and sends it on the cycles its divider meets:",
        fence("cpp", block(runtime, "inline void Pack(") + [""] + send),
    ])


def node():
    state = gen("pyro1/State.h")
    calcs = gen("pyro1/Calcs.h")
    messages = gen("pyro1/Messages.h")
    struct = block(gen("pyro1/Node.h"), "struct Node")
    receive = next(i for i, l in enumerate(struct) if l.strip().startswith("using receive_t"))
    struct = struct[:receive] + ["\t// … receive_t, a handler per service pyro1 listens on", "};"]
    runtime = read("src_demo/runtime/Node.h")
    dispatch = read("src_demo/runtime/Dispatch.h")
    message = read("src_demo/runtime/Message.h")
    constructor = block(runtime, "explicit Node(")
    statics = [line(runtime, f"static inline constinit {i}") for i in ("state_t state", "inputs_t inputs", "const Bound<views_t> views")]
    cycle = ["void Cycle(const nano_t now)", "{", "\t// … cycle figures, then each waiting frame through Dispatch<T_node>::Receive", "\t" + line(runtime, "Dispatch<T_node>::Run("), "\tcycle++;", "}"]
    step = block(dispatch, "struct Step")
    step = [line(dispatch, "template <class T_calc, auto... ENDS>")] + step
    steps = [line(dispatch, "template <class... T_steps>")] + block(dispatch, "struct Steps")
    take = block(message, "struct Take")
    take = take[:2] + ["\t// … Receipt, the receipt the receiver's view ends with", ""] + ["\t" + i for i in block(message, "static void Run(const typename T_message::Outputs& out, held_t<typename T_message::Payload>& held, const cycle_t& cycle)")] + ["", "\t// … Run on a triple buffer, for a share with a task", "};"]
    page("Node.md", [
        "# A node's init and dispatch",
        f"This page shows how pyro1 starts and runs its dispatch, from its YAML to the data ctrlgen writes for it and the runtime running it. {INTRO} [Runtime.md](../Runtime.md) has the cycle.",
        "## The model",
        fence("yaml", yaml("src_demo/nodes/pyro/pyro_node.yaml")),
        fence("yaml", yaml("src_demo/nodes/pyro/calc/BoardRead_calc.yaml")),
        fence("yaml", yaml("src_demo/nodes/pyro/calc/Latch_calc.yaml")),
        fence("yaml", yaml("src_demo/nodes/pyro/calc/BoardWrite_calc.yaml")),
        "## Fields: `pyro1/State.h`",
        "`State` holds what the node's calcs write. `Inputs` holds what its machine, its commands, its messages and the runtime write:",
        fence("cpp", block(state, "struct State") + [""] + block(state, "struct Inputs")),
        "## The calcs: `calc/Latch.h`, `calc/BoardWrite.h`",
        "A calc's ports keep the calc's own names, so one `Run` serves every instance:",
        fence("cpp", block(gen("calc/Latch.h"), "struct Latch")),
        fence("cpp", block(gen("calc/BoardWrite.h"), "struct BoardWrite")),
        "## Binding: `pyro1/Calcs.h`",
        "`Views` holds each instance's views, and its `wires_t` wires each port to a field of pyro1, in order. A port with no `bind` takes the field of its own name, as `Latch_in`'s `seq.igniter.fire` does:",
        fence("cpp", block(calcs, "struct Memory") + [""] + bound("pyro1", ("BoardRead_out", "Latch_in", "Latch_out", "BoardWrite_in"))),
        "## Init and dispatch: `pyro1/Node.h`",
        "`init_t` lists each calc instance to start. `run_t` lists the dispatch in its order, taking `fc_to_pyro` first and sending last, each step a calc and what it runs on:",
        fence("cpp", struct),
        "## Taking a share: `pyro1/Messages.h`, `src_demo/runtime/Message.h`",
        "A frame that comes is held in the `Inbox` until the step taking it, `Control::Take<fc_to_pyro>`, copies it into pyro1's fields:",
        fence("cpp", block(messages, "struct Inbox")),
        fence("cpp", take),
        "## A step: `src_demo/runtime/Dispatch.h`",
        "This part is hand-written, not generated. A step calls its calc on the views its ends name, and a list of steps runs each in order, every call direct:",
        fence("cpp", step + [""] + steps),
        "## Where they run: `src_demo/runtime/Node.h`",
        "This part is hand-written too. `Control::Node<demo::pyro1::Node, …>` binds the views as the program compiles, starts `init_t` once, then runs `run_t` every cycle:",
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
