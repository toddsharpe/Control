# Vehicle

## Overview

A vehicle is the whole model: every physical node, the services their frames travel on, and the constants and types they share. One file, the manifest, lists the physical nodes, and everything else is found from it. `ctrlgen` reads the manifest, checks the whole vehicle at once, and writes the C++ for every node. The build then makes one executable per node.

## Details

### Files

Each kind of file has a fixed name and a fixed place, so a file is found by its kind and name alone.

| Kind | File | Folder |
|---|---|---|
| manifest | `<vehicle>_manifest.yaml` | the model's root |
| node | `<node>_node.yaml` | `nodes/<node>/` |
| task | `<name>_task.yaml` | `task/` |
| block | `<Name>_block.yaml` | `blocks/`, in any subfolder |
| state machine | `<name>_sm.yaml` | `sm/` |
| telemetry | `<name>_telem.yaml` | `telem/` |
| share | `<name>_share.yaml` | `share/` |
| device list | `<name>_devices.yaml` | `devices/` |
| commands | `<node>_commands.yaml` | `commands/` |
| alarms | `<node>_alarms.yaml` | `alarms/` |
| services | `<name>_svc.yaml` | `svc/` |
| constants, types, enum | `<name>_const.yaml`, `<name>_type.yaml`, `<name>_enum.yaml` | `imports/` |

Each folder exists in two places: under a node, `nodes/<node>/<folder>/`, for what is that node's own, and at the model's root for what nodes share. The node's own folder is searched first, then the shared one. `imports/` holds only what a file can import: constants, types, enums and services.

### Schemas

`tools/schemas/` holds a JSON Schema for each kind of file, named for the kind as the file is: `telem.schema.json` is for `<name>_telem.yaml`. An editor that takes schemas for YAML flags a key the kind does not take, and says what each key means, as the file is written. VS Code's YAML extension takes them from the workspace's settings:

```json
"yaml.schemas": {
  "tools/schemas/manifest.schema.json": "**/*_manifest.yaml",
  "tools/schemas/node.schema.json": "**/*_node.yaml",
  "tools/schemas/task.schema.json": "**/*_task.yaml",
  "tools/schemas/block.schema.json": "**/*_block.yaml",
  "tools/schemas/sm.schema.json": "**/*_sm.yaml",
  "tools/schemas/telem.schema.json": "**/*_telem.yaml",
  "tools/schemas/share.schema.json": "**/*_share.yaml",
  "tools/schemas/devices.schema.json": "**/*_devices.yaml",
  "tools/schemas/commands.schema.json": "**/*_commands.yaml",
  "tools/schemas/alarms.schema.json": "**/*_alarms.yaml",
  "tools/schemas/svc.schema.json": "**/*_svc.yaml",
  "tools/schemas/const.schema.json": "**/*_const.yaml",
  "tools/schemas/type.schema.json": "**/*_type.yaml",
  "tools/schemas/enum.schema.json": "**/*_enum.yaml"
}
```

A schema checks a file's shape, not its names: only `ctrlgen` knows whether a field, a type or a service exists. The generator's tests fail when a schema's keys are not the ones `ctrlgen` takes.

### Physical nodes

A node file describes a kind of node. The manifest lists each physical node of that kind by its own name. Nine engines are nine entries of the node `merlin`.

A frame carries its sender's id, not its name. The ids are the model's `node_id` enum, `imports/node_id_enum.yaml`, which the manifest reaches without importing it: a node's id is the place of its name among the members, the first being 0. Every name the manifest lists must be a member, and the enum may declare nodes the manifest does not list. A task's frames carry its node's id.

Each physical node gets code of its own for its state, its dispatch, its machines and its alarms, so `m1` and `m2` each get theirs. Its commands are a table in that code, which one block of the runtime reads. A share or a telemetry is generated once, from its file, and each node that runs it gives it its own id. An `overrides:` entry changes what one physical node binds to a block's ports and params; here the centre engine and the two beside it each take a different run command, and stage 2's flight termination system a different altitude. A `share_rx:`, `dispatch:`, `share_tx:` or `telemetry:` key adds entries that are one physical node's own, written as in a node file, each run after its node's entries of the same key.

### Services

A service is where frames travel: an address and port, or shared memory.

