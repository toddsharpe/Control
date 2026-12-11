#include "demo/calc/Nav.h"
#include <algorithm>

void demo::Calc::Nav::Init(const Inputs&, const Outputs&)
{
	/*
	 * Step 1: Start from the defaults, navigation at rest until the first cycle reads the sensors.
	 */
}

void demo::Calc::Nav::Run(const Inputs& in, const Outputs& out, const Control::cycle_t& cycle)
{
	const float dt = cycle.Dt();
	out.nav.velocity = (in.baro.altitude - out.nav.altitude) / dt;
	out.nav.altitude = in.baro.altitude;
	out.nav.rate = { in.imu.gyro[0], in.imu.gyro[1] };
	out.nav.angle.pitch += out.nav.rate.pitch * dt;
	out.nav.angle.yaw += out.nav.rate.yaw * dt;
	out.stats.apogee = std::max(out.stats.apogee, out.nav.altitude);
}
