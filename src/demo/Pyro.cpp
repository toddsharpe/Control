#include "demo/pyro/Node.h"

void demo::pyro::Step(const Inputs& in, State& state, const control::nano_t)
{
	/*
	 * Step 1: Latch a channel fired once the machine pulses it with continuity there.
	 */
	if (in.Seq.Drogue.Fire && state.Channel0.Continuity)
		state.Channel0.Fired = true;
	if (in.Seq.Main.Fire && state.Channel1.Continuity)
		state.Channel1.Fired = true;
}
