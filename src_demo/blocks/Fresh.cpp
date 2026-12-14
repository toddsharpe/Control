#include "demo/blocks/Fresh_block.h"

template <demo::Block::Fresh::Params>
bool demo::Block::Fresh::Init(const Inputs&, const Outputs&)
{
	/*
	 * Step 1: Start from the defaults, the link unheard until the first cycle checks its receipt.
	 */
	return true;
}

template <demo::Block::Fresh::Params param>
void demo::Block::Fresh::Run(const Inputs& in, const Outputs& out)
{
	/*
	 * Step 1: Heard once at least, and the last frame no older than the instance allows.
	 */
	out.Fresh = in.Count > 0 && in.CycleTime - in.Time <= param.Within;
}

#include "demo/blocks/instances/Fresh_block.h"
