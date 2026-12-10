#include "check/calc/Double.h"

void Check::Calc::Double::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	/*
	 * Step 1: Double the count, whichever of beta1's cycles it came from.
	 */
	out.Doubled = 2 * in.Total;
}
