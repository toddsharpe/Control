# Singles

Model files that no node lists, each rendered alone to inspect what ctrlgen makes of it, one or more of every kind that renders alone. A manifest renders its whole vehicle, and a node, a task or a device list only as part of one, so none of those is here. They sit under no manifest, so each finds what it names beside it, or else in the company's folders, `src/nighthawk/blocks/` and the like; every one here finds all it names beside it. An alarms file imports beside it the constants, types and enums its conditions use, and may keep more constants in a `constants` section of its own, which only it sees.

| File | Kind | Renders |
|---|---|---|
| `bench_svc.yaml` | services | `nighthawk/singles/bench_svc.h`: an endpoint for each service with an address, and the name of each shared-memory one |
| `fins_const.yaml` | constants | `nighthawk/singles/fins_const.h`: each constant, in the namespace named for the file, `nighthawk::fins`, a whole number an `int64_t`, any other number a `double`, a flag a `bool` |
| `units_type.yaml` | types | `nighthawk/singles/units_type.h`: a typedef for each type |
| `fin_mode_enum.yaml` | enum | `nighthawk/singles/fin_mode_enum.h`: the enum, `fin_mode_t` |
| `Servo_block.yaml` | block | `nighthawk/singles/Servo_block.h`: the block's views, params and the `Init` and `Run` its hand-written code defines |
| `fins_alarms.yaml` | alarms | `nighthawk/singles/fins_alarms.h`: the alarms' block whole, each input and output named by its field's path, `in.fins.angle`, `out.alarm.fin_travel_1_count`, as its node's are, each field read once, and each number a condition compares against a field too, `in.fins.current > in.alarm.fin_overcurrent_2_value2`, which `Init` sets to the expression its file wrote, `FinMaxCurrent * 2`, and the operator may override, the constants it names defined at the top of its namespace as the conditions read them, `inline constexpr amps FinMaxCurrent = 2.5f;`; a bool or an enum's member is compared as its file wrote it; it imports `FinLimit` from `fins_const.yaml`, keeps `FinTrackError` and `FinMaxCurrent` of its own, and compares `degrees`, `amps` and `steps` from `units_type.yaml` and the `fin_mode` of `fin_mode_enum.yaml` |
| `sweep_sm.yaml` | machine | `nighthawk/singles/sweep_sm.h`: the machine's state and command enums, `sweep_state_t` and `sweep_command_t`, and the machine whole, each state's sequence timed from the cycle's time; its states and commands are written in capitals, `IDLE`, `START`, and any other spelling is refused |
| `fins_commands.yaml` | command set | `nighthawk/singles/fins_commands.h`: the set's block whole: the service it reads, from `bench_svc.yaml`, the hash of each command, and a `Run` that reads the service's frames and sets a command's output when a frame's hash and type code match it; `cmd.mode` takes the enum of `fin_mode_enum.yaml`, and an ordinal past its members is refused |
| `fins_to_gnc_share.yaml` | share | `nighthawk/singles/fins_to_gnc_share_tx.h`, its sender through shared memory on `fins2_to_gnc2`, and `nighthawk/singles/fins_to_gnc_share_rx.h`, its receiver by socket on `fins1_to_gnc1`: the end's half of the packet, `fin_mode` and `units_type` types among its devices, its gate `fins.enabled` on the sender's, all in its `Frame`, and the end the node runs, `Tx` or `Rx`, of `Control::Share` over `Control::Memory` or `Control::Socket` |
| `fins_tm_telem.yaml` | telemetry | `nighthawk/singles/fins_tm_telem.h`: the frame, its schema in a block comment a part a line, its `Inputs` and empty `Outputs`, on `telem_bench` from `bench_svc.yaml`, sampled every 5 ms and sent every 20 ms, so a frame carries four samples, all in its `Frame`, and its `Tx`, the `Control::Sampled` a node sends it through |

## Rendering

From the repository's root, `./build_singles.sh` runs the ctrlgen `./bootstrap.sh` fetched, or else publishes one with `tools/scripts/publish.sh`, and renders every file here into `build/gen/nighthawk/singles`, the folder named for this one under the namespace's. Nothing is compiled; the tests render each line of the script and compile every header it writes, and fail when a kind that renders alone has no file here. Each file alone:

```
build/release/linux-x64/ctrlgen src/nighthawk/singles/bench_svc.yaml -n nighthawk -o build/gen
build/release/linux-x64/ctrlgen src/nighthawk/singles/fins_const.yaml -n nighthawk -o build/gen
build/release/linux-x64/ctrlgen src/nighthawk/singles/units_type.yaml -n nighthawk -o build/gen
build/release/linux-x64/ctrlgen src/nighthawk/singles/fin_mode_enum.yaml -n nighthawk -o build/gen
build/release/linux-x64/ctrlgen src/nighthawk/singles/Servo_block.yaml -n nighthawk -o build/gen
build/release/linux-x64/ctrlgen src/nighthawk/singles/fins_alarms.yaml -n nighthawk -o build/gen
build/release/linux-x64/ctrlgen src/nighthawk/singles/sweep_sm.yaml -n nighthawk -o build/gen
build/release/linux-x64/ctrlgen src/nighthawk/singles/fins_commands.yaml -n nighthawk -o build/gen
build/release/linux-x64/ctrlgen src/nighthawk/singles/fins_tm_telem.yaml -n nighthawk -o build/gen
build/release/linux-x64/ctrlgen src/nighthawk/singles/fins_to_gnc_share.yaml --service fins2_to_gnc2 --side tx -n nighthawk -o build/gen
build/release/linux-x64/ctrlgen src/nighthawk/singles/fins_to_gnc_share.yaml --service fins1_to_gnc1 --side rx -n nighthawk -o build/gen
```

Leave out `-o build/gen` to print a file's header instead.

A node's commands for overriding its fields and for inhibiting and resetting its alarms come from the node, not the set, so a set rendered alone has none of them. A vehicle renders the set again for each node that takes it, `build/gen/nighthawk/rocket/fc1/fc_commands.h`, with the node's commands among the set's: an output and a `case` each, bound to the node's field of that name.

A share is told the service it rides with `--service`, named for its two ends, `<sender>_to_<receiver>`; under no manifest it finds that service among the services files it imports, so `fins_to_gnc_share.yaml` imports `bench_svc`. Its header is a namespace named for it, as a telemetry's is: the packet, its `Frame`, and its ends, `Tx` and `Rx`, the runtime's sender and receiver, `Control::Share` in `ctrl_rt/Share.h`, over the link for the kind of service it rides: `Control::Memory` for shared memory, `fins2_to_gnc2`, a triple buffer the sender writes into and publishes, and `Control::Socket` for a socket, `fins1_to_gnc1`. The receiver reads at most two frames a cycle, each up to the largest frame its service brings, `RX_SIZE`, over a socket; shared memory holds only the newest. `--side tx` renders only the sender's half of the packet, its `Inputs`, `Gate` and `Pack`, and its `Tx`, and `--side rx` only the receiver's, `RX_SIZE` when it reads a socket, its `Outputs` and `Unpack`, and its `Rx`, each into a header named for its end, so a sender and a receiver of one share sit side by side. Left out, the header holds both halves, as a model's does, since the vehicle's two nodes each use one:

```
build/release/linux-x64/ctrlgen src/nighthawk/singles/fins_to_gnc_share.yaml --service fins1_to_gnc1 -n nighthawk
build/release/linux-x64/ctrlgen src/nighthawk/rocket/share/fc_to_pyro_share.yaml --service fc1_to_pyro1 --side rx -n nighthawk
```
