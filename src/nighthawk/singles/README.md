# Singles

Model files that no node lists, each rendered alone to inspect what ctrlgen makes of it. They sit under no manifest, so each names nothing ctrlgen would look for in a model's folder: no imports, no device lists, no node. An alarms file keeps the constants its conditions compare against in a `constants` section of its own, which only it sees.

| File | Kind | Renders |
|---|---|---|
| `bench_svc.yaml` | services | `nighthawk/bench_svc.h`: an endpoint for each service with an address, and the name of each shared-memory one |
| `fins_const.yaml` | constants | `nighthawk/fins_const.h`: each constant, a whole number an `int64_t`, any other number a `double`, a flag a `bool` |
| `units_type.yaml` | types | `nighthawk/units_type.h`: a typedef for each type |
| `fin_mode_enum.yaml` | enum | `nighthawk/fin_mode_enum.h`: the enum |
| `Servo_block.yaml` | block | `nighthawk/Servo_block.h`: the block's views, params and the `Init` and `Run` its hand-written code defines |
| `fins_alarms.yaml` | alarms | `nighthawk/fins_alarms.h`: the alarms' block whole, its limits taken as params |
| `sweep_sm.yaml` | machine | `nighthawk/sweep_sm.h`: the machine's state and command enums and the machine whole, each state's sequence timed from the cycle's time |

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
```

Leave out `-o build/singles` to print a file's header instead.

A telemetry and a share render alone too, but not here: a telemetry imports the services file its service is in, and a share is told the service it rides, which ctrlgen finds among a model's services files, so both render inside a model, as the rocket's do:

```
build/publish/linux-x64/ctrlgen src/nighthawk/rocket/nodes/pyro/telem/pyro_telemetry_telem.yaml -n nighthawk
build/publish/linux-x64/ctrlgen src/nighthawk/rocket/share/fc_to_pyro_share.yaml --service fc1_to_pyro1 -n nighthawk
```
