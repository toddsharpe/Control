# Platform and boards

## Overview

The generated code and the blocks are portable. Everything that touches the operating system sits behind one header, `inc/runtime/Platform.h`, and one folder per platform, `src/platform/<platform>`. Both vehicles share them. A platform gives a clock, what happens around each cycle, two socket classes, a triple buffer and a `main`. A board gives a node's blocks access to its hardware. Linux is the one platform that runs today. On it the Falcon 9's boards reach a simulated rocket, the `sim` node; the small rocket in `src_demo` simulates its one board inside the node's own program.

## Details

### What a platform provides

| Piece | Used by | For |
|---|---|---|
| `Init`, `Stopping` | `main` | readying the platform, and knowing when to stop |
| `PreCycle`, `PostCycle` | `main` | what the platform does before and after each of a node's cycles |
| `GetTime`, `SleepUntil`, `SpinUntil` | the `Cycle` block | the clock, and waiting for the next cycle |
| `UdpRx` | commands and `share_rx` blocks | reading frames from a service |
| `UdpTx` | telemetry and `share_tx` blocks | sending frames to a service |
| `TripleBuffer<T>` | shares over shared memory | handing the newest frame from one writer to one reader, in one program or two |
| `main` | | starting the node and running its cycles |

The three types are aliases in `Control::Platform` to the platform's own classes. Generated code names only the aliases.

### How a node starts and runs

`src/platform/linux/Main.cpp` is the same source for every node of both vehicles. The build compiles it once per node with that node's generated folder on the include path, so its `#include "Program.h"` finds that node's program.

1. `Platform::Init` installs handlers so Ctrl-C asks the run to stop.
2. The node and its tasks are constructed. Their state starts at zero.
3. `Init` runs on the node, then on each task. Any failure ends the program with status 1.
4. Until a stop is asked for: the platform's `PreCycle`, the node's `Dispatch`, the platform's `PostCycle`, then each task's `Dispatch`.

`main` also tells the platform which node it is, from `Program::NAME`, which is how a Linux board knows whose datagrams to send.

### Who waits

`main` does not pace the loop. The `Cycle` block does: it is the first block of every node, and its `Run` waits until the next multiple of the node's period, then writes that time as `CycleTime`. Every node on a host therefore runs on the same grid. Its `Spin` param chooses a busy wait over a sleep, for a node with a core to itself; a node sets it with `spin: true` under its `cycle` key.

`Cycle` also reports `SkippedCycles`, how many periods were missed, and `Latency`, how late the node woke.

### Sockets

Each networked block owns one socket object and opens it in `Init` with the service's address and port. A share or telemetry block is the runtime's, compiled once for each frame, the commands block is the runtime's too, and each is run by several nodes, so it holds one socket for each node that runs it.

- **`UdpRx`**: `Init(endpoint, frames, size)` binds to the port, joins the group if the address is multicast, and sizes the socket to hold `frames` frames of up to `size` bytes; a frame that arrives past them is dropped. A share's receiver asks for the frames that can wait between two reads, which ctrlgen counts. On Linux the kernel holds a socket to `net.core.rmem_max`, and `Init` says so on stderr when that is less than the frames take. `Read` never blocks and returns 0 when nothing waits.
- **`UdpTx`**: `Init(endpoint)`, then `Write(frame, length)`.

Multicast goes out on the loopback interface unless `CONTROL_MULTICAST_IF` names another by its IPv4 address, with a TTL of 0 unless `CONTROL_MULTICAST_TTL` gives one. So a whole vehicle runs on one host with no setup. A node, and each tool, stops with a message when `CONTROL_MULTICAST_IF` is not an interface's address.

### Shared memory

`TripleBuffer<T>` holds three slots. The writer fills `Back()` and calls `Publish()`; the reader calls `Take()`, which reports whether something new arrived, and reads `Front()`. Neither ever waits for the other.

