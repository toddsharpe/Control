#include "demo/calc/Actuator.h"
#include <algorithm>
#include <cmath>

namespace
{
	/**
	 * The fastest the actuator moves the gimbal while holding or tracking, in deg/s.
	 */
	constexpr float SLEW = 30.0f;

	/**
	 * How fast the actuator moves the gimbal while homing, in deg/s.
	 */
	constexpr float HOMING_SLEW = 10.0f;

	/**
	 * The furthest the gimbal travels either way, in degrees.
	 */
	constexpr float TRAVEL = 5.0f;

	/**
	 * How close to centre counts as home, in degrees.
	 */
	constexpr float HOME = 0.01f;

	/**
	 * The current the actuator draws standing still, in amps.
	 */
	constexpr float IDLE = 0.2f;

	/**
	 * The current the actuator draws per deg/s of motion, in amps.
	 */
	constexpr float PER_RATE = 0.05f;
}

void demo::calc::Actuator::Run(const Inputs& in, const Outputs& out, const Params& param, const control::cycle_t& cycle)
{
	const float dt = cycle.Dt();

	/*
	 * Step 1: Pick the target and rate the phase calls for, standing still in none.
	 */
	const bool moving = in.Drive.Enabled.home || in.Drive.Enabled.center || in.Drive.Enabled.track;
	const float target = in.Drive.Enabled.track ? std::clamp(in.fc.Gnc.Gimbal[param.Gimbal], -TRAVEL, TRAVEL) : 0.0f;
	const float slew = in.Drive.Enabled.home ? HOMING_SLEW : SLEW;

	/*
	 * Step 2: Move toward the target no faster than the slew allows.
	 */
	const float step = moving ? std::clamp(target - out.Axis.Position, -slew * dt, slew * dt) : 0.0f;
	out.Axis.Position += step;
	out.Axis.Velocity = step / dt;

	/*
	 * Step 3: Count the axis homed once it reaches centre.
	 */
	if (in.Drive.Enabled.home && std::fabs(out.Axis.Position) < HOME)
	{
		out.Axis.Position = 0.0f;
		out.Axis.Homed = true;
	}

	out.Axis.Current = IDLE + PER_RATE * std::fabs(out.Axis.Velocity);
}
