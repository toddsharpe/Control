#pragma once

#include "control/Time.h"
#include "demo/Fly.h"
#include "demo/Model.h"

/**
 * What the demo gives a platform's main: the nodes it can run, and a simulated flight of them all.
 */
namespace program
{
	/**
	 * The nodes a platform can run, one per process or board.
	 */
	using nodes_t = demo::Nodes;

	/**
	 * How long a simulated flight runs when the platform is given no length: long enough to land and safe.
	 */
	inline constexpr control::nano_t SIM_DURATION = 60 * control::SECOND;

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
