#include "falcon/nodes/sim/blocks/Actuators_block.h"
#include "runtime/Time.h"
#include <algorithm>

namespace
{
	constexpr int ENGINES = 10;

	constexpr int BOARDS = 2;

	constexpr int FINS_PER_BOARD = 2;

	constexpr float GIMBAL_SLEW = 30.0f;

	constexpr float FIN_SLEW = 60.0f;

	constexpr float FIN_DEPLOY = 1.0f;

	constexpr float LEG_DEPLOY = 1.5f;
}

template <falcon::Block::Actuators::Params>
bool falcon::Block::Actuators::Init(const Inputs&, const Outputs&)
{
	return true;
}

template <falcon::Block::Actuators::Params param>
void falcon::Block::Actuators::Run(const Inputs& in, const Outputs& out)
{
	const float dt = static_cast<float>(param.Period) / Control::SECOND;

	for (int i = 0; i < ENGINES; i++)
		out.engine.gimbal[i] += std::clamp(in.act.engine.gimbal[i] - out.engine.gimbal[i], -GIMBAL_SLEW * dt, GIMBAL_SLEW * dt);

	for (int board = 0; board < BOARDS; board++)
	{
		if (in.act.fin.deploy[board])
			out.FinTimer[board] += dt;
		out.fin.deployed[board] = out.FinTimer[board] >= FIN_DEPLOY;

		for (int i = board * FINS_PER_BOARD; i < (board + 1) * FINS_PER_BOARD; i++)
		{
			const float target = out.fin.deployed[board] ? in.act.fin.angle[i] : 0.0f;
			out.fin.angle[i] += std::clamp(target - out.fin.angle[i], -FIN_SLEW * dt, FIN_SLEW * dt);
		}
	}

	if (in.act.legs)
		out.LegTimer += dt;
	out.legs.down = out.LegTimer >= LEG_DEPLOY;
}

#include "falcon/nodes/sim/blocks/instances/Actuators_block.h"
