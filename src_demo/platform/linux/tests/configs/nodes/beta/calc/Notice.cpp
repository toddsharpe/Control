#include "check/calc/Notice.h"

void Check::Calc::Notice::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	/*
	 * Step 1: Copy how many Alpha_to_Beta frames came and the height alpha1's pose holds, and note once any frame has.
	 */
	out.Count = in.Rx.alpha1.Alpha_to_Beta.Count;
	out.Top = in.Height;
	out.Seen = in.Rx.alpha1.Alpha_to_Beta.Count > 0;
}
