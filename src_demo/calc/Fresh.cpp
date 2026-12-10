#include "demo/calc/Fresh.h"

template <Demo::Calc::Fresh::Params param>
void Demo::Calc::Fresh::Run(const Inputs& in, const Outputs& out, const Control::cycle_t& cycle)
{
	/*
	 * Step 1: Heard once at least, and the last frame no older than the instance allows.
	 */
	out.Fresh = in.Count > 0 && cycle.now - in.Time <= param.Within;
}

#include "demo/calc/instances/Fresh.h"
