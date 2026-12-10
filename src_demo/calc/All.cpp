#include "demo/calc/All.h"
#include <algorithm>

void demo::Calc::All::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	out.Result = std::ranges::all_of(in.Flags, [](const bool flag) { return flag; });
}
