#include "check/nodes/beta/blocks/Double_block.h"

bool check::Block::Double::Init(const Inputs&, const Outputs&)
{
	/*
	 * Step 1: Start from the defaults, nothing doubled until the first cycle reads the count.
	 */
	return true;
}

void check::Block::Double::Run(const Inputs& in, const Outputs& out)
{
	/*
	 * Step 1: Double the count, whichever of beta1's cycles it came from.
	 */
	out.Doubled = 2 * in.Total;
}
