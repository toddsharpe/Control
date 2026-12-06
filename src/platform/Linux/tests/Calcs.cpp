#include "check/calc/Descend.h"
#include "check/calc/Notice.h"
#include "check/calc/Trim.h"

void check::calc::Descend::Run(const Inputs& in, const Outputs& out, const control::cycle_t&)
{
	/*
	 * Step 1: Count cycles in All.U32, descend Level by five a cycle, take Go from the ground's command, and copy what Trim had counted by last cycle.
	 */
	out.All.U32++;
	out.Level = out.Level > 5 ? out.Level - 5 : 0;
	out.Go = in.Cmd.Go;
	out.Lag = in.Trim.Count;
}

void check::calc::Trim::Run(const Outputs& out, const control::cycle_t&)
{
	out.Trim.Count++;
}

void check::calc::Notice::Run(const Inputs& in, const Outputs& out, const control::cycle_t&)
{
	/*
	 * Step 1: Copy how many Data frames came, and note once any has.
	 */
	out.Count = in.Rx.alpha.Data.Count;
	out.Seen = in.Rx.alpha.Data.Count > 0;
}
