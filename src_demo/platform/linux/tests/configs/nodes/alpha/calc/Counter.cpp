#include "check/calc/Counter.h"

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

#include "check/calc/instances/Counter.h"
