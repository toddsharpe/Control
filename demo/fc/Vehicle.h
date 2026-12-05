#pragma once

#include "demo/fc/State.h"

namespace demo::vehicle
{
	/**
	 * Flies the simulated rocket one cycle and reads its sensors: the engine lights when the pyro board says its igniter fired, and each axis turns by where its motor holds the gimbal.
	 *
	 * @param in The flight computer's inputs, which hold the pyro board's and the motors' reports.
	 * @param[in,out] state The flight computer's fields, whose Sim group is the truth and whose Baro and Imu groups are the sensors.
	 * @param dt One cycle, in seconds.
	 */
	void Fly(const fc::Inputs& in, fc::State& state, const float dt);
}
