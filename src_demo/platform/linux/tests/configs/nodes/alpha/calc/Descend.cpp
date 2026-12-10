#include "check/calc/Descend.h"

void Check::Calc::Descend::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	/*
	 * Step 1: Count cycles in All.U32, descend Level by five a cycle, take Go from the operator's command, and copy what Trim had counted by last cycle.
	 */
	out.All.U32++;
	out.Level = out.Level > 5 ? out.Level - 5 : 0;
	out.Go = in.Cmd.Go;
	out.Lag = in.Trim.Count;
}
