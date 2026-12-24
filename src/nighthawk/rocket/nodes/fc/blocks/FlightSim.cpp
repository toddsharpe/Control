#include "nighthawk/rocket/nodes/fc/blocks/FlightSim_block.h"
#include "ctrl_rt/Time.h"
#include <algorithm>
#include <cmath>
#include <cstdio>

// The rocket flies here, in fc1, until it has sensors of its own: the motor lights when pyro1 reports its igniter fired, and the fins turn it as they hold their positions.
namespace
{
	constexpr float G = 9.81f;

	// The motor's push, in m/s², and how long it burns, in s.
	constexpr float THRUST = 40.0f;
	constexpr float BURN = 2.5f;

	// The parachute's descent rate, in m/s, and how long it takes to open, in s.
	constexpr float CHUTE = -15.0f;
	constexpr float OPENING = 0.5f;

	// The turn a degree of fin gives, in deg/s² per (m/s)² of airspeed.
	constexpr float FIN_GAIN = 0.01f;

	// What the fins have to fight: the motor's misalignment in pitch, in deg/s², the yaw rate the rocket leaves the pad with, in deg/s, and the fins' cant in roll, in deg/s² per (m/s)².
	constexpr float MISALIGNMENT = 3.0f;
	constexpr float TIPOFF = 4.0f;
	constexpr float CANT = 0.0005f;

	// How fast the air damps a turn, per second per m/s.
	constexpr float DAMPING = 0.004f;

	enum Axis
	{
		PITCH,
		YAW,
		ROLL
	};
}

template <nighthawk::Block::FlightSim::Params>
bool nighthawk::Block::FlightSim::Init(const Inputs&, const Outputs& out)
{
	out.imu.accel = G;
	return true;
}

template <nighthawk::Block::FlightSim::Params param>
void nighthawk::Block::FlightSim::Run(const Inputs& in, const Outputs& out)
{
	constexpr float dt = static_cast<float>(param.Period) / Control::SECOND;

	if (!out.Lit && in.Fired)
	{
		out.Lit = true;
		out.Burn = BURN;
		out.Rate[YAW] = TIPOFF;
		printf("motor lit\n");
	}

	const bool thrusting = out.Burn > 0.0f;
	const bool flying = thrusting || out.Altitude > 0.0f;
	float accel = 0.0f;
	if (thrusting)
	{
		accel = THRUST - G;
		out.Burn = std::max(out.Burn - dt, 0.0f);
	}
	else if (flying && in.Chute)
	{
		accel = (CHUTE - out.Velocity) / OPENING;
	}
	else if (flying)
	{
		accel = -G;
	}

	out.Velocity += accel * dt;
	out.Altitude += out.Velocity * dt;
	if (out.Altitude <= 0.0f)
	{
		out.Altitude = 0.0f;
		out.Velocity = 0.0f;
	}

	// Fins 1 and 3 face each other across the pitch axis, 2 and 4 across yaw; a pair turned opposite ways pitches or yaws, every fin turned one way rolls.
	const float q = out.Velocity * out.Velocity;
	const float fins[3] = { (in.Fin1 - in.Fin3) / 2.0f, (in.Fin2 - in.Fin4) / 2.0f, (in.Fin1 + in.Fin2 + in.Fin3 + in.Fin4) / 4.0f };
	for (int axis = PITCH; axis <= ROLL; axis++)
	{
		if (!flying)
		{
			out.Rate[axis] = 0.0f;
			continue;
		}

		float torque = FIN_GAIN * q * fins[axis] - DAMPING * std::fabs(out.Velocity) * out.Rate[axis];
		if (axis == PITCH && thrusting)
			torque += MISALIGNMENT;
		if (axis == ROLL)
			torque += CANT * q;
		if (in.Chute)
			torque -= out.Rate[axis] / OPENING;
		out.Rate[axis] += torque * dt;
	}

	out.imu.accel = (flying ? accel : 0.0f) + G;
	out.imu.gyro.pitch = out.Rate[PITCH];
	out.imu.gyro.yaw = out.Rate[YAW];
	out.imu.gyro.roll = out.Rate[ROLL];
	out.baro.altitude = out.Altitude;
}

#include "nighthawk/rocket/nodes/fc/blocks/instances/FlightSim_block.h"
