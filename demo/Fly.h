#pragma once

#include "control/Time.h"

namespace demo
{
	/**
	 * Flies the model in one process on simulated time: a bus carries every frame, and an operator sets the delay and arms both boards.
	 *
	 * @param duration How long to fly.
	 */
	void Fly(const control::nano_t duration);
}
