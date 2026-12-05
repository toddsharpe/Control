#include "demo/fc/Node.h"
#include <algorithm>
#include <cmath>

namespace
{
	/**
	 * Gravity, in m/s².
	 */
	constexpr float G = 9.81f;

	/**
	 * The motor's acceleration net of gravity, in m/s².
	 */
	constexpr float THRUST = 60.0f;

	/**
	 * How long the motor burns, in seconds.
	 */
	constexpr float BURN = 1.6f;

	/**
	 * The fastest a rocket falls with no chute, in m/s.
	 */
	constexpr float TERMINAL = -60.0f;

	/**
	 * The descent rate under the drogue, in m/s.
	 */
	constexpr float DROGUE = -30.0f;

	/**
	 * The descent rate under the main, in m/s.
	 */
	constexpr float MAIN = -8.0f;

	/**
	 * How long a chute takes to slow the rocket to its rate, as a time constant in seconds.
	 */
	constexpr float OPENING = 0.5f;

	/**
	 * One cycle, in seconds.
	 */
	constexpr float DT = 1.0f / demo::fc::Node::RATE;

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

	/**
	 * Gives the speed a falling rocket settles toward, which the chutes the pyro board fired slow.
	 *
	 * @param in fc's inputs.
	 *
	 * @return The velocity, in m/s.
	 */
	float descent(const demo::fc::Inputs& in)
	{
		if (in.pyro.Channel1.Fired)
			return MAIN;
		if (in.pyro.Channel0.Fired)
			return DROGUE;
		return TERMINAL;
	}
}

void demo::fc::Step(const Inputs& in, State& state, const control::nano_t now)
{
	/*
	 * Step 1: Light the motor the commanded delay after arming.
	 */
	const control::nano_t delay = static_cast<control::nano_t>(in.Cmd.Delay * control::SECOND);
	if (in.Flight.CurrentState == Flight_State::Armed && !state.Sim.Lit && now - in.Flight.StateEntryTime >= delay)
	{
		state.Sim.Lit = true;
		state.Sim.Burn = BURN;
	}

	/*
	 * Step 2: Fly: thrust while it burns, then gravity, the chutes holding the fall to their rates.
	 */
	const float before = state.Sim.Velocity;
	const bool flying = state.Sim.Altitude > 0.0f || state.Sim.Burn > 0.0f;
	if (state.Sim.Burn > 0.0f)
	{
		state.Sim.Velocity += THRUST * DT;
		state.Sim.Burn = std::max(state.Sim.Burn - DT, 0.0f);
	}
	else if (flying)
	{
		const float target = descent(in);
		if (before > target)
			state.Sim.Velocity = std::max(before - G * DT, target);
		else
			state.Sim.Velocity = before + (target - before) * (DT / OPENING);
	}
	state.Sim.Altitude += state.Sim.Velocity * DT;
	if (state.Sim.Altitude <= 0.0f && state.Sim.Lit)
	{
		state.Sim.Altitude = 0.0f;
		state.Sim.Velocity = 0.0f;
	}

	/*
	 * Step 3: Read the sensors off the flight, the accelerometer feeling thrust and drag but not gravity's pull.
	 */
	const float accel = flying ? (state.Sim.Velocity - before) / DT : 0.0f;
	state.Baro.Altitude = state.Sim.Altitude;
	state.Baro.Pressure = pressure(state.Sim.Altitude);
	state.Baro.Velocity = state.Sim.Velocity;
	state.Imu.Accel[2] = accel + G;
	state.Stats.Apogee = std::max(state.Stats.Apogee, state.Sim.Altitude);

	/*
	 * Step 4: Run the one detector the machine's phase enables.
	 */
	if (in.Flight.Enabled.launch)
		state.Detect.Launch = state.Imu.Accel[2] > 3.0f * G;
	if (in.Flight.Enabled.burnout)
		state.Detect.Burnout = state.Imu.Accel[2] < 0.5f * G;
	if (in.Flight.Enabled.apogee)
		state.Detect.Apogee = state.Baro.Velocity < 0.0f;
	if (in.Flight.Enabled.landed)
		state.Detect.Landed = state.Baro.Altitude <= 0.0f;
}
