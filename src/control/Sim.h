#pragma once

#include "control/Node.h"
#include "control/Time.h"
#include <numeric>
#include <span>

namespace control
{
	/**
	 * Runs nodes in one process on simulated time, each on its own period, in the order given, so a run repeats exactly.
	 *
	 * @param runners The nodes.
	 * @param duration How long to run.
	 * @param tick Called with the time before each step's nodes run, for whatever the run does from outside, such as an operator's commands.
	 */
	template <typename T_tick>
	inline void Simulate(const std::span<Runner* const> runners, const nano_t duration, T_tick&& tick)
	{
		nano_t step = 0;
		for (const Runner* const runner : runners)
			step = std::gcd(step, runner->Period());

		for (nano_t now = 0; now < duration; now += step)
		{
			tick(now);
			for (Runner* const runner : runners)
			{
				if (now % runner->Period() == 0)
					runner->Cycle(now);
			}
		}
	}
}
