# The demo

[src_demo](../src_demo) flies a gimballed rocket with five flight nodes and a pad, which counts down and tells the flight computer to light the engine. Its manifest,
[rocket_manifest.yaml](../src_demo/rocket_manifest.yaml), lists them by type, and each is built as an exe of its own.

| Physical node | Node | Rate | |
|---|---|---|---|
| `fc1` | `fc` | 100 Hz | the flight computer: its `flight` machine runs the flight, armed by the pad and lit at the end of its countdown, and its calcs fly the simulated rocket and detect each event |
| `fc_gnc1` | `fc_gnc` | 100 Hz | the flight computer's second core, a node of its own on the same machine and an exe of its own: it navigates and guides on fc1's sensors, talking with fc1 only through shared memory |
| `fc1.fc_ctrl` | `fc_ctrl`, a task | 1000 Hz | the flight computer's control loop, beside it: a PID loop per axis on what fc1 shares with it, sharing each gimbal command back; the simulation runs it as a runner of its own and fc1's exe on a thread of its own |
| `motor1`, `motor2` | `motor` | 100 Hz | the motor controllers for the engine's gimbal, `motor1` on pitch and `motor2` on yaw: each one's `drive` machine homes its axis, holds it centred, and tracks the flight computer's command through the boost |
| `pyro1` | `pyro` | 50 Hz | the pyro board: its `seq` machine arms on command and pulses the igniter that lights the engine when the flight computer calls for ignition, reading and driving the igniter through its board, and its console goes out on `telem_general` |
| `pad1` | `pad` | 10 Hz | the pad: its `launch` machine arms once fc1 is ready, counts down five seconds with launch held, checking fc1's link and radio every cycle, and tells fc1 to light the engine, an abort returning it to Idle for a new attempt |

## How they talk

| Frame | From | To | On | Every | Carries |
|---|---|---|---|---|---|
| `fc_to_motor` | fc | motor1, motor2 | `share_fc_to_motor` | 10 ms | the flight's phase and each axis's gimbal command |
| `motor_to_fc` | motor1, motor2 | fc | `share_motor_to_fc` | 10 ms | each controller's state, where its axis is, its current and its health |
| `fc_to_pyro` | fc | pyro | `share_fc_to_pyro` | 20 ms | the flight's phase |
| `pyro_to_fc` | pyro | fc | `share_pyro_to_fc` | 20 ms | the sequence's state, and whether the igniter fired |
| `fc_telemetry`, `motor_telemetry`, `pyro_telemetry` | every flight node | no node, for whatever listens | `telem_general` | 100 ms | each node's view of the flight, and its cycle figures |
| `fc_radio` | fc | pad | `radio` | 100 ms, 50 ms in, once armed | the flight's state, altitude and climb, and each angle as a member of `nav.angle`, in a radio packet's 223 bytes; the pad's countdown checks it hears it |
| `fc_to_pad` | fc | pad | `share_fc_to_pad` | 100 ms | whether fc is ready for launch, which the pad arms on, and whether it is armed, which the count checks |
| `pad_to_fc` | pad | fc | `share_pad_to_fc` | 100 ms | the pad armed, counting, telling fc to light the engine, or aborted |
| `fc_log` | fc | no node, for whatever listens | `telem_log` | 20 ms, 10 ms in, from ignition | navigation, guidance, the gimbal and the raw sensors, for the flight computer's log |
| pyro1's console | pyro | no node, for whatever listens | `telem_general` | each cycle it prints | `igniter fired`, which decode.py shows as `console pyro1: igniter fired` |
| `fc_to_fc_gnc` | fc | fc_gnc1 | `shm_fc_to_gnc`, shared memory | 10 ms | whether guidance runs, and the barometer's altitude and the gyro |
| `fc_gnc_to_fc` | fc_gnc1 | fc | `shm_gnc_to_fc`, shared memory | 10 ms | where navigation says the rocket is, its apogee, and guidance's targets |
| `fc_to_fc_ctrl` | fc | its fc_ctrl task | `shm_fc_to_fc_ctrl`, a triple buffer in fc1's memory | 10 ms, each fc cycle | whether guidance runs, and each axis's target, angle and rate as fc_gnc1 last sent them |
| `fc_ctrl_to_fc` | its fc_ctrl task | fc | `shm_fc_ctrl_to_fc`, a triple buffer in fc1's memory | 10 ms, every tenth fc_ctrl cycle | each axis's gimbal command, which fc sends on to the motors and in its telemetry |

The attitude loop closes across four nodes and fc's task. fc_gnc1 navigates on fc's sensors, fc_ctrl commands each gimbal from what fc last shared, each motor moves its axis no faster
than its slew allows and reports where it is, and fc's simulated rocket turns by the positions the motors report.

