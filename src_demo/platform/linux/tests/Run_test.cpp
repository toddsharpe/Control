#include "Asserts.h"
#include "check/Model.h"
#include "runtime/Node.h"
#include "runtime/Platform.h"
#include "runtime/Run.h"
#include "sim/Bus.h"
#include <chrono>
#include <cstdio>
#include <thread>

namespace
{
	/**
	 * A runner that keeps the time of each cycle and how long the loop said each took, its third overrunning by two and a half periods.
	 */
	struct Recorder
	{
		static constexpr Control::nano_t PERIOD = 2 * Control::MILLISECOND;

		Control::nano_t times[16] = {};
		Control::nano_t took[16] = {};
		size_t cycles = 0;
		size_t told = 0;

		void Cycle(const Control::nano_t now)
		{
			times[cycles++] = now;
			if (cycles == 3)
				std::this_thread::sleep_for(std::chrono::nanoseconds(5 * PERIOD / 2));
		}

		void Took(const Control::nano_t duration)
		{
			took[told++] = duration;
		}
	};
}

void RunTests()
{
	/*
	 * Step 1: Run each cycle at its wakeup quantized to the period on the platform's clock, telling the runner how long each took, and skip the periods an overrun ran into rather than running them late.
	 */
	Recorder recorder;
	const uint64_t cycles = Control::Pace(recorder, Control::Platform::GetTime(), 8 * Recorder::PERIOD);
	AssertEqual(cycles, recorder.cycles);
	AssertEqual(recorder.told, recorder.cycles);
	Assert(recorder.cycles >= 4);
	for (size_t k = 0; k < recorder.cycles; k++)
	{
		AssertEqual(recorder.times[k] % Recorder::PERIOD, 0);
		if (k > 0)
			Assert(recorder.times[k] > recorder.times[k - 1]);
	}
	Assert(recorder.took[2] >= 5 * Recorder::PERIOD / 2);
	Assert(recorder.times[3] - recorder.times[2] >= 2 * Recorder::PERIOD);

	/*
	 * Step 2: Keep a node's cycle figures from the loop: its time quantized, and the longest a cycle took, which only a loop on a clock measures.
	 */
	using bus_t = Sim::Bus<check::NODE_COUNT>;
	static bus_t bus;
	bus_t::Port port = bus.Attach(check::alpha1::INDEX, check::alpha1::LISTENS);
	FILE* const shown = stdout;
	stdout = fopen("/dev/null", "w");
	auto alpha = Control::MakeNode<check::alpha1::Node>(port);
	const uint64_t ran = Control::Pace(alpha, Control::Platform::GetTime(), 3 * check::alpha1::Node::PERIOD);
	fclose(stdout);
	stdout = shown;
	AssertEqual(ran, alpha.Cycles());
	AssertEqual(alpha.Inputs().cycle.control_time % check::alpha1::Node::PERIOD, 0);
	Assert(alpha.Inputs().cycle.max_cycle_time > 0);
}
