#pragma once

#include "control/Node.h"
#include "control/Platform.h"
#include "control/Time.h"
#include <cstdint>

namespace control
{
	/**
	 * Runs a node at its period on the platform's clock until the platform asks it to stop or the duration passes, each deadline from the schedule so lateness never accumulates.
	 *
	 * @param runner The node.
	 * @param duration How long to run, 0 for until the platform stops it.
	 *
	 * @return The cycles run.
	 */
	template <Runner T_runner>
	uint64_t Run(T_runner& runner, const nano_t duration)
	{
		platform::Init();
		const nano_t start = platform::GetTime();
		uint64_t cycles = 0;
		while (!platform::Stopping())
		{
			const nano_t deadline = start + static_cast<nano_t>(cycles) * T_runner::PERIOD;
			if (duration > 0 && deadline - start >= duration)
				break;

			platform::SleepUntil(deadline);
			runner.Cycle(deadline);
			cycles++;
		}

		return cycles;
	}
}
