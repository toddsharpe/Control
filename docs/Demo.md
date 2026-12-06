# The demo

[demo](../demo) flies a gimballed rocket with four flight nodes, which report to a ground station. Its manifest,
[Rocket_manifest.yaml](../demo/configs/Rocket_manifest.yaml), lists them by type, and each is built as an exe of its own.

| Physical node | Node | Rate | |
|---|---|---|---|
| `fc1` | `Fc` | 100 Hz | the flight computer: its `Flight` machine runs the flight, and its calcs fly the simulated rocket, navigate, guide, control each axis with a PID loop and detect each event |
| `motor1`, `motor2` | `Motor` | 100 Hz | the motor controllers for the engine's gimbal, `motor1` on pitch and `motor2` on yaw: each one's `Drive` machine homes its axis, holds it centred, and tracks the flight computer's command through the boost |
| `pyro1` | `Pyro` | 50 Hz | the pyro board: its `Seq` machine arms on command and pulses the igniter that lights the engine when the flight computer calls for ignition, reading and driving the igniter through its board, and its console goes to the ground |
| `ground1` | `Ground` | 10 Hz | the ground station: it prints a line whenever any node's state moves, and every half second through the boost |

## How they talk

| Frame | From | To | Every | Carries |
|---|---|---|---|---|
| `Fc_to_Motor` | fc | motor1, motor2 | 10 ms | the flight's phase and each axis's gimbal command |
| `Motor_to_Fc` | motor1, motor2 | fc | 10 ms | each controller's state, where its axis is, and its current |
| `Fc_to_Pyro` | fc | pyro | 20 ms | the flight's phase |
| `Pyro_to_Fc` | pyro | fc | 20 ms | the sequence's state, and whether the igniter fired |
| `FcTelemetry`, `MotorTelemetry`, `PyroTelemetry` | every flight node | ground | 100 ms | each node's view of the flight |
| `FcRadio` | fc | the Radio sink | 100 ms, 50 ms in, once armed | the flight's state, altitude and climb, and each angle as a member of `Nav.Angle`, in a radio packet's 223 bytes |
| `FcLog` | fc | the Log sink | 20 ms, 10 ms in, from ignition | navigation, guidance, the gimbal and the raw sensors, for the flight computer's log |
| pyro1's console | pyro | ground | each cycle it prints | `igniter fired`, which the ground shows as `pyro1: igniter fired` |

The attitude loop closes across three nodes. fc's control commands each gimbal, each motor moves its axis no faster
than its slew allows and reports where it is, and fc's simulated rocket turns by the positions the motors report.

## The flight

- **On the pad:** each motor homes its axis from where it starts, then reports Ready.
- **Arming:** the operator arms pyro, then fc. fc arms only once pyro is armed and both motors are ready.
- **Ignition:** a launch command puts fc in Ignition, and pyro fires the igniter. The engine lights when pyro reports
  it fired; if it does not light in three seconds, the `Flight` machine's timeout aborts.
- **The pyro board's hardware:** pyro1 reads its board first each cycle and drives it last, as Nighthawk's
  `flight_read` and `flight_write` do. `BoardRead` fills a `BoardInputs` (the pyro bus's volts and the volts across
  the igniter) from the board's `Read`, and `BoardWrite` hands a `BoardOutputs` (the arming relay and the igniter's
  switch) to its `Write`. The demo's board, [demo/pyro/Board.cpp](../demo/pyro/Board.cpp), simulates both: the bus
  sags while the igniter draws, and the bridge wire burns through after 100 ms, so continuity reads open after.
- **Boost:** guidance holds the rocket vertical for half a second, then pitches it over to 3°. Control trims out the
  engine's misalignment and stops the yaw the rocket leaves the pad with.
- **After burnout:** the motors centre and go Safe. The rocket coasts to apogee, descends under its parachute, and
  lands with its beacon on.

## Its folders

