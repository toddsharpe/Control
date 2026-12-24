# Singles

Model files that no node lists, each rendered alone to inspect what ctrlgen makes of it, one or more of every kind that renders alone. A manifest renders its whole vehicle, and a node, a task or a device list only as part of one, so none of those is here. They sit under no manifest, so each finds the files it imports beside it and names nothing else ctrlgen would look for in a model's folder: no device lists, no node, no blocks. An alarms file imports beside it the constants, types and enums its conditions use, and may keep more constants in a `constants` section of its own, which only it sees.

| File | Kind | Renders |
|---|---|---|
| `bench_svc.yaml` | services | `nighthawk/bench_svc.h`: an endpoint for each service with an address, and the name of each shared-memory one |
| `fins_const.yaml` | constants | `nighthawk/fins_const.h`: each constant, a whole number an `int64_t`, any other number a `double`, a flag a `bool` |
| `units_type.yaml` | types | `nighthawk/units_type.h`: a typedef for each type |
| `fin_mode_enum.yaml` | enum | `nighthawk/fin_mode_enum.h`: the enum |
| `Servo_block.yaml` | block | `nighthawk/Servo_block.h`: the block's views, params and the `Init` and `Run` its hand-written code defines |
| `fins_alarms.yaml` | alarms | `nighthawk/fins_alarms.h`: the alarms' block whole, its limits taken as params; it imports `FinLimit` from `fins_const.yaml`, keeps `FinTrackError` and `FinMaxCurrent` of its own, and compares `degrees`, `amps` and `steps` from `units_type.yaml` and the `fin_mode` of `fin_mode_enum.yaml` |
| `sweep_sm.yaml` | machine | `nighthawk/sweep_sm.h`: the machine's state and command enums and the machine whole, each state's sequence timed from the cycle's time |
| `fins_commands.yaml` | command set | `nighthawk/fins_commands.h`: the set's block whole: the service it reads, from `bench_svc.yaml`, the hash of each command, and a `Run` that reads the service's frames and sets a listed command's output when a frame's hash and type code match it; `cmd.mode` takes the enum of `fin_mode_enum.yaml`, and an ordinal past its members is refused |
| `fins_to_gnc_share.yaml` | share | `nighthawk/fins_to_gnc_share_tx.h`, its sender through shared memory on `fins_to_gnc`, and `nighthawk/fins_to_gnc_share_rx.h`, its receiver by socket on `fins1_to_gnc1`: the end's half of the packet, `fin_mode` and `units_type` types among its devices, its gate `fins.enabled` on the sender's, and the alias, `Control::Share` over `Control::Memory` or `Control::Socket`, whose `Tx` or `Rx` the node runs |
| `fins_tm_telem.yaml` | telemetry | `nighthawk/fins_tm_telem.h`: the frame, on `telem_bench` from `bench_svc.yaml`, sampled every 5 ms and sent every 20 ms, so a frame carries four samples, with the `Control::Sampled` alias a node sends it through |

## Rendering

From the repository's root, `./build_singles.sh` publishes ctrlgen with `tools/scripts/publish.sh` and renders every file here into `build/singles`. Nothing is compiled; the tests render each line of the script and compile every header it writes, and fail when a kind that renders alone has no file here. Each file alone:

```
build/publish/linux-x64/ctrlgen src/nighthawk/singles/bench_svc.yaml -n nighthawk -o build/singles
build/publish/linux-x64/ctrlgen src/nighthawk/singles/fins_const.yaml -n nighthawk -o build/singles
build/publish/linux-x64/ctrlgen src/nighthawk/singles/units_type.yaml -n nighthawk -o build/singles
build/publish/linux-x64/ctrlgen src/nighthawk/singles/fin_mode_enum.yaml -n nighthawk -o build/singles
build/publish/linux-x64/ctrlgen src/nighthawk/singles/Servo_block.yaml -n nighthawk -o build/singles
build/publish/linux-x64/ctrlgen src/nighthawk/singles/fins_alarms.yaml -n nighthawk -o build/singles
build/publish/linux-x64/ctrlgen src/nighthawk/singles/sweep_sm.yaml -n nighthawk -o build/singles
build/publish/linux-x64/ctrlgen src/nighthawk/singles/fins_commands.yaml -n nighthawk -o build/singles
build/publish/linux-x64/ctrlgen src/nighthawk/singles/fins_tm_telem.yaml -n nighthawk -o build/singles
build/publish/linux-x64/ctrlgen src/nighthawk/singles/fins_to_gnc_share.yaml --service fins_to_gnc --side tx -n nighthawk -o build/singles
build/publish/linux-x64/ctrlgen src/nighthawk/singles/fins_to_gnc_share.yaml --service fins1_to_gnc1 --side rx -n nighthawk -o build/singles
```

Leave out `-o build/singles` to print a file's header instead.

A node runs the block of the command set it takes, each listed command's output bound to the node's field of that name. A node's commands for overriding its fields and resetting its alarms come from the node, not the set, so the node hands them to the block in a table, which the block takes a command from when the set lists none with its hash.

A share is told the service it rides with `--service`, named for its two ends, `<sender>_to_<receiver>`; under no manifest it finds that service among the services files it imports, so `fins_to_gnc_share.yaml` imports `bench_svc`. Its header is the packet, in `Message`, as a telemetry's is, and an alias in `Share` to the runtime's sender and receiver, `Control::Share` in `ctrl_rt/Share.h`, over the link for the kind of service it rides: `Control::Memory` for shared memory, `fins_to_gnc`, a triple buffer the sender writes into and publishes, and `Control::Socket` for a socket, `fins1_to_gnc1`. The receiver reads at most two frames a cycle, each up to the largest frame its service brings, `RX_SIZE`, over a socket; shared memory holds only the newest. `--side tx` renders only the sender's half of the packet, `Sent`, `Gate` and `Pack`, and `--side rx` only the receiver's, `RX_SIZE` when it reads a socket, `Taken` and `Unpack`, each into a header named for its end, so a sender and a receiver of one share sit side by side. Left out, the header holds both halves, as a model's does, since the vehicle's two nodes each use one:

```
build/publish/linux-x64/ctrlgen src/nighthawk/singles/fins_to_gnc_share.yaml --service fins1_to_gnc1 -n nighthawk
build/publish/linux-x64/ctrlgen src/nighthawk/rocket/share/fc_to_pyro_share.yaml --service fc1_to_pyro1 --side rx -n nighthawk
```
