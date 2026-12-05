# The demo

[demo](../demo) flies a model rocket across three nodes. Its configs are in [demo/configs](../demo/configs), a
subfolder per node type; each node type's code is in a folder of its own, [demo/fc](../demo/fc),
[demo/pyro](../demo/pyro) and [demo/ground](../demo/ground); and the code they share is at the demo's root.

| Node | Rate | |
|---|---|---|
| `fc` | 100 Hz | the flight computer: it flies a simulated rocket and its `Flight` machine decides the phase. Its code runs only the detector the phase enables |
| `pyro` | 50 Hz | the pyro board: its `Seq` machine arms on command and fires the drogue at apogee and the main below 150 m, each a half-second pulse. Its four channels come from a loop in `pyro.node.gen`, and its telemetry names each one from a loop in `PyroTelemetry.telem.gen` |
| `ground` | 10 Hz | the ground station: it prints a line whenever fc's or pyro's telemetry shows a phase change |

- **fc and pyro talk:** fc tells pyro its phase and altitude 50 times a second, and pyro tells fc its state and
  which channels fired 10 times a second, which slows the simulated fall.
- **Both send telemetry:** each sends the ground telemetry 10 times a second.
- **The operator commands:** it sets fc's ignition delay to 1.5 s, then arms pyro and fc a second in. fc arms
  only once pyro says it is armed.

## In one process

```
build/exe/Linux/Demo/Demo sim [seconds]
```

`demo::Fly` runs the flight. It is portable code, which the Linux platform's `main` calls through the demo's
program header, [demo/Program.h](../demo/Program.h). A `control::Bus` carries every frame, and the operator is
a port that only sends. The run is on simulated time,
so it repeats exactly. At the end it prints the ground's inputs by their generated field table.
[demo/sim.txt](../demo/sim.txt) holds the transcript `./test.sh` compares against.

## Over UDP

```
tools/scripts/demo_udp.sh [seconds] [--decode]
```

- **Three processes:** `Demo fc`, `Demo pyro` and `Demo ground`, on the services in
  [services.svc](../demo/configs/services.svc), each on the monotonic clock.
  - **Links** (239.255.47.1:47200) carries fc's and pyro's messages to each other.
  - **Telemetry** (239.255.47.2:47201) carries both nodes' telemetry to the ground.
  - **Commands** (239.255.47.3:47202) carries the operator's commands.
- **The operator** is [tools/command.py](../tools/command.py), sending command frames typed by
  `build/gen/demo/model.json`.
- **With `--decode`**, [tools/decode.py](../tools/decode.py) joins the Telemetry group beside the ground, and
  prints fc's telemetry from the schema the frames carry.

The groups are joined on the loopback with a TTL of 0, so nothing leaves the host.
