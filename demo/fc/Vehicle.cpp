#include "demo/fc/Vehicle.h"
#include <algorithm>
#include <cmath>

namespace
{
	/**
	 * Gravity, in m/s².
	 */
	constexpr float G = 9.81f;

	/**
	 * The engine's acceleration net of gravity, in m/s².
	 */
	constexpr float THRUST = 30.0f;

	/**
	 * How long the engine burns, in seconds.
	 */
	constexpr float BURN = 2.5f;

	/**
	 * The descent rate under the parachute the flight computer opens at apogee, in m/s.
	 */
	constexpr float DESCENT = -12.0f;

	/**
	 * How long the parachute takes to slow the rocket to its rate, as a time constant in seconds.
	 */
	constexpr float OPENING = 0.5f;

	/**
	 * How fast a degree of gimbal turns the rocket while the engine thrusts, in deg/s² per degree.
	 */
	constexpr float GIMBAL_GAIN = 6.0f;

	/**
	 * The pitch the engine's misalignment adds while it thrusts, in deg/s², which control has to trim out.
	 */
	constexpr float MISALIGNMENT = 0.8f;

	/**
	 * The yaw rate the rocket leaves the pad with, in deg/s, which control has to stop.
	 */
	constexpr float TIPOFF = 4.0f;

	/**
	 * How fast the air damps the rocket's turning once the engine is out, per second.
	 */
	constexpr float DAMPING = 0.3f;

	/**
	 * Gives the air pressure at an altitude, by the standard atmosphere.
	 *
	 * @param altitude The altitude, in metres.
	 *
	 * @return The pressure, in pascals.
	 */
	float pressure(const float altitude)
	{
		return 101325.0f * std::pow(1.0f - 2.25577e-5f * altitude, 5.25588f);
	}
}

void demo::vehicle::Fly(const fc::Inputs& in, fc::State& state, const float dt)
{
	/*
	 * Step 1: Light the engine once the pyro board reports its igniter fired, the rocket leaving the pad with a little yaw.
	 */
	if (!state.Sim.Lit && in.pyro.Igniter.Fired)
	{
		state.Sim.Lit = true;
		state.Sim.Burn = BURN;
		state.Sim.Rate[1] = TIPOFF;
	}

	/*
	 * Step 2: Climb on the engine, coast on gravity, and fall under the parachute once the flight computer is descending.
	 */
	const float before = state.Sim.Velocity;
	const bool thrusting = state.Sim.Burn > 0.0f;
	const bool flying = state.Sim.Altitude > 0.0f || thrusting;
	const bool chute = in.Flight.CurrentState == fc::Flight_State::Descent || in.Flight.CurrentState == fc::Flight_State::Landed;
	if (thrusting)
	{
		state.Sim.Velocity += THRUST * dt;
		state.Sim.Burn = std::max(state.Sim.Burn - dt, 0.0f);
	}
	else if (flying && chute)
	{
		state.Sim.Velocity += (DESCENT - state.Sim.Velocity) * (dt / OPENING);
	}
	else if (flying)
	{
		state.Sim.Velocity -= G * dt;
	}
	state.Sim.Altitude += state.Sim.Velocity * dt;
	if (state.Sim.Altitude <= 0.0f && state.Sim.Lit)
	{
		state.Sim.Altitude = 0.0f;
		state.Sim.Velocity = 0.0f;
	}

	/*
	 * Step 3: Turn each axis by where its motor actually holds the gimbal while the engine thrusts, and let the air damp it after.
	 */
	const float gimbal[2] = { in.motor1.Axis.Position, in.motor2.Axis.Position };
	for (int axis = 0; axis < 2; axis++)
	{
		if (thrusting)
			state.Sim.Rate[axis] += (GIMBAL_GAIN * gimbal[axis] + (axis == 0 ? MISALIGNMENT : 0.0f)) * dt;
		else if (flying)
			state.Sim.Rate[axis] *= 1.0f - DAMPING * dt;
		state.Sim.Angle[axis] += state.Sim.Rate[axis] * dt;
	}

	/*
	 * Step 4: Read the sensors off the flight, the accelerometer feeling thrust and drag but not gravity's pull.
	 */
	const float accel = flying ? (state.Sim.Velocity - before) / dt : 0.0f;
	state.Baro.Altitude = state.Sim.Altitude;
	state.Baro.Pressure = pressure(state.Sim.Altitude);
	state.Imu.Accel[2] = accel + G;
	state.Imu.Gyro[0] = state.Sim.Rate[0];
	state.Imu.Gyro[1] = state.Sim.Rate[1];
}
