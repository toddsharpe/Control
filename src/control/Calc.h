#pragma once

#include "control/Time.h"

namespace Control
{
	/**
	 * The cycle a calc runs in: its time and the period of the node running it.
	 */
	struct cycle_t
	{
		/**
		 * The cycle's time.
		 */
		nano_t now;

		/**
		 * The time between the node's cycles.
		 */
		nano_t period;

		/**
		 * Gives the period in seconds, which a calc integrating over a cycle steps by.
		 *
		 * @return The period, in seconds.
		 */
		constexpr float Dt() const
		{
			return static_cast<float>(period) / SECOND;
		}
	};
}
