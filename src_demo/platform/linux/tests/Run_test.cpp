#include "Asserts.h"
#include "check/Model.h"
#include "runtime/Board.h"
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
	 * How many cycles the board readied and finished, and whether one came out of turn: a finish with no ready before it, or a ready before the last finished.
	 */
	uint64_t readied = 0;
	uint64_t finished = 0;
	bool misordered = false;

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

	/**
	 * A runner the loop spins for, as it does an isolated node, keeping the time of each cycle and when it woke for it.
	 */
	struct Spinner
	{
		static constexpr Control::nano_t PERIOD = 2 * Control::MILLISECOND;
		static constexpr bool ISOLATED = true;

		Control::nano_t times[16] = {};
		Control::nano_t woke[16] = {};
		size_t cycles = 0;

		void Cycle(const Control::nano_t now)
		{
			woke[cycles] = Control::Platform::GetTime();
			times[cycles++] = now;
		}
	};
}

void Control::Board::PreCycle()
{
	misordered |= readied != finished;
	readied++;
}

void Control::Board::PostCycle()
{
	misordered |= finished + 1 != readied;
	finished++;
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
	 * Step 2: Keep a node's cycle figures from the loop: its time quantized, and the longest a cycle took, which only a loop on a clock measures; and ready its board before each cycle and finish it after, where the recorder, no node, left the board alone.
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
	AssertEqual(readied, ran);
	AssertEqual(finished, ran);
	Assert(!misordered);
	AssertEqual(alpha.Inputs().cycle.control_time % check::alpha1::Node::PERIOD, 0);
	Assert(alpha.Inputs().cycle.max_cycle_time > 0);

	/*
	 * Step 3: Spin until a time without yielding the core, never returning before it, and pace an isolated runner so, each cycle on the same grid once it is due; alpha's file makes it isolated and beta's leaves it sleeping; the spinner, no node, leaves the board alone too.
	 */
	static_assert(check::alpha1::Node::ISOLATED && !check::beta1::Node::ISOLATED && decltype(alpha)::ISOLATED);
	const Control::nano_t due = Control::Platform::GetTime() + Control::MILLISECOND;
	Control::Platform::SpinUntil(due);
	Assert(Control::Platform::GetTime() >= due);
	Spinner spinner;
	const uint64_t spun = Control::Pace(spinner, Control::Platform::GetTime(), 6 * Spinner::PERIOD);
	AssertEqual(spun, spinner.cycles);
	Assert(spinner.cycles >= 4);
	for (size_t k = 0; k < spinner.cycles; k++)
	{
		AssertEqual(spinner.times[k] % Spinner::PERIOD, 0);
		Assert(spinner.woke[k] >= spinner.times[k]);
	}
	AssertEqual(readied, ran);
}
