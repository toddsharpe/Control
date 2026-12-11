#pragma once

#include "runtime/Board.h"
#include "runtime/Node.h"
#include "runtime/Platform.h"
#include "runtime/Time.h"
#include <cstdint>

namespace Control
{
	/**
	 * A runner that is a node, which runs on its board, rather than a task beside one: only a node says whether it has tasks.
	 */
	template <typename T>
	concept OnBoard = requires { T::HAS_TASKS; };

	/**
	 * Runs a node or task at its period on the platform's clock from a start until the platform asks it to stop or the duration passes: each cycle runs at its wakeup quantized to the period, so every runner on a host shares one grid, and a cycle that overruns skips the periods it ran into rather than running them late; a node's board readies before each of its cycles and finishes after; an isolated node spins until each cycle is due and any other runner sleeps; a node is told how long each cycle took from its wakeup, and a thread a platform gives a task runs one.
	 *
	 * @param runner The node or task.
	 * @param start When to wake first, its first cycle running at the period that falls in.
	 * @param duration How long to run, 0 for until the platform stops it.
	 *
	 * @return The cycles run.
	 */
	template <Runner T_runner>
	uint64_t Pace(T_runner& runner, const nano_t start, const nano_t duration)
	{
		uint64_t cycles = 0;
		nano_t next = start;
		while (!Platform::Stopping())
		{
			if constexpr (requires { requires T_runner::ISOLATED; })
				Platform::SpinUntil(next);
			else
				Platform::SleepUntil(next);
			//A signal can end the wait early, as Ctrl-C does before the loop sees it.
			const nano_t woke = Platform::GetTime();
			if (woke < next)
				continue;

			const nano_t now = woke - woke % T_runner::PERIOD;
			if (duration > 0 && now - start >= duration)
				break;

			if constexpr (OnBoard<T_runner>)
				Board::PreCycle();
			runner.Cycle(now);
			if constexpr (OnBoard<T_runner>)
				Board::PostCycle();
			if constexpr (requires { runner.Took(woke); })
				runner.Took(Platform::GetTime() - woke);
			next = now + T_runner::PERIOD;
			cycles++;
		}

		return cycles;
	}

	/**
	 * Starts the platform, then runs a node at its period on the platform's clock from now until the platform asks it to stop or the duration passes.
	 *
	 * @param runner The node.
	 * @param duration How long to run, 0 for until the platform stops it.
	 *
	 * @return The cycles run.
	 */
	template <Runner T_runner>
	uint64_t Run(T_runner& runner, const nano_t duration)
	{
		Platform::Init();
		return Pace(runner, Platform::GetTime(), duration);
	}
}
