#include "demo/calc/Fresh.h"

template <demo::Calc::Fresh::Params>
void demo::Calc::Fresh::Init(const Inputs&, const Outputs&)
{
	/*
	 * Step 1: Start from the defaults, the link unheard until the first cycle checks its receipt.
	 */
}

template <demo::Calc::Fresh::Params param>
void demo::Calc::Fresh::Run(const Inputs& in, const Outputs& out, const Control::cycle_t& cycle)
{
	/*
	 * Step 1: Heard once at least, and the last frame no older than the instance allows.
	 */
	out.Fresh = in.Count > 0 && cycle.now - in.Time <= param.Within;
}

#include "demo/calc/instances/Fresh.h"
