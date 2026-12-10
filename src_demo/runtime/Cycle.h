#pragma once

#include "runtime/Time.h"
#include <cstdint>

namespace Control
{
	/**
	 * The view a physical node's cycle figures are written through, by their fields' names, which its views bind to its inputs as the program compiles: the time each cycle runs at, its wakeup quantized to the period, the periods skipped since the first, and the longest a cycle has taken from its wakeup.
	 */
	struct cycle_view_t
	{
		struct Cycle_t
		{
			nano_t& ControlTime;
			uint32_t& SkippedCycles;
			nano_t& MaxCycleTime;
		} Cycle;
	};
}
