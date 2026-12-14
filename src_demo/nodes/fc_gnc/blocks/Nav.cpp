#include "demo/nodes/fc_gnc/blocks/Nav_block.h"
#include "runtime/Time.h"
#include <algorithm>

template <demo::Block::Nav::Params>
bool demo::Block::Nav::Init(const Inputs&, const Outputs&)
{
	/*
	 * Step 1: Start from the defaults, navigation at rest until the first cycle reads the sensors.
	 */
	return true;
}

template <demo::Block::Nav::Params param>
void demo::Block::Nav::Run(const Inputs& in, const Outputs& out)
{
	const float dt = static_cast<float>(param.Period) / Control::SECOND;
	out.nav.velocity = (in.baro.altitude - out.nav.altitude) / dt;
	out.nav.altitude = in.baro.altitude;
	out.nav.rate.pitch = in.imu.gyro[0];
	out.nav.rate.yaw = in.imu.gyro[1];
	out.nav.angle.pitch += out.nav.rate.pitch * dt;
	out.nav.angle.yaw += out.nav.rate.yaw * dt;
	out.stats.apogee = std::max(out.stats.apogee, out.nav.altitude);
}

#include "demo/nodes/fc_gnc/blocks/instances/Nav_block.h"
