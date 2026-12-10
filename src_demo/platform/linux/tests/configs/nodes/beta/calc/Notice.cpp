#include "check/calc/Notice.h"

void check::Calc::Notice::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	/*
	 * Step 1: Copy how many alpha_to_beta frames came and the height alpha1's pose holds, and note once any frame has.
	 */
	out.Count = in.rx.alpha1.alpha_to_beta.count;
	out.Top = in.Height;
	out.Seen = in.rx.alpha1.alpha_to_beta.count > 0;
}
