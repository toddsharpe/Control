#pragma once

#include "control/Node.h"
#include "control/Time.h"

namespace control::posix
{
	/**
	 * Reads the monotonic clock, which every process on the host shares.
	 *
	 * @return The time.
	 */
	nano_t Now();

	/**
	 * Runs a node at its period until Ctrl-C or the duration passes, each deadline from the schedule so lateness never accumulates.
	 *
	 * @param runner The node.
	 * @param duration How long to run, 0 for until Ctrl-C.
	 *
	 * @return The cycles run.
	 */
	uint64_t Run(Runner& runner, const nano_t duration);
}
