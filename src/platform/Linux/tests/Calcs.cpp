#include "check/calc/Counter.h"
#include "check/calc/Descend.h"
#include "check/calc/Notice.h"

void Check::Calc::Descend::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	/*
	 * Step 1: Count cycles in All.U32, descend Level by five a cycle, take Go from the ground's command, and copy what Trim had counted by last cycle.
	 */
	out.All.U32++;
	out.Level = out.Level > 5 ? out.Level - 5 : 0;
	out.Go = in.Cmd.Go;
	out.Lag = in.Trim.Count;
}

void Check::Calc::Counter::Run(const Outputs& out, State& self, const Params& param, const Control::cycle_t&)
{
	self.Runs++;
	out.Count = self.Runs * param.Step;
}

void Check::Calc::Notice::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	/*
	 * Step 1: Copy how many Alpha_to_Beta frames came and the height alpha1's pose holds, and note once any frame has.
	 */
	out.Count = in.Rx.alpha1.Alpha_to_Beta.Count;
	out.Top = in.Height;
	out.Seen = in.Rx.alpha1.Alpha_to_Beta.Count > 0;
}
