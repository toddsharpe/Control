#include "runtime/Print.h"
#include "demo/calc/Latch.h"

namespace
{
	/**
	 * The volts across the igniter above which its bridge wire is whole.
	 */
	constexpr float CONTINUITY = 1.0f;
}

void demo::Calc::Latch::Init(const Inputs&, const Outputs&)
{
	/*
	 * Step 1: Start from the defaults, neither continuity nor fired until the first cycle reads the igniter.
	 */
}

void demo::Calc::Latch::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	/*
	 * Step 1: Read continuity off the volts across the igniter, which its bridge wire carries until it burns through.
	 */
	out.igniter.continuity = in.Continuity > CONTINUITY;

	/*
	 * Step 2: Latch the igniter fired once the machine pulses it with continuity there, saying so on the console.
	 */
	if (in.seq.igniter.fire && out.igniter.continuity && !out.igniter.fired)
	{
		out.igniter.fired = true;
		Control::PrintText("igniter fired\n");
	}
}
