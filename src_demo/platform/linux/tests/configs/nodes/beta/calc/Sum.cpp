#include "check/calc/Sum.h"

void Check::Calc::Sum::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	/*
	 * Step 1: Add up every count the instance reads, however many its node wires.
	 */
	out.Total = 0;
	for (const uint32_t count : in.Counts)
		out.Total += count;
}