- A share goes on the service named for its two ends, `<sender>_to_<receiver>`, with `_<link>` added when the share names a link.
- Telemetry and commands name their service in their own file.
- `shared: true` is memory that two programs on one computer both map, with no address.
- `max` is the most bytes a frame on it may have. `limit` asks for its link budget: `show` reports it, a number also fails the build past that many bits per second.

### Imports

A file imports the files that declare the names it uses: a constants file for `GimbalKp`, a types file for `meters`, a node file for that node's enums, the services file for a service name. Using a name without importing its file is an error that names the file to import.

### What ctrlgen does

It runs twelve passes in order. Each pass reports every error it finds, as `file:line: error: message`, and the run stops after the first pass that found any.

1. **ParseConfig** reads YAML into text-only models.
2. **FindDeps** finds and parses every file the manifest reaches, or the one file given.
3. **GatherTypes** collects constants, enums and types.
4. **CreateNodes** makes each physical node and its tasks.
5. **EvalExpressions** evaluates constants, periods, types and binds.
6. **CreateBlocks** makes the built-in blocks: commands, shares, telemetry, machines, alarms.
7. **TransformInputs** adds operator overrides.
8. **BuildModel** builds each node's fields and checks every input has a writer.
9. **CheckModel** checks the vehicle as a whole: both ends of each share, link budgets.
10. **OutputArtifacts** writes a diagram per machine, the link budget, and each node's data graph, fields and blocks.
11. **Lower** turns the model into lines of code.
12. **Emit** writes the files, and removes generated files it no longer makes.

### One file alone

Given a file that is not a manifest, `ctrlgen` renders that file alone as one header, and reads only the files it reaches: its imports and the device lists it includes. The model's folder is the nearest one above the file that holds a manifest, which is where those are looked for. The header is printed, or with `-o` written where the vehicle's build puts it, with no other file touched.

```
tools/scripts/ctrlgen.sh src_falcon/svc/services_svc.yaml -n falcon
```

```cpp
// Generated by ctrlgen from the model; change the model, not this file.
#pragma once

#include "runtime/Net.h"

namespace falcon::Service
{
	inline constexpr Net::endpoint_t telem_general = { Net::ipv4_addr_t(239, 255, 47, 2), 27201 };
	// ...
	inline constexpr char s1_fc_to_s1_gnc[] = "falcon.s1_fc_to_s1_gnc";
	// ...
}
```

A vehicle is built from the same renders: each file's header is byte for byte the one it renders alone, and the code of each physical node names the headers it runs.

The header sits under the namespace's folder where its file sits in the model, with the same name: `src_falcon/nodes/merlin/telem/merlin_telemetry_telem.yaml` renders `build/gen/falcon/nodes/merlin/telem/merlin_telemetry_telem.h`.

| File | Holds |
|---|---|
| `<name>_svc.yaml` | a namespace of constants: an endpoint for each service with an address, the name of each shared-memory one |
| `<name>_const.yaml` | a namespace of constants: a whole number an `int64_t`, any other number a `double`, a flag a `bool` |
| `<name>_type.yaml` | its typedefs |
| `<name>_enum.yaml` | its enum |
| `<name>_telem.yaml` | its frames and how they are packed, and the name of the runtime's block that sends them |
| `<name>_share.yaml` | its frame and how it is packed and unpacked, and the names of the runtime's sender and receiver, for a socket or for shared memory as the service given with `--service` says |
| `<Name>_block.yaml` | the block's views and params |

What a block needs from the node that runs it comes as params: a telemetry's sender, a share's sender and service. A share alone is also told one service it rides, `--service s1_fc_to_m1`, since its file does not name one and the service says whether it goes by socket or through shared memory.

A state machine and an alarms file do not render alone yet: each reads fields whose types its node gives. A device list and a commands file have nothing to render: one block of the runtime takes every node's commands, from a table the node's own code holds. Each is refused with the reason, as a node and a task are, which render with their vehicle.

## Implementation

The repository holds two vehicles, each a folder with its own manifest and Makefile. `src_demo`, namespace `demo`, is a small rocket of six nodes. `src_falcon`, namespace `falcon`, which this page's examples come from, is a Falcon 9 scaled to fly in a sixth of the time: twelve kinds of node, twenty-two physical nodes.