A service marked `shared: true` gets one triple buffer, held in the header of the share it carries, and each end calls its `Init` with the service's name. On Linux `Init` maps a shared memory object of that name, `/dev/shm/control.<namespace>.<service>`, which holds the three slots and which slot each side has. Two programs that map it share one buffer, so a flight computer and its guidance run as two processes on two cores. The first to map it sets it up, under a file lock. The object outlives the programs; a receiver drops whatever an earlier run left in it, and `Init` sets the object up again when it was left by a buffer of another size or with one slot held by two sides, as two writers at once leave it.

### Boards

Hardware is reached from blocks, not from the runtime. Each kind of board declares its interface in a header, blocks call it, and each platform defines it:

- `boards/Engine.h` declares what an engine controller's board reads and drives, and `falcon::EngineBoard::Read` and `Write`.
- The engine nodes' `EngineRead` and `EngineWrite` blocks call them. Nothing else in the node knows the board.
- `src/platform/<platform>/boards/falcon/Engine.cpp` defines them. Each vehicle's boards have a folder of their own under `boards/`, named for its namespace, and a vehicle's build takes only its own.

What happens around a cycle is the platform's, not a board's. `main` calls `Platform::PreCycle` before the node's `Dispatch` and `Platform::PostCycle` after it, and each platform defines the pair once, for every node it runs. `PreCycle` runs before the `Cycle` block's wait, since that wait is the first thing `Dispatch` does, so the platform has the rest of the period between its `PreCycle` and the node's first read.

On Linux every board is the same few lines: `Write` sends what the node drives to the `sim` node as one datagram, with the node's name in front, and `Read` takes the newest datagram the sim sent back. The sim node is an ordinary node of the model whose own board, `boards/Sim.h`, is the other end: it reads what every board drove, its blocks fly both stages one cycle, and it writes every board's sensors. So the simulation is reached only through board reads and writes, and the nodes' models and blocks are the ones that would run on hardware.

### Porting

A new platform needs its own `Platform.cpp` (the seven functions), a receiver and a sender class with the same `Init`, `Read` and `Write`, a triple buffer with an `Init` that takes a name, a `main` that calls `PreCycle` and `PostCycle` around each cycle, and a source per board. Each vehicle's Makefile names the platform's folder in `PLATFORM`.

Three things are not finished:

- `inc/runtime/Platform.h` includes the Linux classes directly, so it must be edited to pick another platform's.
- `src/platform/stm32h7` holds only a triple buffer and an empty pyro board for the rocket; the Falcon 9 has no boards there.
- `PreCycle` and `PostCycle` are empty on Linux, so they are called and do nothing yet.

## Implementation

The interface, `inc/runtime/Platform.h`, with its comments left out:

```cpp
namespace Control::Platform
{
	void Init();
	nano_t GetTime();
	void SleepUntil(const nano_t desired);
	void SpinUntil(const nano_t desired);
	bool Stopping();
	void PreCycle();
	void PostCycle();

	using UdpRx = Control::Linux::UdpReceiver;
	using UdpTx = Control::Linux::UdpSender;

	template <typename T>
	using TripleBuffer = Control::Linux::TripleBuffer<T>;
}
```

The Linux `main`, `src/platform/linux/Main.cpp`:

```cpp
#include "Program.h"
#include "platform/linux/Node.h"
#include "runtime/Platform.h"
#include <tuple>

const char* Control::Linux::NodeName()
{
	return Program::NAME;
}

int main()
{
	Control::Platform::Init();

	if (!Program::node_t::Init())
		return 1;
	if (!std::apply([](auto... task) { return (task.Init() && ...); }, Program::tasks_t()))
		return 1;

	while (!Control::Platform::Stopping())
	{
		Control::Platform::PreCycle();
		Program::node_t::Dispatch();
		Control::Platform::PostCycle();
		std::apply([](auto... task) { (task.Dispatch(), ...); }, Program::tasks_t());
	}
	return 0;
}
```

The wait, in `src_falcon/blocks/Cycle.cpp`, with its comments left out:

