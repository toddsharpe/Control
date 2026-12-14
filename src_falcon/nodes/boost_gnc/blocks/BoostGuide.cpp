#include "falcon/nodes/boost_gnc/blocks/BoostGuide_block.h"
#include "blocks/gnc/Attitude.h"
#include "runtime/Time.h"
#include <algorithm>
#include <cmath>

namespace
{
	constexpr float TILT_LIMIT = 10.0f;
}

template <falcon::Block::BoostGuide::Params>
bool falcon::Block::BoostGuide::Init(const Inputs&, const Outputs& out)
{
	out.guide.throttle = 1.0f;
	return true;
}

template <falcon::Block::BoostGuide::Params param>
void falcon::Block::BoostGuide::Run(const Inputs& in, const Outputs& out)
{
	const float dt = static_cast<float>(param.Period) / Control::SECOND;
	const float speed = std::hypot(in.nav.vx, in.nav.vz);
	const float retrograde = falcon::Attitude::Retrograde(in.nav.vx, in.nav.vz, in.nav.pitch);

	float pitch = in.nav.pitch;
	float throttle = 1.0f;
	bool burn = false;
	bool steer = false;
	bool rcs = false;

	if (in.Ascent)
	{
		out.Elapsed += dt;
		pitch = param.PitchFinal * std::clamp((out.Elapsed - param.PitchStart) / (param.PitchEnd - param.PitchStart), 0.0f, 1.0f);
		burn = true;
		if (in.tank.prop <= param.MecoReserve || speed >= param.MecoSpeed)
			out.guide.meco = true;
	}
	else if (in.Flip)
	{
		pitch = retrograde;
		rcs = true;
		if (in.nav.vz < 0.0f && in.nav.z < param.EntryAltitude)
			out.guide.entry = true;
	}
	else if (in.Entry)
	{
		pitch = retrograde;
		burn = true;
		steer = true;
		if (speed < param.EntryEndSpeed)
			out.guide.entry_done = true;
	}
	else if (in.Aero)
	{
		pitch = retrograde;
		steer = true;
		rcs = true;
		const float height = std::max(in.nav.z + in.nav.vz * param.LandDelay, 0.0f);
		const float braking = param.LandPlan + param.LandDrag * in.nav.accel;
		if (in.nav.z < param.LandCeiling && speed * speed - param.LandTouchdown * param.LandTouchdown >= 2.0f * braking * height)
			out.guide.landing = true;
	}
	else if (in.Landing)
	{
		burn = true;
		steer = true;
		const float mass = param.DryMass + in.tank.prop;
		const float descent = -std::sqrt(param.LandTouchdown * param.LandTouchdown + 2.0f * param.LandPlan * std::max(static_cast<float>(in.nav.z), 0.0f));
		throttle = std::clamp(mass * (param.G + param.LandPlan + param.LandKv * (descent - in.nav.vz)) / param.Thrust, param.MinThrottle, 1.0f);
		pitch = speed > param.LandUpright
			? retrograde
			: falcon::Attitude::Nearest(std::clamp(-param.LandTilt * in.nav.vx, -TILT_LIMIT, TILT_LIMIT), in.nav.pitch);
	}

	out.guide.pitch = pitch;
	out.guide.throttle = throttle;
	out.guide.burn = burn;
	out.guide.steer = steer;
	out.guide.rcs = rcs;
}

#include "falcon/nodes/boost_gnc/blocks/instances/BoostGuide_block.h"