## The flight

- **On the pad:** each motor homes its axis from where it starts, then reports Ready, and healthy while it is homed
  and draws no more current than a healthy actuator does.
- **Ready:** fc says it is ready for launch once pyro is armed and every motor is healthy, which its `MotorsHealthy`
  instance of `All` rolls up from each motor's `axis.is_healthy` into `health.motors_healthy`. Its binding names each
  motor's, `[motor1.axis.is_healthy, motor2.axis.is_healthy]`, so a third motor is a third name there too.
- **Arming:** the operator arms pyro, then the pad, which arms only on fc's ready with fc's link heard. fc arms on the
  pad's arm and keys up its radio, so the pad hears `fc_radio` before it may count down.
- **Countdown:** launch held starts the pad's five-second count, with fc armed and its link and radio heard. Every
  cycle of it the pad checks both were heard within the last second, through its `FcLink` and `RadioLink` instances
  of `Fresh`, and that fc is still armed; letting go, disarming or losing either aborts it. Aborted tells fc to stand
  down, and once launch is let go and fc is ready again the pad returns to Idle and arms again on the arm still held.
  The simulated flight lets go two seconds into its first count, and launches on its second.
- **Ignition:** the count's end tells fc to light the engine, while the pad's link is heard: fc goes to Ignition, and
  pyro fires the igniter. The engine lights when pyro reports it fired; if it does not light in three seconds, the
  `flight` machine's timeout aborts.
- **The pyro board's hardware:** pyro1 reads its board first each cycle and drives it last. `BoardRead` fills a `board_inputs` (the pyro bus's volts and the volts across
  the igniter) from the board's `Read`, and `BoardWrite`, a sink that writes no field, hands a `board_outputs` (the
  arming relay and the igniter's switch) built from the `seq` machine's outputs to its `Write`. Linux's pyro board, [src_demo/platform/linux/boards/pyro/Board.cpp](../src_demo/platform/linux/boards/pyro/Board.cpp), simulates both: the bus
  sags while the igniter draws, and the bridge wire burns through after 100 ms, so continuity reads open after.
- **Boost:** guidance holds the rocket vertical for half a second, then pitches it over to 3°. Control trims out the
  engine's misalignment and stops the yaw the rocket leaves the pad with.
- **After burnout:** the motors centre and go Safe. The rocket coasts to apogee, descends under its parachute, and
  lands with its beacon on.

## Its folders

| | |
|---|---|
| [src_demo](../src_demo) | the demo: its manifest, which every build starts from, and what its nodes share: the services in `svc/` (the radio and the log among them), the shared calcs in `calc/`, `Pid`, a PID loop, `All`, whether every flag of a list input is true, and `Fresh`, whether a frame was heard lately, each beside its code, and in `imports/` `rocket_const.yaml`'s shared values (the telemetry period, the PID gains, how long a link may be quiet, gravity), the `axes` struct, the `meters` typedef and every share between nodes, each named for its route: `fc_to_motor`, `fc_to_pyro`, `motor_to_fc`, `pyro_to_fc`, `fc_to_pad`, `pad_to_fc`, `fc_radio`, fc's radio to the pad, and `fc_to_fc_gnc` and `fc_gnc_to_fc`, which go through shared memory |
| [src_demo/nodes/fc](../src_demo/nodes/fc) | the flight computer: its `flight` machine, telemetry, and seven calc instances, run in this order: `PadLink`, an instance of `Fresh` saying whether the pad's link was heard within the last second; `Vehicle`, the simulated rocket and its sensors; a detector per event, each run only in its phase; and `MotorsHealthy`, an instance of `All` reading every motor's health; each of its own calcs' code is beside its file in `calc/`. Its `fc_ctrl` task, in `task/`, runs `PitchPid` and `YawPid`, two instances of `Pid`, each wired to its axis's members, as `nav.angle.pitch`, on the shares in `share/`: `fc_to_fc_ctrl`, guidance's flag and fc_gnc1's targets, angles and rates, and `fc_ctrl_to_fc`, the gimbal commands |
| [src_demo/nodes/fc_gnc](../src_demo/nodes/fc_gnc) | the flight computer's second core: `Nav`, whose angles and rates are `axes`, and `Guide`, which guides while fc1's Boost phase enables it, each beside its code, reading fc1's sensors as `fc1.baro.altitude` and `fc1.imu.gyro` |
| [src_demo/nodes/motor](../src_demo/nodes/motor) | the `motor` node, which sends `motor_telemetry` and `motor_to_fc`, its health among them, runs the `drive` machine and instances `Actuator`, whose code both controllers run; the manifest wires each motor's `Actuator` to the gimbal command it tracks and starts it where its gimbal rests |
| [src_demo/nodes/pyro](../src_demo/nodes/pyro) | the pyro board: its commands, `seq` machine, telemetry, its board's `Board.h`, its hardware as `Read` and `Write`, and its board's calcs, `BoardRead`, `Latch` and `BoardWrite`, with their `board_inputs` and `board_outputs` structs |
| [src_demo/nodes/pad](../src_demo/nodes/pad) | the pad: its commands, `launch` machine, and `FcLink` and `RadioLink`, two instances of `Fresh` |
| [src_demo/runtime](../src_demo/runtime) | the portable runtime ([Runtime.md](Runtime.md)) |
| [src_demo/platform](../src_demo/platform) | each platform and its boards: `linux`, whose `boards/pyro` simulates the pyro board, and `stm32h7`, whose `boards/pyro` waits for the board's drivers ([Platforms.md](Platforms.md)) |
| [src_demo/sim](../src_demo/sim) | the in-process flight, its `main` and program header, the simulation's bus and time, the field tables' rows its printout walks, and the transcript |

