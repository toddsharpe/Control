#include "falcon/nodes/sim/blocks/Engines_block.h"
#include "runtime/Time.h"
#include <algorithm>

namespace
{
	constexpr int ENGINES = 10;

	constexpr int VACUUM = ENGINES - 1;

	constexpr float IGNITION = 0.3f;

	constexpr float LAG = 0.12f;
}

template <falcon::Block::Engines::Params>
bool falcon::Block::Engines::Init(const Inputs&, const Outputs&)
{
	return true;
}

template <falcon::Block::Engines::Params param>
void falcon::Block::Engines::Run(const Inputs& in, const Outputs& out)
{
	const float dt = static_cast<float>(param.Period) / Control::SECOND;

	for (int i = 0; i < ENGINES; i++)
	{
		const bool vacuum = i == VACUUM;
		const bool fed = vacuum ? in.s2.prop > 0.0 && !in.s2.destroyed : in.s1.prop > 0.0 && !in.s1.destroyed;
		const float full = vacuum ? param.VacuumThrust : param.MerlinThrust;
		const float exhaust = vacuum ? param.VacuumExhaust : param.MerlinExhaust;

		if (in.act.engine.valve[i] && fed)
		{
			if (!out.engine.lit[i])
			{
				out.Timer[i] = in.act.engine.igniter[i] ? out.Timer[i] + dt : 0.0f;
				out.engine.lit[i] = out.Timer[i] >= IGNITION;
			}
		}
		else
		{
			out.engine.lit[i] = false;
			out.Timer[i] = 0.0f;
		}

		const float target = out.engine.lit[i] ? full * std::clamp(in.act.engine.throttle[i], param.MinThrottle, 1.0f) : 0.0f;
		out.engine.thrust[i] += (target - out.engine.thrust[i]) * dt / LAG;
		out.engine.flow[i] = out.engine.thrust[i] / exhaust;
	}
}

#include "falcon/nodes/sim/blocks/instances/Engines_block.h"