| | |
|---|---|
| [demo/configs](../demo/configs) | the model: the manifest, which every build starts from, a folder per node for the files only it uses, and a folder per kind for what is shared: the services (the radio and the log among them, two sinks), `Rocket_const.yaml`'s shared values (the telemetry period, the PID gains, gravity), the `Axes` struct, the `Meters` typedef and the shares |
| [demo/configs/Fc](../demo/configs/Fc) | the flight computer: its commands, `Flight` machine, telemetry, and nine calc instances, run in this order: `Vehicle`, the simulated rocket and its sensors; `Nav`, whose angles and rates are `Axes`; `Guide`, which only the Boost phase runs; `PitchPid` and `YawPid`, two instances of `Pid`, each wired to its axis's members, as `Nav.Angle.Pitch`; and a detector per event, each run only in its phase |
| [demo/configs/Motor](../demo/configs/Motor) | the `Motor` node, which sends `MotorTelemetry` and `Motor_to_Fc`, runs the `Drive` machine and instances `Actuator`; the manifest wires each motor's `Actuator` to the gimbal command it tracks and starts it where its gimbal rests |
| [demo/configs/Pyro](../demo/configs/Pyro) | the pyro board: its commands, `Seq` machine, telemetry, and its board's calcs and their `BoardInputs` and `BoardOutputs` structs |
| [demo/configs/Ground](../demo/configs/Ground) | the ground station and its `Print` calc |
| [demo/configs/share](../demo/configs/share) | every share, each named for its route: `Fc_to_Motor`, `Fc_to_Pyro`, `Motor_to_Fc` and `Pyro_to_Fc` |
| [demo/fc](../demo/fc) | the bodies of the flight computer's own calcs: `Vehicle.cpp`, `Gnc.cpp` for navigation and guidance, and `Detect.cpp` |
| [demo/motor](../demo/motor) | `Actuator`'s body, which both controllers run |
| [demo/pyro](../demo/pyro) | the pyro board's `Board.h`, its hardware as `Read` and `Write`, simulated in `Board.cpp`, and the bodies of `BoardRead`, `Latch` and `BoardWrite` |
| [demo/ground](../demo/ground) | the body of the ground station's `Print` |
| [demo](../demo) | the code they share: `Pid`'s body, the in-process flight and the program header |

## In one process

```
build/exe/Linux/Demo/Demo [seconds]
```

`Demo::Fly` runs the flight. It is portable code, which the Linux platform's `main` calls through the demo's
program header, [demo/Program.h](../demo/Program.h).
- **Frames:** a `Sim::Bus` carries every frame, and the operator is a port that only sends.
- **Repeatable:** the run is on simulated time, so it repeats exactly. At the end it prints the ground's inputs by
  their generated field table.
- **Transcript:** [demo/sim.txt](../demo/sim.txt) holds the transcript `./test.sh` compares against. One process keeps
  no console copy, so pyro1's `igniter fired` lands in it as printed, not as a frame.

## Over UDP

```
tools/scripts/demo_udp.sh [seconds] [--decode]
```

- **An exe per node:** `fc1`, `pyro1`, `motor1`, `motor2` and `ground1`, each built as
  `build/exe/Linux/Rocket/<node>/<node>` with its identity fixed, on the services in
  [services_svc.yaml](../demo/configs/svc/services_svc.yaml), each on the monotonic clock.
  - **Links** (239.255.47.1:47200) carries the nodes' frames to each other.
  - **Telemetry** (239.255.47.2:47201) carries every node's telemetry to the ground.
  - **Commands** (239.255.47.3:47202) carries the operator's commands.
  - **Radio** (239.255.47.4:47203) and **Log** (239.255.47.5:47204) are sinks: fc1 sends `FcRadio` and `FcLog` there
    and no node listens, as a radio's receiver and a flash log sit outside the model.
- **Consoles:** pyro1's exe keeps a copy of its console, so `igniter fired` goes to the ground as a console frame
  and ground1 prints `pyro1: igniter fired`.
- **The operator** is [tools/command.py](../tools/command.py), sending command frames typed by
  `build/gen/demo/model.json`.
- **With `--decode`**, [tools/decode.py](../tools/decode.py) joins the Telemetry group beside the ground, and
  prints fc1's telemetry from the schema the frames carry, and any console frame it hears.
  `decode.py --group 239.255.47.4 --port 47203 --node fc1` reads the radio the same way.

The groups are joined on the loopback with a TTL of 0, so nothing leaves the host.
