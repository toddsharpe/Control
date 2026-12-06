#include "control/Print.h"
#include "demo/calc/Latch.h"

namespace
{
	/**
	 * The volts across the igniter above which its bridge wire is whole.
	 */
	constexpr float CONTINUITY = 1.0f;
}

void Demo::Calc::Latch::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	/*
	 * Step 1: Read continuity off the volts across the igniter, which its bridge wire carries until it burns through.
	 */
	out.Igniter.Continuity = in.Continuity > CONTINUITY;

	/*
	 * Step 2: Latch the igniter fired once the machine pulses it with continuity there, saying so on the console.
	 */
	if (in.Seq.Igniter.Fire && out.Igniter.Continuity && !out.Igniter.Fired)
	{
		out.Igniter.Fired = true;
		Control::PrintText("igniter fired\n");
	}
}