```cpp
template <falcon::Block::Cycle::Params param>
void falcon::Block::Cycle::Run(const Inputs&, const Outputs& out)
{
	const Control::nano_t end = Control::Platform::GetTime();
	const Control::nano_t next = out.LastCycleTime + param.Period;

	while (Control::Platform::GetTime() < next)
	{
		if constexpr (param.Spin)
			Control::Platform::SpinUntil(next);
		else
			Control::Platform::SleepUntil(next);
	}

	const Control::nano_t wakeup = Control::Platform::GetTime();
	const Control::nano_t cycleTime = wakeup / param.Period * param.Period;
	out.CycleTime = cycleTime;
	// ...
}
```

The triple buffer's `Init`, and what maps the memory behind it:

```cpp
// src/platform/linux/TripleBuffer.h
bool Init(const char* const name)
{
	if (shared == nullptr)
		shared = reinterpret_cast<Shared*>(MapTriple(name, sizeof(Shared)));
	return shared != nullptr;
}

// src/platform/linux/TripleBuffer.cpp
const int file = shm_open(path, O_CREAT | O_RDWR, 0600);
// ...
if (flock(file, LOCK_EX) == 0)
{
	if (ftruncate(file, static_cast<off_t>(size)) == 0)
		mapped = mmap(nullptr, size, PROT_READ | PROT_WRITE, MAP_SHARED, file, 0);
	// ...
	flock(file, LOCK_UN);
}
```

An engine's board: its interface, a block that calls it, and the Linux definition:

```cpp
// src_falcon/boards/Engine.h
namespace falcon::EngineBoard
{
	struct Inputs
	{
		float pressure;
		float gimbal;
	};

	struct Outputs
	{
		bool valve;
		bool igniter;
		float throttle;
		float gimbal;
	};

	bool Read(Inputs& in);

	bool Write(const Outputs& out);
}

// src_falcon/blocks/engine/EngineRead.cpp
void falcon::Block::EngineRead::Run(const Inputs&, const Outputs& out)
{
	falcon::EngineBoard::Inputs read;
	if (!falcon::EngineBoard::Read(read))
		return;

	out.chamber.pressure = read.pressure;
	out.gimbal.position = read.gimbal;
}

// src/platform/linux/boards/falcon/Engine.cpp
bool falcon::EngineBoard::Read(Inputs& in)
{
	return Control::Linux::SimLink::Receive(in);
}

bool falcon::EngineBoard::Write(const Outputs& out)
{
	return Control::Linux::SimLink::Send(out);
}
```

The sim's board is built from the others, each board's outputs its inputs. Its node runs `SimRead`, the physics blocks `Actuators`, `Engines` and `Vehicle`, then `SimWrite`:

```cpp
// src_falcon/boards/Sim.h
struct Inputs
{
	EngineBoard::Outputs engine[ENGINES];
	FinBoard::Outputs fin[FINS];
	GncBoard::Outputs gnc[STAGES];
	BoostMechBoard::Outputs boost_mech;
	UpperMechBoard::Outputs upper_mech;
	AftsBoard::Outputs afts[STAGES];
	PadBoard::Outputs pad;
};
```

The build's part, in `src_falcon/Makefile`:

```make
PLATFORM := ../src/platform/linux

COMPILE = $(CXX) -I. -I../inc -I../src -I$(GEN) -MMD -MP -O2 -g -Wall -Wextra -std=c++20 -fno-exceptions -fno-rtti

SOURCES := $(shell find blocks nodes/*/blocks -name '*.cpp')
SHARED := $(filter-out $(PLATFORM)/Main.cpp,$(wildcard $(PLATFORM)/*.cpp)) $(shell find $(PLATFORM)/boards/$(NAMESPACE) -name '*.cpp')

$(OBJ)/main/%.o: $(PLATFORM)/Main.cpp
	$(COMPILE) -I$(GEN)/$(NAMESPACE)/$* -c $< -o $@
```
