#include "demo/calc/Control.h"
#include "demo/calc/Guide.h"
#include "demo/calc/Nav.h"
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

void demo::calc::Nav::Run(const Inputs& in, const Outputs& out, const control::cycle_t& cycle)
{
	const float dt = cycle.Dt();
	out.Nav.Velocity = (in.Baro.Altitude - out.Nav.Altitude) / dt;
	out.Nav.Altitude = in.Baro.Altitude;
	for (int axis = 0; axis < 2; axis++)
	{
		out.Nav.Rate[axis] = in.Imu.Gyro[axis];
		out.Nav.Angle[axis] += in.Imu.Gyro[axis] * dt;
	}
	out.Stats.Apogee = std::max(out.Stats.Apogee, out.Nav.Altitude);
}

void demo::calc::Guide::Run(const Outputs& out, State& self, const control::cycle_t& cycle)
{
	self.BoostTime += cycle.Dt();
	out.Gnc.Target[0] = self.BoostTime < VERTICAL ? 0.0f : PITCH_OVER;
	out.Gnc.Target[1] = 0.0f;
}

void demo::calc::Control::Run(const Inputs& in, const Outputs& out, const control::cycle_t&)
{
	for (int axis = 0; axis < 2; axis++)
	{
		const float command = KP * (in.Gnc.Target[axis] - in.Nav.Angle[axis]) - KD * in.Nav.Rate[axis];
		out.Gnc.Gimbal[axis] = in.Flight.Enabled.Guide ? std::clamp(command, -TRAVEL, TRAVEL) : 0.0f;
	}
}
