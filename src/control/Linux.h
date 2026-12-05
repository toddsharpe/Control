#pragma once

#include "control/Node.h"
#include "control/Time.h"
#include <cstdint>

namespace control::posix
{
	/**
	 * Reads the monotonic clock, which every process on the host shares.
	 *
	 * @return The time.
	 */
	nano_t Now();

	/**
	 * Has Ctrl-C and SIGTERM ask a run to stop, rather than end the process mid-cycle.
	 */
	void CatchStop();

	/**
	 * Checks whether a stop was asked for.
	 *
	 * @return true once Ctrl-C or SIGTERM arrived.
	 */
	bool Stopping();

	/**
	 * Sleeps until a time on the monotonic clock.
	 *
	 * @param deadline The time.
	 */
	void SleepUntil(const nano_t deadline);

	/**
	 * Runs a node at its period until Ctrl-C or the duration passes, each deadline from the schedule so lateness never accumulates.
	 *
	 * @param runner The node.
	 * @param duration How long to run, 0 for until Ctrl-C.
	 *
	 * @return The cycles run.
	 */
	template <Runner T_runner>
	uint64_t Run(T_runner& runner, const nano_t duration)
	{
		CatchStop();
		const nano_t start = Now();
		uint64_t cycles = 0;
		while (!Stopping())
		{
			const nano_t deadline = start + static_cast<nano_t>(cycles) * T_runner::PERIOD;
			if (duration > 0 && deadline - start >= duration)
				break;

			SleepUntil(deadline);
			runner.Cycle(deadline);
			cycles++;
		}

		return cycles;
	}
}
