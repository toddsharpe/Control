#include "demo/calc/Nav.h"
#include <algorithm>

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
