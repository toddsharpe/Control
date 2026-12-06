#pragma once

#include "control/Time.h"
#include "demo/Fly.h"

/**
 * What the demo gives the platform's simulation main: a simulated flight of every node, each node's own exe running ctrlgen's program for it instead.
 */
namespace program
{
	/**
	 * How long a simulated flight runs when the platform is given no length: long enough to land and safe.
	 */
	inline constexpr control::nano_t SIM_DURATION = 50 * control::SECOND;

	/**
	 * Flies every node in one process on simulated time.
	 *
	 * @param duration How long to fly.
	 */
	inline void Simulate(const control::nano_t duration)
	{
		demo::Fly(duration);
	}
}
