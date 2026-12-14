#include "check/nodes/alpha/blocks/Counter_block.h"

template <check::Block::Counter::Params param>
bool check::Block::Counter::Init(const Inputs&, const Outputs& out)
{
	/*
	 * Step 1: Note the step this instance was started with, and its mark's count by its second lane.
	 */
	out.Started = param.Step;
	out.Marked = param.MarkCount * param.Lanes[1];
	return true;
}

template <check::Block::Counter::Params param>
void check::Block::Counter::Run(const Inputs&, const Outputs& out)
{
	/*
	 * Step 1: Count this cycle, an instance counting by one needing no multiply, which its step decides where it compiles.
	 */
	out.Runs++;
	if constexpr (param.Step == 1)
		out.Count = out.Runs;
	else
		out.Count = out.Runs * param.Step;
}

#include "check/nodes/alpha/blocks/instances/Counter_block.h"
