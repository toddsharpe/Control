#include "demo/nodes/fc_gnc/blocks/Guide_block.h"
#include "runtime/Time.h"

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

template <demo::Block::Guide::Params>
bool demo::Block::Guide::Init(const Inputs&, const Outputs&)
{
	/*
	 * Step 1: Start from the defaults, the targets straight up and no boost flown until guidance first runs.
	 */
	return true;
}

template <demo::Block::Guide::Params param>
void demo::Block::Guide::Run(const Inputs& in, const Outputs& out)
{
	if (!in.Active)
		return;

	out.BoostTime += static_cast<float>(param.Period) / Control::SECOND;
	out.gnc.target.pitch = out.BoostTime < VERTICAL ? 0.0f : PITCH_OVER;
	out.gnc.target.yaw = 0.0f;
}

#include "demo/nodes/fc_gnc/blocks/instances/Guide_block.h"
