#include "check/calc/Sum.h"

void check::Calc::Sum::Init(const Inputs&, const Outputs&)
{
	/*
	 * Step 1: Start from the defaults, the total zero until the first cycle adds up the counts.
	 */
}

void check::Calc::Sum::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	/*
	 * Step 1: Add up every count the instance reads, however many its node wires.
	 */
	out.Total = 0;
	for (const uint32_t count : in.Counts)
		out.Total += count;
}
