#pragma once

#include <algorithm>
#include <cmath>
#include <cstddef>

namespace demo::motor
{
	/**
	 * The fastest the actuator moves the gimbal while holding or tracking, in deg/s.
	 */
	inline constexpr float SLEW = 30.0f;

	/**
	 * How fast the actuator moves the gimbal while homing, in deg/s.
	 */
	inline constexpr float HOMING_SLEW = 10.0f;

	/**
	 * The furthest the gimbal travels either way, in degrees.
	 */
	inline constexpr float TRAVEL = 5.0f;

	/**
	 * How close to centre counts as home, in degrees.
	 */
	inline constexpr float HOME = 0.01f;

	/**
	 * The current the actuator draws standing still, in amps.
	 */
	inline constexpr float IDLE = 0.2f;

	/**
	 * The current the actuator draws per deg/s of motion, in amps.
	 */
	inline constexpr float PER_RATE = 0.05f;

	/**
	 * Runs one motor controller's cycle: home the gimbal, hold it centred, or track the flight computer's command for its axis, as its machine's phase says.
	 *
	 * @tparam T_axis The gimbal axis the controller drives: 0 for pitch, 1 for yaw.
	 * @param in The controller's inputs: its Drive machine's flags and the flight computer's commands.
	 * @param[in,out] state The controller's fields.
	 * @param dt One cycle, in seconds.
	 */
	template <size_t T_axis, typename T_inputs, typename T_state>
	void Step(const T_inputs& in, T_state& state, const float dt)
	{
		/*
		 * Step 1: Pick the target and rate the phase calls for, standing still in none.
		 */
		const bool moving = in.Drive.Enabled.home || in.Drive.Enabled.center || in.Drive.Enabled.track;
		const float target = in.Drive.Enabled.track ? std::clamp(in.fc.Gnc.Gimbal[T_axis], -TRAVEL, TRAVEL) : 0.0f;
		const float slew = in.Drive.Enabled.home ? HOMING_SLEW : SLEW;

		/*
		 * Step 2: Move toward the target no faster than the slew allows.
		 */
		const float step = moving ? std::clamp(target - state.Axis.Position, -slew * dt, slew * dt) : 0.0f;
		state.Axis.Position += step;
		state.Axis.Velocity = step / dt;

		/*
		 * Step 3: Count the axis homed once it reaches centre.
		 */
		if (in.Drive.Enabled.home && std::fabs(state.Axis.Position) < HOME)
		{
			state.Axis.Position = 0.0f;
			state.Axis.Homed = true;
		}

		state.Axis.Current = IDLE + PER_RATE * std::fabs(state.Axis.Velocity);
	}
}
