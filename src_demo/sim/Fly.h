#pragma once

#include "runtime/Time.h"

namespace Demo
{
	/**
	 * Flies the model in one process on simulated time: a bus carries every frame, and an operator arms the vehicle and launches it.
	 *
	 * @param duration How long to fly.
	 */
	void Fly(const Control::nano_t duration);
}
