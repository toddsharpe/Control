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

	/**
	 * The most current a healthy actuator draws, in amps.
	 */
	constexpr float MAX_CURRENT = 2.0f;
}

template <demo::Calc::Actuator::Params>
void demo::Calc::Actuator::Init(const Inputs&, const Outputs&)
{
	/*
	 * Step 1: Start from the defaults, the gimbal at its Start, its position's default, and not yet homed.
	 */
}

template <demo::Calc::Actuator::Params>
void demo::Calc::Actuator::Run(const Inputs& in, const Outputs& out, const Control::cycle_t& cycle)
{
	const float dt = cycle.Dt();

	/*
	 * Step 1: Pick the target and rate the phase calls for, standing still in none.
	 */
	const bool moving = in.Home || in.Center || in.Track;
	const float target = in.Track ? std::clamp(in.Command, -TRAVEL, TRAVEL) : 0.0f;
	const float slew = in.Home ? HOMING_SLEW : SLEW;

	/*
	 * Step 2: Move toward the target no faster than the slew allows.
	 */
	const float step = moving ? std::clamp(target - out.Position, -slew * dt, slew * dt) : 0.0f;
	out.Position += step;
	out.Velocity = step / dt;

	/*
	 * Step 3: Count the axis homed once it reaches centre.
	 */
	if (in.Home && std::fabs(out.Position) < HOME)
	{
		out.Position = 0.0f;
		out.Homed = true;
	}

	out.Current = IDLE + PER_RATE * std::fabs(out.Velocity);

	/*
	 * Step 4: Count the actuator healthy while it is homed and draws no more current than a healthy one does.
	 */
	out.Healthy = out.Homed && out.Current <= MAX_CURRENT;
}

#include "demo/calc/instances/Actuator.h"
