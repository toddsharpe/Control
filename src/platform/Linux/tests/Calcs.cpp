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

template <Check::Calc::Counter::Params param>
void Check::Calc::Counter::Init(const Outputs&, State& self)
{
	/*
	 * Step 1: Note the step this instance was started with, and its mark's count by its second lane.
	 */
	self.Started = param.Step;
	self.Marked = param.Mark.Count * param.Lanes[1];
}

template <Check::Calc::Counter::Params param>
void Check::Calc::Counter::Run(const Outputs& out, State& self, const Control::cycle_t&)
{
	/*
	 * Step 1: Count this cycle, an instance counting by one needing no multiply, which its step decides where it compiles.
	 */
	self.Runs++;
	if constexpr (param.Step == 1)
		out.Count = self.Runs;
	else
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

#include "check/calc/instances/Counter.h"
