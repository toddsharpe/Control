#include "check/calc/Double.h"

void check::Calc::Double::Init(const Inputs&, const Outputs&)
{
	/*
	 * Step 1: Start from the defaults, nothing doubled until the first cycle reads the count.
	 */
}

void check::Calc::Double::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	/*
	 * Step 1: Double the count, whichever of beta1's cycles it came from.
	 */
	out.Doubled = 2 * in.Total;
}
