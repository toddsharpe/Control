"""Writes a vehicle's C++: its services, constants and types, each block's and message's header, and each node's state and dispatch.

A body is a list of lines; a list inside it is a body one step deeper, and an empty line is a gap.
"""
import dataclasses
import itertools

from model import BANNER, BOOL, FRAGMENT_SIZE, I64, Record, Type, real

NODE_SIZE = 7
ERROR = "runtime/Error.h"
TEMPLATE = "template <Params param>"
NAMES = {"bool": "bool", "f32": "float", "f64": "double"}
SUFFIXES = {"u8": "u", "u16": "u", "u32": "u", "u64": "ULL", "i64": "LL"}
SIGNS = {"gt": ">", "gte": ">=", "lt": "<", "lte": "<=", "eq": "==", "ne": "!="}


class Label(str):
    """A line that sits one step left of the body it is in."""


def braces(head, body, tail=""):
    """Returns the lines of a braced body under its head."""
    return ([head] if head else []) + ["{", body, "}" + tail]


def listed(chunks):
    """Returns the lines of several things, a comma after each but the last."""
    for chunk in chunks[:-1]:
        chunk[-1] += ","
    return [line for chunk in chunks for line in chunk]


def render(body, depth=0):
    """Yields a body's lines, tabbed to their depth."""
    for item in body:
        if isinstance(item, list):
            yield from render(item, depth + 1)
        else:
            yield "\t" * (depth - isinstance(item, Label)) + item if item else ""


def tree(leaves):
    """Returns dotted names as a tree: a list of names, each with its leaf or the tree under it."""
    root = []
    for path, leaf in leaves:
        at = root
        *groups, last = path.split(".")
        for group in groups:
            child = next((value for name, value in at if name == group and isinstance(value, list)), None)
            if child is None:
                child = []
                at.append((group, child))
            at = child
        at.append((last, leaf))
    return root


def struct(tree):
    """Returns a tree's lines as nested structs."""
    body = []
    for name, value in tree:
        body += braces(f"struct {name}_t", struct(value), f" {name};") if isinstance(value, list) else [value]
    return body


def nested(tree):
    """Returns a tree's leaves as one line of nested braces."""
    return ", ".join("{ " + nested(value) + " }" if isinstance(value, list) else value for _, value in tree)


def name_bytes(node):
    """Returns a node's name as the bytes of a frame's sender."""
    return "{ " + ", ".join([f"'{i}'" for i in node] + ["0"] * (NODE_SIZE - len(node))) + " }"


def same(one, other):
    """Returns whether two services are one socket."""
    return not one.shared and not other.shared and one.port == other.port and one.address == other.address


def switch(cases, every):
    """Returns a switch on a machine's state, with a default unless every state has a case."""
    return braces("switch (out.current_state)", cases if every else cases + ["default:", ["break;"]])


def function(signature, body):
    """Returns one of a message's functions, which its params pick."""
    return [TEMPLATE] + braces(f"static {signature}", body)


def members(views, parameters, init, run, writes):
    """Returns the members of a message's sender or receiver."""
    return [
        *views, *braces("struct Params", parameters, ";"), "",
        *function("bool Init(const Inputs&, const Outputs&)", init), "",
        *function(f"void Run(const Inputs& in, const Outputs&{' out' if writes else ''})", run)]


def constants(frame):
    """Returns what a frame's sender and receiver both know of it."""
    def text(values):
        return ", ".join(f"0x{i:02x}" for i in values)

    return [
        f'static constexpr const char* NAME = "{frame.name}";',
        f'static constexpr const char* SCHEMA_TEXT = "{frame.schema}";',
        "static constexpr uint8_t SCHEMA[] = {",
        [text(frame.stream[at:at + FRAGMENT_SIZE]) + "," for at in range(0, len(frame.stream), FRAGMENT_SIZE)],
        "};",
        f"static constexpr Control::hash_t HASH = {{ {text(frame.hash)} }};",
        f"static constexpr uint16_t FRAGMENTS = {len(frame.stream) // FRAGMENT_SIZE};",
        f"static constexpr size_t SIZE = {frame.size};",
        f"static constexpr Control::nano_t PERIOD = {frame.period};",
        f"static constexpr Control::nano_t PHASE = {frame.phase};"]


