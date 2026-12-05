#include "demo/fc/Gnc.h"
#include <algorithm>

namespace
{
	/**
	 * The degrees of gimbal control commands per degree of error.
	 */
	constexpr float KP = 1.0f;

	/**
	 * The degrees of gimbal control commands per degree a second of rate, which damps the turn.
	 */
	constexpr float KD = 0.6f;

	/**
	 * The furthest either gimbal travels, in degrees.
	 */
	constexpr float TRAVEL = 5.0f;

	/**
	 * How long the boost flies straight up before pitching over, in seconds.
	 */
	constexpr float VERTICAL = 0.5f;

	/**
	 * The pitch guidance turns to after the vertical climb, in degrees.
	 */
	constexpr float PITCH_OVER = 3.0f;
}

void demo::gnc::Navigate(fc::State& state, const float dt)
{
	state.Nav.Velocity = (state.Baro.Altitude - state.Nav.Altitude) / dt;
	state.Nav.Altitude = state.Baro.Altitude;
	for (int axis = 0; axis < 2; axis++)
	{
		state.Nav.Rate[axis] = state.Imu.Gyro[axis];
		state.Nav.Angle[axis] += state.Imu.Gyro[axis] * dt;
	}
}

void demo::gnc::Guide(fc::State& state, const float dt)
{
	state.Stats.BoostTime += dt;
	state.Gnc.Target[0] = state.Stats.BoostTime < VERTICAL ? 0.0f : PITCH_OVER;
	state.Gnc.Target[1] = 0.0f;
}

void demo::gnc::Control(fc::State& state)
{
	for (int axis = 0; axis < 2; axis++)
	{
		const float command = KP * (state.Gnc.Target[axis] - state.Nav.Angle[axis]) - KD * state.Nav.Rate[axis];
		state.Gnc.Gimbal[axis] = std::clamp(command, -TRAVEL, TRAVEL);
	}
}

void demo::gnc::Center(fc::State& state)
{
	state.Gnc.Gimbal[0] = 0.0f;
	state.Gnc.Gimbal[1] = 0.0f;
}
