#pragma once

#include "control/Time.h"

namespace demo
{
	/**
	 * Flies the model in one process on simulated time: a bus carries every frame, and an operator arms the vehicle and launches it.
	 *
	 * @param duration How long to fly.
	 */
	void Fly(const control::nano_t duration);
}
