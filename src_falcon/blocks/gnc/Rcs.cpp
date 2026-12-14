#include "falcon/blocks/gnc/Rcs_block.h"
#include <algorithm>
#include <cmath>

namespace
{
	constexpr float APPROACH = 0.7f;
}

template <falcon::Block::Rcs::Params>
bool falcon::Block::Rcs::Init(const Inputs&, const Outputs&)
{
	return true;
}

template <falcon::Block::Rcs::Params param>
void falcon::Block::Rcs::Run(const Inputs& in, const Outputs& out)
{
	if (!in.Active)
	{
		out.Command = 0.0f;
		return;
	}

	const float error = in.Setpoint - in.Measurement;
	const float rate = std::copysign(std::min(param.MaxRate, APPROACH * std::sqrt(2.0f * param.Accel * std::fabs(error))), error);
	const float excess = rate - in.Rate;
	out.Command = std::fabs(excess) < param.Band ? 0.0f : std::copysign(1.0f, excess);
}

#include "falcon/blocks/gnc/instances/Rcs_block.h"