| Node | Physical nodes | What it does |
|---|---|---|
| `pad` | `pad1` | counts down, starts the engines, releases the hold-down clamps |
| `boost_fc` | `s1_fc` | sequences stage 1 from the pad to landed |
| `boost_gnc` | `s1_gnc` | stage 1's navigation, guidance and control, beside `s1_fc` on one computer |
| `merlin` | `m1` to `m9` | an engine controller each: start, run, shut down |
| `fin` | `fin1`, `fin2` | a grid fin controller each, two fins apiece |
| `boost_mech` | `s1_mech` | stage separation and the landing legs |
| `upper_fc` | `s2_fc` | sequences stage 2 to engine cutoff |
| `upper_gnc` | `s2_gnc` | stage 2's navigation, guidance and control, beside `s2_fc` |
| `merlin_vac` | `mvac` | stage 2's engine controller |
| `upper_mech` | `s2_mech` | fairing separation |
| `afts` | `s1_afts`, `s2_afts` | a flight termination system per stage |
| `sim` | `sim1` | the physics of both stages, reached only through each node's board |

Part of its manifest and of its services:

```yaml
# src_falcon/falcon9_manifest.yaml
vehicle: falcon9
nodes:
  - { node: pad, name: pad1 }
  - { node: boost_fc, name: s1_fc }
  - { node: boost_gnc, name: s1_gnc }
  - node: merlin
    name: m1
    overrides:
      RunCommand:
        In: s1_fc.flight.engines.center
  - { node: merlin, name: m4 }
  - node: afts
    name: s2_afts
    overrides:
      Clear:
        Threshold: 4000.0
```

```yaml
# src_falcon/imports/node_id_enum.yaml
name: node_id
members:
  - pad1
  - s1_fc
  - s1_gnc
  - m1
  # ...
```

```yaml
# src_falcon/svc/services_svc.yaml
services:
  - { name: telem_general, address: 239.255.47.2, port: 27201, limit: show }
  - { name: pad1_to_s1_fc, address: 239.255.48.1, port: 27301 }
  - { name: s1_fc_to_s1_gnc, shared: true }
  - { name: cmd_pad, address: 239.255.49.1, port: 27401 }
```

```yaml
# src_falcon/imports/falcon_const.yaml and units_type.yaml
constants:
  TelemetryPeriod: 100_000_000
  GimbalKp: 0.7

types:
  meters: f32
```

`./build.sh` runs the generator on the manifest and then compiles:

```
tools/scripts/ctrlgen.sh src_falcon/falcon9_manifest.yaml -o build/gen -n falcon
ctrlgen: falcon: vehicle falcon9, 22 physical nodes, 307 files, 307 written, 0 removed
```

What it writes under `build/gen/falcon`:

| Path | What |
|---|---|
| `<node>/<node>.h`, `<node>/<node>.cpp` | one physical node: its state, views, `Init` and `Dispatch` |
| `<node>/` | beside them, that node's machines and alarms, its tasks, and `Program.h` |
| `blocks/`, `nodes/<node>/blocks/` | a header per block definition, where its file sits, and `instances/` beside it |
| `svc/`, `imports/` | a header per services, constants, types and enum file: its endpoints, values, typedefs or enum |
| `share/`, `nodes/<node>/telem/` | a header per share and telemetry: its frame's schema, hash, size and period, and the blocks that send and receive it |
| `nodes/<node>/<node>_node.h` | a kind of node's enums and its machines' |
| `<node>/<machine>.dot`, `budget.txt` | a diagram per machine, the link budget |
| `<node>/node_graph.dot` | the node's data graph: its blocks, joined by the fields one writes and another reads |
| `<node>/node_state.txt`, `<node>/node_blocks.txt` | the node's fields with their types, and each block's inputs, state and outputs |
| `<node>/node_commands.txt` | the commands the node takes, each with its type, and the service they arrive on |
| `node_ids.txt` | every member of the `node_id` enum with its id, which the tools name a frame's sender by |

`Program.h` names the node and its tasks for the platform's `main`:

```cpp
// build/gen/falcon/s1_fc/Program.h
namespace Program
{
	inline constexpr const char* NAME = ::falcon::s1_fc::NAME;
	using node_t = ::falcon::s1_fc::Node;
	using tasks_t = std::tuple<>;
}
```

The build compiles every generated and hand-written source into one library and links an executable per node, `build/exe/<namespace>/<node>`. `python3 tools/fly.py` starts all twenty-two, starts the pad's countdown and reports the flight from telemetry; `tools/scripts/demo_udp.sh` does the same for the rocket's six.
