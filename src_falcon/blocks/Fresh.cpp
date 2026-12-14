#include "falcon/blocks/Fresh_block.h"

template <falcon::Block::Fresh::Params>
bool falcon::Block::Fresh::Init(const Inputs&, const Outputs&)
{
	/*
	 * Step 1: Start from the defaults, the link unheard until the first cycle checks its receipt.
	 */
	return true;
}

template <falcon::Block::Fresh::Params param>
void falcon::Block::Fresh::Run(const Inputs& in, const Outputs& out)
{
	/*
	 * Step 1: Heard once at least, and the last frame no older than the instance allows.
	 */
	out.Fresh = in.Count > 0 && in.CycleTime - in.Time <= param.Within;
}

#include "falcon/blocks/instances/Fresh_block.h"
