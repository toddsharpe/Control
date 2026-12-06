#include "demo/calc/Guide.h"
#include "demo/calc/Nav.h"
#include <algorithm>

namespace
{
	/**
	 * How long the boost flies straight up before pitching over, in seconds.
	 */
	constexpr float VERTICAL = 0.5f;

	/**
	 * The pitch guidance turns to after the vertical climb, in degrees.
	 */
	constexpr float PITCH_OVER = 3.0f;
}

void Demo::Calc::Nav::Run(const Inputs& in, const Outputs& out, const Control::cycle_t& cycle)
{
	const float dt = cycle.Dt();
	out.Nav.Velocity = (in.Baro.Altitude - out.Nav.Altitude) / dt;
	out.Nav.Altitude = in.Baro.Altitude;
	out.Nav.Rate = { in.Imu.Gyro[0], in.Imu.Gyro[1] };
	out.Nav.Angle.Pitch += out.Nav.Rate.Pitch * dt;
	out.Nav.Angle.Yaw += out.Nav.Rate.Yaw * dt;
	out.Stats.Apogee = std::max(out.Stats.Apogee, out.Nav.Altitude);
}

void Demo::Calc::Guide::Run(const Outputs& out, State& self, const Control::cycle_t& cycle)
{
	self.BoostTime += cycle.Dt();
	out.Gnc.Target = { self.BoostTime < VERTICAL ? 0.0f : PITCH_OVER, 0.0f };
}
