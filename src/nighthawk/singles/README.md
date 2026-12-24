# Singles

Model files that no node lists, each rendered alone to inspect what ctrlgen makes of it. They sit under no manifest, so each finds the files it imports beside it and names nothing else ctrlgen would look for in a model's folder: no device lists, no node, no blocks. An alarms file keeps the constants its conditions compare against in a `constants` section of its own, which only it sees.

| File | Kind | Renders |
|---|---|---|
| `bench_svc.yaml` | services | `nighthawk/bench_svc.h`: an endpoint for each service with an address, and the name of each shared-memory one |
| `fins_const.yaml` | constants | `nighthawk/fins_const.h`: each constant, a whole number an `int64_t`, any other number a `double`, a flag a `bool` |
| `units_type.yaml` | types | `nighthawk/units_type.h`: a typedef for each type |
| `fin_mode_enum.yaml` | enum | `nighthawk/fin_mode_enum.h`: the enum |
| `Servo_block.yaml` | block | `nighthawk/Servo_block.h`: the block's views, params and the `Init` and `Run` its hand-written code defines |
| `fins_alarms.yaml` | alarms | `nighthawk/fins_alarms.h`: the alarms' block whole, its limits taken as params |
| `sweep_sm.yaml` | machine | `nighthawk/sweep_sm.h`: the machine's state and command enums and the machine whole, each state's sequence timed from the cycle's time |
| `fins_commands.yaml` | command set | `nighthawk/fins_commands.h`: the set's block whole: the service it reads, from `bench_svc.yaml`, the hash of each command, and a `Run` that reads the service's frames and sets a listed command's output when a frame's hash and type code match it; `cmd.mode` takes the enum of `fin_mode_enum.yaml`, and an ordinal past its members is refused |

## Rendering

From the repository's root, `./build_singles.sh` publishes ctrlgen with `tools/scripts/publish.sh` and renders every file here into `build/singles`. Nothing is compiled. Each file alone:

```
build/publish/linux-x64/ctrlgen src/nighthawk/singles/bench_svc.yaml -n nighthawk -o build/singles
build/publish/linux-x64/ctrlgen src/nighthawk/singles/fins_const.yaml -n nighthawk -o build/singles
build/publish/linux-x64/ctrlgen src/nighthawk/singles/units_type.yaml -n nighthawk -o build/singles
build/publish/linux-x64/ctrlgen src/nighthawk/singles/fin_mode_enum.yaml -n nighthawk -o build/singles
build/publish/linux-x64/ctrlgen src/nighthawk/singles/Servo_block.yaml -n nighthawk -o build/singles
build/publish/linux-x64/ctrlgen src/nighthawk/singles/fins_alarms.yaml -n nighthawk -o build/singles
build/publish/linux-x64/ctrlgen src/nighthawk/singles/sweep_sm.yaml -n nighthawk -o build/singles
build/publish/linux-x64/ctrlgen src/nighthawk/singles/fins_commands.yaml -n nighthawk -o build/singles
```

Leave out `-o build/singles` to print a file's header instead.

A node runs the block of the command set it takes, each listed command's output bound to the node's field of that name. A node's commands for overriding its fields and resetting its alarms come from the node, not the set, so the node hands them to the block in a table, which the block takes a command from when the set lists none with its hash.

A share renders alone too, but not here: it is told the service it rides, which ctrlgen finds among a model's services files, so it renders inside a model, as the rocket's do:

```
build/publish/linux-x64/ctrlgen src/nighthawk/rocket/share/fc_to_pyro_share.yaml --service fc1_to_pyro1 -n nighthawk
```
