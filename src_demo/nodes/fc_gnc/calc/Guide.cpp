#include "demo/calc/Guide.h"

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

void demo::Calc::Guide::Init(const Inputs&, const Outputs&, State&)
{
	/*
	 * Step 1: Start from the defaults, the targets straight up and no boost flown until guidance first runs.
	 */
}

void demo::Calc::Guide::Run(const Inputs& in, const Outputs& out, State& self, const Control::cycle_t& cycle)
{
	if (!in.Active)
		return;

	self.BoostTime += cycle.Dt();
	out.gnc.target = { self.BoostTime < VERTICAL ? 0.0f : PITCH_OVER, 0.0f };
}
