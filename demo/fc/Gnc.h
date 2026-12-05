#pragma once

#include "demo/fc/State.h"

namespace demo::gnc
{
	/**
	 * Estimates altitude and climb from the barometer, and pitch and yaw by integrating the gyros.
	 *
	 * @param[in,out] state The flight computer's fields.
	 * @param dt One cycle, in seconds.
	 */
	void Navigate(fc::State& state, const float dt);

	/**
	 * Sets the pitch and yaw targets: straight up for the first half second of the boost, then a three-degree pitch-over.
	 *
	 * @param[in,out] state The flight computer's fields.
	 * @param dt One cycle, in seconds.
	 */
	void Guide(fc::State& state, const float dt);

	/**
	 * Commands each axis's gimbal by a PD law on its error and rate, limited to the gimbal's travel.
	 *
	 * @param[in,out] state The flight computer's fields.
	 */
	void Control(fc::State& state);

	/**
	 * Centres both gimbals, which is what control commands when it is not flying the rocket.
	 *
	 * @param[in,out] state The flight computer's fields.
	 */
	void Center(fc::State& state);
}