def layout(frame, put):
    """Returns the lines that put a frame's devices into it, or get them out."""
    verb, side = ("Put", "in") if put else ("Get", "out")
    return [
        f"Control::{verb}(&frame[{i.offset}], {side}.{i.name});" if i.bit < 0 else f"Control::{verb}Bit(&frame[{i.offset}], {i.bit}, {side}.{i.name});"
        for i in frame.devices]


def spec(frame):
    """Returns the line that says what a frame's header holds."""
    return f"static constexpr Control::frame_spec_t SPEC = {{ param.Sender, {frame}::HASH, {frame}::SCHEMA, {frame}::FRAGMENTS, {frame}::SIZE }};"


def due(message, frame):
    """Returns the lines that leave a sender's run unless its frame is due and its gates are open."""
    lines = [f"if (in.CycleTime % {frame}::PERIOD != {frame}::PHASE)", ["return;"]]
    if message.gates:
        lines += [f"if (!({' && '.join(f'in.{gate}' for gate in message.gates)}))", ["return;"]]
    return lines + [""]


def taken(frame):
    """Returns the lines that count a frame taken, and the lines that say the link is lost when one is late."""
    counted = ["out.Receipt.count++;", "out.Receipt.time = in.CycleTime;", "out.Receipt.connected = true;"]
    return counted, [f"if (in.CycleTime - out.Receipt.time >= {frame}::PERIOD)", ["out.Receipt.connected = false;"]]


