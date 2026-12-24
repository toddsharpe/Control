#include "nighthawk/rocket/nodes/fc_gnc/blocks/Nav_block.h"
#include "ctrl_rt/Time.h"

namespace
{
	constexpr float G = 9.81f;

	// How much of the barometer's disagreement with the prediction corrects the altitude, and the velocity, each cycle.
	constexpr float ALPHA = 0.2f;
	constexpr float BETA = 0.05f;
}

template <nighthawk::Block::Nav::Params>
bool nighthawk::Block::Nav::Init(const Inputs&, const Outputs&)
{
	return true;
}

template <nighthawk::Block::Nav::Params param>
void nighthawk::Block::Nav::Run(const Inputs& in, const Outputs& out)
{
	constexpr float dt = static_cast<float>(param.Period) / Control::SECOND;

	out.nav.rate.pitch = in.GyroPitch;
	out.nav.rate.yaw = in.GyroYaw;
	out.nav.rate.roll = in.GyroRoll;

	// Aligning on the pad takes the rocket as standing straight up and still where the barometer puts it.
	if (in.Align)
	{
		out.nav.pitch = 0.0f;
		out.nav.yaw = 0.0f;
		out.nav.roll = 0.0f;
		out.nav.altitude = in.Baro;
		out.nav.velocity = 0.0f;
		return;
	}

	out.nav.pitch += in.GyroPitch * dt;
	out.nav.yaw += in.GyroYaw * dt;
	out.nav.roll += in.GyroRoll * dt;

	const float predicted = out.nav.altitude + out.nav.velocity * dt;
	const float residual = in.Baro - predicted;
	out.nav.altitude = predicted + ALPHA * residual;
	out.nav.velocity += (in.Accel - G) * dt + BETA / dt * residual;
}

#include "nighthawk/rocket/nodes/fc_gnc/blocks/instances/Nav_block.h"
