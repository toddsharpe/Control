#include "check/calc/Descend.h"

void check::Calc::Descend::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	/*
	 * Step 1: Count cycles in All.U32, descend Level by five a cycle, take Go from the operator's command, and copy what Trim had counted by last cycle.
	 */
	out.all.u32++;
	out.Level = out.Level > 5 ? out.Level - 5 : 0;
	out.Go = in.cmd.go;
	out.Lag = in.trim.count;
}