class Cpp:
    """Writes a vehicle's C++ files."""

    def __init__(self, vehicle, files, ns):
        self.vehicle = vehicle
        self.files = files
        self.ns = ns
        self.units = {}
        self.blocks = [block for node in vehicle.nodes for i in [node] + node.tasks for block in i.blocks]

    def run(self):
        """Returns every file's text by its path."""
        vehicle, ns = self.vehicle, self.ns
        for file in self.files.by_path.values():
            if file.kind == "svc":
                services = [i for i in vehicle.services if i.file is file]
                body = [
                    f'inline constexpr char {i.name}[] = "{ns}.{i.name}";' if i.shared else f"inline constexpr Net::endpoint_t {i.name} = {self.literal(i, None)};"
                    for i in services]
                self.unit(self.header(file), True, [i for i in ["runtime/Net.h"] if not all(i.shared for i in services)], [], braces(f"namespace {ns}::Service", body))
            elif file.kind == "const":
                self.constants(file)
            elif file.kind == "type":
                typedefs = [i for i in vehicle.typedefs if i.file is file]
                includes = [i for i in self.includes(i.target for i in typedefs) if i != self.header(file)]
                body = [f"using {i.name} = {self.type(i.target)};" for i in typedefs]
                self.unit(self.header(file), True, sorted(set(includes)), ["cstdint"], braces(f"namespace {ns}", body))
            elif file.kind == "enum":
                enums = [i for i in vehicle.enums if i.owner is None and i.file is file]
                self.unit(self.header(file), True, [], ["cstdint"], braces(f"namespace {ns}", self.enums(enums)))
        owned = {}
        for enum in vehicle.enums:
            if enum.owner:
                owned.setdefault((enum.file, enum.owner), []).append(enum)
        for (file, owner), enums in owned.items():
            self.unit(self.header(file), True, [], ["cstdint"], braces(f"namespace {ns}::{owner}", self.enums(enums)))
        for definition in vehicle.definitions:
            self.definition(definition)
        for message in vehicle.messages:
            self.message(message)
        for node in vehicle.nodes:
            self.node(node, None)
            for task in node.tasks:
                self.node(task, node)
        return self.units

    def unit(self, path, header, includes, system, body):
        """Keeps one file: its includes, then its body."""
        lines = [BANNER] + (["#pragma once", ""] if header else [])
        lines += [f'#include "{i}"' for i in includes] + [f"#include <{i}>" for i in system] + ([""] if includes or system else [])
        self.units[path] = "\n".join(lines + list(render(body))) + "\n"

    def header(self, file):
        """Returns the header a model's file becomes."""
        return f"{self.ns}/{file.path[:-len('.yaml')]}.h"

    def instances(self, file):
        """Returns the header that names every instance of a block's templates."""
        folder, _, name = self.header(file).rpartition("/")
        return f"{folder}/instances/{name}"

    def space(self, file):
        """Returns the namespace of what a file declares."""
        return f"{self.ns}::{file.owner}" if file.owner else self.ns

    def scoped(self, enum):
        """Returns an enum's name from anywhere."""
        return f"::{self.ns}::{enum.owner}::{enum.name}" if enum.owner else f"::{self.ns}::{enum.name}"

    def type(self, type):
        """Returns the C++ type of one element."""
        if type.is_service:
            return "Net::endpoint_t"
        if type.variable:
            return type.variable
        if type.alias:
            return f"::{self.ns}::{type.alias.name}"
        if type.enum:
            return self.scoped(type.enum)
        return NAMES.get(type.primitive) or f"{'uint' if type.primitive[0] == 'u' else 'int'}{type.primitive[1:]}_t"

    def member(self, type, name):
        """Returns the line that declares a field."""
        return f"{self.type(type)} {name}{''.join(f'[{i}]' for i in type.extents)};"

    def reference(self, type, name, constant):
        """Returns the line that declares a block's view of a field."""
        if type.is_list:
            return f"Control::List<{self.type(type)}> {name};"
        prefix = "const " if constant else ""
        return f"{prefix}{self.type(type)} (&{name}){''.join(f'[{i}]' for i in type.extents)};" if type.is_array else f"{prefix}{self.type(type)}& {name};"

    def literal(self, value, type):
        """Returns one element's value as C++ writes it."""
        if isinstance(value, Record):
            return f"{{ Net::ipv4_addr_t({', '.join(map(str, value.address))}), {value.port} }}"
        if type.enum:
            return f"{self.scoped(type.enum)}::{type.enum.members[value]}"
        if isinstance(value, bool):
            return "true" if value else "false"
        if type.primitive in ("f32", "f64"):
            text = real(float(value), type.primitive == "f32")
            return text + ("" if set(text) & set(".Ee") else ".0") + ("f" if type.primitive == "f32" else "")
        if type.primitive == "i64" and value == -2 ** 63:
            return "(-9223372036854775807LL - 1)"
        return f"{value}{SUFFIXES.get(type.primitive, '')}"

    def value(self, elements, type):
        """Returns a value as C++ writes it, an array's elements in braces."""
        return "{ " + ", ".join(self.literal(i, type.element()) for i in elements) + " }" if type.is_array else self.literal(elements[0], type)

    def includes(self, types):
        """Returns the headers that declare what the types name."""
        result = []
        for type in types:
            if type.is_service:
                result.append("runtime/Net.h")
            if type.alias or type.enum:
                result.append(self.header((type.alias or type.enum).file))
        return result

    def enums(self, enums):
        """Returns the lines that declare enums."""
        body = []
        for enum in enums:
            body += ([""] if body else []) + braces(f"enum class {enum.name} : uint32_t", listed([[i] for i in enum.members]), ";")
        return body

    def constants(self, file):
        """Keeps the header of a file's constants, each of the type its value takes."""
        body = []
        for name, value, source in self.vehicle.constants:
            if source is not file:
                continue
            if isinstance(value, bool):
                type = BOOL
            elif isinstance(value, float):
                type = Type("f64")
            elif isinstance(value, int) and -2 ** 63 <= value < 2 ** 64:
                type = I64 if value < 2 ** 63 else Type("u64")
            else:
                continue
            body.append(f"inline constexpr {self.type(type)} {name} = {self.literal(value, type)};")
        self.unit(self.header(file), True, [], ["cstdint"], braces(f"namespace {self.ns}::Constant", body))

    def views(self, inputs, outputs):
        """Returns the structs of a block's views: what it reads, then what it writes."""
        read = tree((local, self.reference(type, local.split(".")[-1], True)) for local, type in inputs)
        written = tree((local, self.reference(type, local.split(".")[-1], False)) for local, type in outputs)
        return [*braces("struct Inputs", struct(read), ";"), "", *braces("struct Outputs", struct(written), ";"), ""]

    def signatures(self, template):
        """Returns the lines that declare a block's two functions."""
        lead = [template] if template else []
        return lead + ["static bool Init(const Inputs& in, const Outputs& out);", ""] + lead + ["static void Run(const Inputs& in, const Outputs& out);"]

    def params(self, instance):
        """Returns the params of one instance of a block."""
        values = ", ".join(self.value(given, param.type) for given, param in zip(instance.params, instance.resolved.params))
        return f"::{self.ns}::Block::{instance.resolved.name}::Params{{ {values} }}"

    def definition(self, definition):
        """Keeps a block's header, and the header that names each instance of its templates."""
        ns, name, file = self.ns, definition.name, definition.file
        body = self.views([(i.name, i.type) for i in definition.inputs], [(i.name, i.type) for i in definition.outputs + definition.state])
        if definition.params:
            body += braces("struct Params", [self.member(i.type, i.name) for i in definition.params], ";") + [""]
        body += self.signatures(TEMPLATE if definition.params else None)
        includes = self.includes(i.type for i in definition.params + definition.inputs + definition.outputs + definition.state)
        includes += ["runtime/List.h"] if any(i.type.is_list for i in definition.inputs) else []
        declared = [f"template <{', '.join(f'typename {i}' for i in definition.types)}>"] if definition.types else []
        self.unit(self.header(file), True, sorted(set(includes)), ["cstdint"], braces(f"namespace {ns}::Block", declared + braces(f"struct {name}", body, ";")))
        used = [i for i in self.blocks if (i.definition if i.kind == "mux" else i.instance.definition if i.kind == "defined" else None) is definition]
        if definition.types:
            given = [[i.type] if i.kind == "mux" else i.instance.arguments for i in used]
            each = dict.fromkeys(", ".join(self.type(dataclasses.replace(i, alias=None)) for i in types) for types in given)
            includes = sorted({self.header(file), *self.includes(i for types in given for i in types)})
            self.unit(self.instances(file), True, includes, [], braces(f"namespace {ns}::Block", [f"template struct ::{ns}::Block::{name}<{i}>;" for i in each]))
        elif definition.params:
            scope = f"::{ns}::Block::{name}"
            lines = []
            for params in dict.fromkeys(self.params(i.instance) for i in used):
                lines.append(f"template bool {scope}::Init<{params}>(const {scope}::Inputs&, const {scope}::Outputs&);")
                lines.append(f"template void {scope}::Run<{params}>(const {scope}::Inputs&, const {scope}::Outputs&);")
            self.unit(self.instances(file), True, [self.header(file)], [], braces(f"namespace {ns}::Block", lines))

    def calc(self, message):
        """Returns the name of a message's sender and receiver from anywhere."""
        return f"::{self.space(message.file)}::{'Telemetry' if message.telemetry else 'Share'}::{message.name}"

    def message(self, message):
        """Keeps a message's header: its frames, then what sends and receives them."""
        space = self.space(message.file)
        frames = []
        for frame in message.frames:
            frames += ([""] if frames else []) + braces(f"struct {frame.name}", constants(frame), ";")
        includes = self.includes(i.type for i in message.devices) + [ERROR, "runtime/Frame.h", "runtime/Platform.h", "runtime/Time.h", "runtime/Wire.h"]
        system = ["cstddef", "cstdint"]
        if message.telemetry:
            includes.append(self.header(message.service.file))
            calc = self.telemetry(message, f"::{space}::Message")
        elif message.shared:
            system.insert(0, "array")
            calc = self.shared(message, f"::{space}::Message::{message.name}")
        else:
            includes.append("runtime/Net.h")
            calc = self.share(message, f"::{space}::Message::{message.name}")
        self.unit(self.header(message.file), True, sorted(set(includes)), system, [
            *braces(f"namespace {space}::Message", frames), "",
            *braces(f"namespace {space}::{'Telemetry' if message.telemetry else 'Share'}", braces(f"struct {message.name}", calc, ";"))])

    def telemetry(self, message, scope):
        """Returns a telemetry's sender, which writes each of its frames to its service."""
        run = due(message, f"{scope}::{message.frames[0].name}")
        for frame in message.frames:
            name = f"{scope}::{frame.name}"
            one = [
                spec(name), f"uint8_t frame[{name}::SIZE];",
                f"Control::WriteHeader(frame, SPEC, in.CycleTime, in.CycleTime / {name}::PERIOD);",
                *layout(frame, True), "udp<param>.Write(frame, sizeof(frame));"]
            run += one if len(message.frames) == 1 else braces("", one)
        init = [f"RET_IF_NOT(udp<param>.Init(::{self.ns}::Service::{message.service.name}), false);", "return true;"]
        return [
            *members(self.views(message.sent(), []), ["Control::node_name_t Sender;"], init, run, False), "",
            Label("private:"), TEMPLATE, "static inline Control::Platform::UdpTx udp;"]

    def arriving(self, message):
        """Returns the most frames that can wait on a socket a share is received from."""
        most = []
        for block in self.blocks:
            if block.kind == "receive" and block.message is message and not block.service.shared:
                frames = [frame for i in self.blocks if i.kind == "send" and same(i.service, block.service) for frame in i.message.frames]
                most = frames if len(frames) > len(most) else most
        return most

    def share(self, message, frame):
        """Returns a share's sender and receiver over a socket."""
        first = message.frames[0]
        endpoint = ["Control::node_name_t Sender;", "Net::endpoint_t Service;"]
        opened = ["static constexpr Net::endpoint_t ENDPOINT = param.Service;"]
        arriving = self.arriving(message)
        largest = max([i.size for i in arriving] + [first.size])
        held = str(largest) if largest > first.size else f"{frame}::SIZE"
        counted, stale = taken(frame)
        send = [
            *due(message, frame), spec(frame), f"uint8_t frame[{frame}::SIZE];",
            f"Control::WriteHeader(frame, SPEC, in.CycleTime, in.CycleTime / {frame}::PERIOD);",
            *layout(first, True), "udp<param>.Write(frame, sizeof(frame));"]
        tx = [
            *members(self.views(message.sent(), []), endpoint, opened + ["RET_IF_NOT(udp<param>.Init(ENDPOINT), false);", "return true;"], send, False), "",
            Label("private:"), TEMPLATE, "static inline Control::Platform::UdpTx udp;"]
        each = [
            "const size_t length = udp<param>.Read(frame, sizeof(frame));",
            "if (length == 0)", ["break;"],
            "if (!Control::Matches(frame, length, SPEC))", *braces("", ["out.Rejected++;", "continue;"]),
            *layout(first, False), "out.Receipt.stamp = Control::GetStamp(frame);", "taken = true;"]
        receive = [
            spec(frame), "uint8_t frame[Control::MAX_FRAME];", "bool taken = false;",
            *braces("for (size_t i = 0; i < FRAMES; i++)", each), "",
            "if (taken)", *braces("", counted), *stale]
        init = opened + [f"RET_IF_NOT(udp<param>.Init(ENDPOINT, FRAMES, {held}), false);", "return true;"]
        rx = [
            *members(self.views([("CycleTime", I64)], message.taken(False)), endpoint, init, receive, True), "",
            Label("private:"), f"static constexpr size_t FRAMES = {2 * max(1, len(arriving))};", "",
            TEMPLATE, "static inline Control::Platform::UdpRx udp;"]
        return [*braces("struct Tx", tx, ";"), "", *braces("struct Rx", rx, ";")]

    def shared(self, message, frame):
        """Returns a share's sender and receiver through shared memory."""
        first = message.frames[0]
        link = "link<param.Service>"
        counted, stale = taken(frame)
        opened = [f"RET_IF_NOT({link}.Init(param.Service), false);"]
        publish = [
            *due(message, frame), spec(frame), f"uint8_t* const frame = {link}.Back().data();",
            f"Control::WriteHeader(frame, SPEC, in.CycleTime, in.CycleTime / {frame}::PERIOD);",
            *layout(first, True), f"{link}.Publish();"]
        tx = members(self.views(message.sent(), []), ["Control::node_name_t Sender;", "const char* Service;"], opened + ["return true;"], publish, False)
        got = [f"const uint8_t* const frame = {link}.Front().data();", *layout(first, False), "out.Receipt.stamp = Control::GetStamp(frame);", *counted]
        take = [f"if ({link}.Take())", *braces("", got), *stale]
        rx = members(self.views([("CycleTime", I64)], message.taken(True)), ["const char* Service;"], opened + [f"{link}.Take();", "return true;"], take, True)
        return [
            *braces("struct Tx", tx, ";"), "", *braces("struct Rx", rx, ";"), "",
            Label("private:"), "template <const char* service>",
            f"static inline Control::Platform::TripleBuffer<std::array<uint8_t, {frame}::SIZE>> link;"]

    def node(self, node, host):
        """Keeps a node's or a task's files: its state, its blocks' views of it, and the calls that run them."""
        ns = self.ns
        space = f"{ns}::{host.name}::{node.name}" if host else f"{ns}::{node.name}"
        folder = space.replace("::", "/")
        file = f"{folder}/{node.name}"
        includes = ["runtime/Frame.h", "runtime/Time.h"]
        views, binds, inits, runs = [], [], [], []
        for block in node.blocks:
            name = block.name
            type = f"::{space}::{name}"
            arguments = ""
            if block.kind == "defined":
                instance = block.instance
                type = f"::{ns}::Block::{instance.resolved.name}"
                if instance.arguments:
                    type += f"<{', '.join(map(self.type, instance.arguments))}>"
                includes.append(self.header(instance.resolved.file))
                if instance.resolved.params:
                    arguments = f"<{self.params(instance)}>"
            elif block.kind == "mux":
                type = f"::{ns}::Block::{block.definition.name}<{self.type(block.type)}>"
                includes.append(self.header(block.definition.file))
            elif block.kind == "commands":
                burst = max(2, sum(len(i.commands) for i in self.blocks if i.kind == "commands" and same(i.service, block.service)))
                type = "::Control::Commands"
                arguments = f"<{type}::Params{{ ::{space}::NODE_NAME, ::{ns}::Service::{block.service.name}, {burst} }}>"
                includes += ["runtime/Command.h", self.header(block.service.file)]
            elif block.kind == "receive":
                service = f"::{ns}::Service::{block.service.name}"
                type = f"{self.calc(block.message)}::Rx"
                arguments = f"<{type}::Params{{ {service} }}>" if block.service.shared else f"<{type}::Params{{ {name_bytes(block.peer)}, {service} }}>"
                includes += [self.header(block.message.file), self.header(block.service.file)]
            elif block.kind == "send":
                type = self.calc(block.message)
                arguments = f"<{type}::Params{{ ::{space}::NODE_NAME }}>"
                if block.peer:
                    type += "::Tx"
                    arguments = f"<{type}::Params{{ ::{space}::NODE_NAME, ::{ns}::Service::{block.service.name} }}>"
                    includes.append(self.header(block.service.file))
                includes.append(self.header(block.message.file))
            else:
                includes.append(f"{folder}/{name}.h")
                (self.machine if block.kind == "machine" else self.alarms)(block, space, folder)

            read = []
            for input in block.inputs:
                flat = input.local.replace(".", "_")
                if input.items is not None:
                    listing = []
                    for index, item in enumerate(input.items):
                        if item.constant is not None:
                            views.append(f"static constexpr {self.type(item.type)} {name}_{flat}_{index}_value = {self.value(item.constant, item.type)};")
                            listing.append(f"&Views::{name}_{flat}_{index}_value")
                        else:
                            listing.append(f"&state.{item.field}{''.join(f'[{i}]' for i in item.indices)}")
                    views.append(f"const {self.type(input.type)}* {name}_{flat}_list[{len(listing)}];")
                    binds.append([f".{name}_{flat}_list{{ {', '.join(listing)} }}"])
                    read.append((input.local, f"views.{name}_{flat}_list"))
                elif input.constant is not None:
                    extents = "".join(f"[{i}]" for i in input.type.extents)
                    views.append(f"static constexpr {self.type(input.type)} {name}_{flat}_value{extents} = {self.value(input.constant, input.type)};")
                    read.append((input.local, f"Views::{name}_{flat}_value"))
                else:
                    read.append((input.local, f"state.{input.field}{''.join(f'[{i}]' for i in input.indices)}"))
            written = []
            outputs = block.outputs
            if block.kind == "commands":
                count = len(block.commands)
                if count:
                    views.append(f"::Control::command_t {name}_table[{count}];")
                    table = [[f"{{ {i.hash}u, state.{i.name}{f', {len(i.type.enum.members)}u' if i.type.enum else ''} }}"] for i in block.commands]
                    binds.append(braces(f".{name}_table", listed(table)))
                written.append(("Table", f"views.{name}_table" if count else "{}"))
                outputs = outputs[count:]
            written += [(output.local, f"state.{output.field}") for output in outputs]

            views += [f"{type}::Inputs {name}_in;", f"{type}::Outputs {name}_out;"]
            binds.append([f".{name}_in{{ {nested(tree(read))} }}" if read else f".{name}_in{{}}"])
            binds.append([f".{name}_out{{ {nested(tree(written))} }}" if written else f".{name}_out{{}}"])
            init = f"{type}::Init{arguments}(views.{name}_in, views.{name}_out)"
            inits.append(f"RET_IF_NOT({f'({init})' if arguments else init}, false);")
            run = f"{type}::Run{arguments}(views.{name}_in, views.{name}_out);"
            if block.kind == "defined" and block.gates:
                runs += [f"if ({' && '.join(f'state.{gate}' for gate in block.gates)})", [run]]
            else:
                runs.append(run)

        state = tree((field.name, self.member(field.type, field.name.split(".")[-1])) for field in node.fields)
        includes += self.includes(field.type for field in node.fields)
        dispatch = ["static State state;", "", "static const Views views;", "", "static bool Init();", "", "static void Dispatch();"]
        self.unit(f"{file}.h", True, sorted(set(includes)), ["cstddef", "cstdint"], braces(f"namespace {space}", [
            f'inline constexpr const char* NAME = "{f"{host.name}.{node.name}" if host else node.name}";', "",
            f"inline constexpr Control::node_name_t NODE_NAME = {name_bytes(node.name)};", "",
            *([] if host else [f"inline constexpr size_t INDEX = {node.index};", ""]),
            f"inline constexpr Control::nano_t PERIOD = {node.period};", "",
            *braces("struct State", struct(state), ";"), "",
            *braces("struct Views", views, ";"), "",
            *braces("struct Node", dispatch, ";")]))
        self.unit(f"{file}.cpp", False, [f"{file}.h", ERROR], [], [
            f"constinit {space}::State {space}::Node::state{{}};", "",
            f"constinit const {space}::Views {space}::Node::views =", *braces("", listed(binds), ";"), "",
            *braces(f"bool {space}::Node::Init()", inits + ["return true;"]), "",
            *braces(f"void {space}::Node::Dispatch()", runs)])
        if not host:
            tasks = ", ".join(f"::{space}::{task.name}::Node" for task in node.tasks)
            self.unit(f"{folder}/Program.h", True, [f"{file}.h"] + [f"{folder}/{task.name}/{task.name}.h" for task in node.tasks], ["tuple"], braces("namespace Program", [
                f"inline constexpr Control::node_name_t NAME = ::{space}::NODE_NAME;",
                f"using node_t = ::{space}::Node;",
                f"using tasks_t = std::tuple<{tasks}>;"]))

    def declared(self, block, space, folder):
        """Keeps the header of a block a node has to itself: a machine or its alarms."""
        ports = self.views([(i.local, i.type) for i in block.inputs], [(i.local, i.type) for i in block.outputs])
        includes = sorted(set(self.includes(i.type for i in block.inputs + block.outputs)))
        self.unit(f"{folder}/{block.name}.h", True, includes, ["cstdint"], braces(f"namespace {space}", braces(f"struct {block.name}", ports + self.signatures(None), ";")))

    def machine(self, block, space, folder):
        """Keeps a state machine's files: each cycle it raises a command, moves on it, enables its phase's blocks and sets its outputs."""
        machine, name = block.machine, block.name
        states, commands = self.scoped(machine.state_enum), self.scoped(machine.command_enum)
        self.declared(block, space, folder)
        run = ["if (out.tick == 0u)", ["out.state_entry_time = in.CycleTime;"], ""]
        raised, moved, enabled, applied = [], [], [], []
        for state in machine.states:
            case = f"case {states}::{state.name}:"
            lines = []
            for trigger in block.triggers:
                if trigger.command in dict(state.transitions):
                    tests = [f"in.{i.field} {i.op} {self.literal(i.value, i.type)}" for i in trigger.conditions]
                    conditions = f" && ({' || '.join(tests)})" if trigger.any and len(tests) > 1 else "".join(f" && {i}" for i in tests)
                    lines += [f"if (out.pending == {commands}::NoCmd{conditions})", [f"out.pending = {commands}::{trigger.command};"]]
            raised += [case, lines + ["break;"]] if lines else []
            lines = []
            for command, target in state.transitions:
                move = ["out.previous_state = out.current_state;", f"out.current_state = {states}::{target};", "out.tick = 0u;", "out.state_entry_time = in.CycleTime;"]
                lines += [f"if (out.pending == {commands}::{command})", *braces("", move)]
            moved += [case, lines + ["break;"]] if lines else []
            if machine.phase_enum:
                lines = [
                    f"out.enabled.{i} = {'true' if i in machine.phases.get(state.phase, []) else 'false'};"
                    for i in dict.fromkeys(i for listed in machine.phases.values() for i in listed)]
                enabled += [case, lines + [f"out.current_phase = {self.scoped(machine.phase_enum)}::{state.phase or 'None'};", "break;"]]
            ticks = {}
            for event in state.events:
                statements = ticks.setdefault(event.tick, [])
                if event.timeout:
                    statements.append(f"out.pending = {commands}::{event.timeout};")
                elif event.type.is_array:
                    for at, element in zip(itertools.product(*map(range, event.type.extents)), event.value):
                        statements.append(f"out.{event.output}{''.join(f'[{i}]' for i in at)} = {self.literal(element, event.type.element())};")
                else:
                    statements.append(f"out.{event.output} = {self.literal(event.value[0], event.type)};")
            lines = []
            for tick, statements in ticks.items():
                if tick is None:
                    lines += statements
                else:
                    lines += [f"if (out.tick == {tick}u)"] + ([statements] if len(statements) == 1 else braces("", statements))
            applied += [case, lines + ["break;"]] if ticks else []
        run += switch(raised, False) + [""] if raised else []
        run += switch(moved, False) if moved else []
        run += [f"out.pending = {commands}::NoCmd;", ""]
        run += switch(enabled, True) + [""] if enabled else []
        run += switch(applied, False) + [""] if applied else []
        run += ["if (out.tick < UINT32_MAX)", ["out.tick++;"]]
        self.unit(f"{folder}/{name}.cpp", False, [f"{folder}/{name}.h"], [], [
            *braces(f"bool {space}::{name}::Init(const Inputs&, const Outputs&)", ["return true;"]), "",
            *braces(f"void {space}::{name}::Run(const Inputs& in, const Outputs& out)", run)])

    def alarms(self, block, space, folder):
        """Keeps a node's alarms' files: each alarm raised while its conditions hold, and latched once it has been."""
        name = block.name
        self.declared(block, space, folder)
        run = []
        counted = False
        for alarm in block.alarms:
            terms = []
            for index, condition in enumerate(alarm.conditions):
                at = f"{alarm.name}.c{index + 1}"
                test = f"in.{at}.value1 {SIGNS[condition.op]} in.{at}.value2"
                if condition.persistence > 1:
                    counted = True
                    run.append(f"out.counts.{at} = {test} ? std::min(out.counts.{at} + 1u, {condition.persistence}u) : 0u;")
                    test = f"out.counts.{at} >= {condition.persistence}u"
                terms.append(test)
            held = (" || " if alarm.any else " && ").join(terms)
            if block.inhibit:
                held = f"!in.{alarm.name}.inhibit && " + (f"({held})" if alarm.any and len(terms) > 1 else held)
            run += [f"out.alarm.{alarm.name} = {held};", f"out.alarmed.{alarm.name} = out.alarmed.{alarm.name} || out.alarm.{alarm.name};"]
        start = [f"out.{i.local} = {self.value(i.constant, i.type)};" for i in block.outputs if i.constant is not None]
        self.unit(f"{folder}/{name}.cpp", False, [f"{folder}/{name}.h"], ["algorithm"] if counted else [], [
            *braces(f"bool {space}::{name}::Init(const Inputs&, const Outputs&{' out' if start else ''})", start + ["return true;"]), "",
            *braces(f"void {space}::{name}::Run(const Inputs&{' in' if block.inputs else ''}, const Outputs& out)", run)])
