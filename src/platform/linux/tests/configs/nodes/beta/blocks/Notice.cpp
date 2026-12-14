#include "check/nodes/beta/blocks/Notice_block.h"

bool check::Block::Notice::Init(const Inputs&, const Outputs&)
{
	/*
	 * Step 1: Start from the defaults, nothing seen until the first cycle reads beta1's receipt.
	 */
	return true;
}

void check::Block::Notice::Run(const Inputs& in, const Outputs& out)
{
	/*
	 * Step 1: Copy how many alpha_to_beta frames came and the height alpha1's pose holds, and note once any frame has.
	 */
	out.Count = in.rx.alpha1.alpha_to_beta.count;
	out.Top = in.Height;
	out.Seen = in.rx.alpha1.alpha_to_beta.count > 0;
}
