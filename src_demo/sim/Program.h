#pragma once

#include "runtime/Time.h"
#include "sim/Fly.h"

/**
 * What the demo gives the platform's simulation main: a simulated flight of every node, each node's own exe running ctrlgen's program for it instead.
 */
namespace Program
{
	/**
	 * How long a simulated flight runs when the platform is given no length: long enough for an aborted countdown, a second one, the flight and the landing.
	 */
	inline constexpr Control::nano_t SIM_DURATION = 60 * Control::SECOND;

	/**
	 * Flies every node in one process on simulated time.
	 *
	 * @param duration How long to fly.
	 */
	inline void Simulate(const Control::nano_t duration)
	{
		demo::Fly(duration);
	}
}
