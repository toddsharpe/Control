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
		struct cycle_t
		{
			nano_t& control_time;
			uint32_t& skipped_cycles;
			nano_t& max_cycle_time;
		} cycle;
	};
}
