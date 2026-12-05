#include "demo/pyro/Node.h"

void demo::pyro::Step(const Inputs& in, State& state, const control::nano_t)
{
	/*
	 * Step 1: Latch the igniter fired once the machine pulses it with continuity there.
	 */
	if (in.Seq.Igniter.Fire && state.Igniter.Continuity)
		state.Igniter.Fired = true;
}
