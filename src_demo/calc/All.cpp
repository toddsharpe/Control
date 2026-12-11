#include "demo/calc/All.h"
#include <algorithm>

void demo::Calc::All::Init(const Inputs&, const Outputs&)
{
	/*
	 * Step 1: Start from the defaults, the result false until the first cycle reads the flags.
	 */
}

void demo::Calc::All::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	out.Result = std::ranges::all_of(in.Flags, [](const bool flag) { return flag; });
}
