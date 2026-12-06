#include "demo/calc/Latch.h"

void Demo::Calc::Latch::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	/*
	 * Step 1: Latch the igniter fired once the machine pulses it with continuity there.
	 */
	if (in.Seq.Igniter.Fire && out.Igniter.Continuity)
		out.Igniter.Fired = true;
}
