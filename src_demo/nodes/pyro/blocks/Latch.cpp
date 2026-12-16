#include "demo/nodes/pyro/blocks/Latch_block.h"
#include "runtime/Print.h"

namespace
{
	/**
	 * The volts across the igniter above which its bridge wire is whole.
	 */
	constexpr float CONTINUITY = 1.0f;
}

bool demo::Block::Latch::Init(const Inputs&, const Outputs&)
{
	/*
	 * Step 1: Start from the defaults, neither continuity nor fired until the first cycle reads the igniter.
	 */
	return true;
}

void demo::Block::Latch::Run(const Inputs& in, const Outputs& out)
{
	/*
	 * Step 1: Read continuity off the volts across the igniter, which its bridge wire carries until it burns through.
	 */
	out.igniter.continuity = in.Continuity > CONTINUITY;

	/*
	 * Step 2: Latch the igniter fired once the machine pulses it with continuity there, printing so.
	 */
	if (in.seq.igniter.fire && out.igniter.continuity && !out.igniter.fired)
	{
		out.igniter.fired = true;
		Control::Print("igniter fired\n");
	}
}
