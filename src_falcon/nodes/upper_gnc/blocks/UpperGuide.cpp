#include "falcon/nodes/upper_gnc/blocks/UpperGuide_block.h"
#include "blocks/gnc/Attitude.h"
#include "runtime/Time.h"
#include <algorithm>
#include <cmath>

namespace
{
	constexpr float STEEPEST = 0.94f;

	constexpr float LEAST_ACCEL = 1.0f;
}

template <falcon::Block::UpperGuide::Params>
bool falcon::Block::UpperGuide::Init(const Inputs&, const Outputs&)
{
	return true;
}

template <falcon::Block::UpperGuide::Params param>
void falcon::Block::UpperGuide::Run(const Inputs& in, const Outputs& out)
{
	if (!in.Burn)
	{
		out.guide.pitch = in.nav.pitch;
		out.guide.burn = false;
		return;
	}

	const float dt = static_cast<float>(param.Period) / Control::SECOND;
	const float climb = param.Kh * (param.OrbitAltitude - in.nav.z) - param.Kv * in.nav.vz;
	const float gravity = param.G * (1.0f - (in.nav.vx / param.OrbitSpeed) * (in.nav.vx / param.OrbitSpeed));
	const float upward = std::clamp((gravity + climb) / std::max(in.nav.accel, LEAST_ACCEL), 0.0f, STEEPEST);
	const float target = std::acos(upward) * falcon::Attitude::DEGREES;

	out.guide.pitch += std::clamp(target - out.guide.pitch, -param.PitchRate * dt, param.PitchRate * dt);
	out.guide.burn = true;
	if (in.nav.vx >= param.OrbitSpeed || in.tank.prop <= param.SecoPropellant)
		out.guide.seco = true;
}

#include "falcon/nodes/upper_gnc/blocks/instances/UpperGuide_block.h"
