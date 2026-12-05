#include "check/Model.h"

void check::alpha::Step(const Inputs& in, State& state, const control::nano_t)
{
	/*
	 * Step 1: Count cycles in All.U32, descend Level by five a cycle, and take Go from the ground's command.
	 */
	state.All.U32++;
	state.Level = state.Level > 5 ? state.Level - 5 : 0;
	state.Go = in.Cmd.Go;
}

void check::beta::Step(const Inputs& in, State& state, const control::nano_t)
{
	/*
	 * Step 1: Copy how many Data frames came, and note once any has.
	 */
	state.Count = in.Rx.alpha.Data.Count;
	state.Seen = in.Rx.alpha.Data.Count > 0;
}

void check::ground::Step(const Inputs&, State&, const control::nano_t)
{
}
