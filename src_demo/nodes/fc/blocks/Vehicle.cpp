#include "demo/nodes/fc/blocks/Vehicle_block.h"
#include "runtime/Time.h"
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

template <demo::Block::Vehicle::Params>
bool demo::Block::Vehicle::Init(const Inputs&, const Outputs& out)
{
	/*
	 * Step 1: Start the rocket at rest on the pad and unlit, its sensors reading the ground's pressure and one g.
	 */
	out.baro.pressure = pressure(0.0f);
	out.imu.accel[2] = G;
	return true;
}

template <demo::Block::Vehicle::Params param>
void demo::Block::Vehicle::Run(const Inputs& in, const Outputs& out)
{
	const float dt = static_cast<float>(param.Period) / Control::SECOND;

	/*
	 * Step 1: Light the engine once the pyro board reports its igniter fired, the rocket leaving the pad with a little yaw.
	 */
	if (!out.Lit && in.pyro1.igniter.fired)
	{
		out.Lit = true;
		out.Burn = BURN;
		out.Rate[1] = TIPOFF;
	}

	/*
	 * Step 2: Climb on the engine, coast on gravity, and fall under the parachute once the flight computer is descending.
	 */
	const float before = out.Velocity;
	const bool thrusting = out.Burn > 0.0f;
	const bool flying = out.Altitude > 0.0f || thrusting;
	const bool chute = in.flight.current_state == fc::flight_State::Descent || in.flight.current_state == fc::flight_State::Landed;
	if (thrusting)
	{
		out.Velocity += THRUST * dt;
		out.Burn = std::max(out.Burn - dt, 0.0f);
	}
	else if (flying && chute)
	{
		out.Velocity += (DESCENT - out.Velocity) * (dt / OPENING);
	}
	else if (flying)
	{
		out.Velocity -= G * dt;
	}
	out.Altitude += out.Velocity * dt;
	if (out.Altitude <= 0.0f && out.Lit)
	{
		out.Altitude = 0.0f;
		out.Velocity = 0.0f;
	}

	/*
	 * Step 3: Turn each axis by where its motor actually holds the gimbal while the engine thrusts, and let the air damp it after.
	 */
	const float gimbal[2] = { in.motor1.axis.position, in.motor2.axis.position };
	for (int axis = 0; axis < 2; axis++)
	{
		if (thrusting)
			out.Rate[axis] += (GIMBAL_GAIN * gimbal[axis] + (axis == 0 ? MISALIGNMENT : 0.0f)) * dt;
		else if (flying)
			out.Rate[axis] *= 1.0f - DAMPING * dt;
		out.Angle[axis] += out.Rate[axis] * dt;
	}

	/*
	 * Step 4: Read the sensors off the flight, the accelerometer feeling thrust and drag but not gravity's pull.
	 */
	const float accel = flying ? (out.Velocity - before) / dt : 0.0f;
	out.baro.altitude = out.Altitude;
	out.baro.pressure = pressure(out.Altitude);
	out.imu.accel[2] = accel + G;
	out.imu.gyro[0] = out.Rate[0];
	out.imu.gyro[1] = out.Rate[1];
}

#include "demo/nodes/fc/blocks/instances/Vehicle_block.h"