## In one process

```
build/exe/Linux/Demo/Demo [seconds]
```

`demo::Fly` runs the flight. It is portable code, which the simulation's `main`, [src_demo/sim/Main.cpp](../src_demo/sim/Main.cpp), calls through the demo's
program header, [src_demo/sim/Program.h](../src_demo/sim/Program.h).
- **Frames:** a `Sim::Bus` carries every frame, and the operator is a port that only sends.
- **Printout:** the run prints a line on each of the pad's cycles that the countdown or any node's state moved, and
  every half second through the boost, from each node's own fields, which one process sees all of.
- **Repeatable:** the run is on simulated time, so it repeats exactly. At the end it prints the pad's inputs by
  their generated field table.
- **Transcript:** [src_demo/sim/sim.txt](../src_demo/sim/sim.txt) holds the transcript `./test.sh` compares against. One process keeps
  no console copy, so pyro1's `igniter fired` lands in it as printed, not as a frame.

## Over UDP

```
tools/scripts/demo_udp.sh [seconds] [--decode]
```

- **An exe per node:** `fc1`, `fc_gnc1`, `pyro1`, `motor1`, `motor2` and `pad1`, each built as
  `build/exe/Linux/rocket/<node>/<node>` with its identity fixed, on the services in
  [services_svc.yaml](../src_demo/svc/services_svc.yaml), each on the monotonic clock.
  - **telem_general** (239.255.47.2:47201) carries every node's telemetry, and pyro1's console, which no node hears.
  - **share_fc_to_motor** (239.255.48.1:47300), which both motors join, and **share_fc_to_pyro**
    (239.255.48.2:47301), which only pyro1 joins, carry fc1's shares.
  - **share_motor_to_fc** (239.255.48.3:47302) carries both motors' share back, fc1 telling their frames apart by
    their senders, and **share_pyro_to_fc** (239.255.48.4:47303) the pyro board's.
  - **share_fc_to_pad** (239.255.48.5:47304) carries fc1's word to the pad, and **share_pad_to_fc**
    (239.255.48.6:47305) the pad's to fc1.
  - **shm_fc_to_gnc** and **shm_gnc_to_fc** are shared memory between fc1 and fc_gnc1, the flight computer's two cores,
    and **shm_fc_to_fc_ctrl** and **shm_fc_ctrl_to_fc** name the triple buffers fc1 shares with its fc_ctrl task.
  - **cmd_pad** (239.255.49.1:47400) and **cmd_pyro** (239.255.49.2:47401) carry the operator's commands, a group
    per commanded node, which its commands block names.
  - **radio** (239.255.47.4:47203) carries `fc_radio` to the pad, whose countdown checks it hears it, and
    **telem_log** (239.255.47.5:47204) carries `fc_log`, which no node hears, as a flash log sits outside the model.
- **Consoles:** pyro1's exe keeps a copy of its console, so `igniter fired` goes out on telem_general as a console
  frame, for whatever listens there.
- **Printout:** no node prints the flight; with `--decode` its telemetry is shown.
- **The operator** is [tools/command.py](../tools/command.py), sending command frames typed by
  `build/gen/demo/model.json`: pyro1's arm, then pad1's arm and launch, which counts down to ignition.
- **With `--decode`**, [tools/decode.py](../tools/decode.py) joins the telem_general group, and
  prints fc1's telemetry from the schema the frames carry, and any console frame it hears.
  `decode.py --group 239.255.47.4 --port 47203 --node fc1` reads the radio the same way.

The groups are joined on the loopback with a TTL of 0, so nothing leaves the host.
