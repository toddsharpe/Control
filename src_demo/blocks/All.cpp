#include "demo/blocks/All_block.h"
#include <algorithm>

bool demo::Block::All::Init(const Inputs&, const Outputs&)
{
	/*
	 * Step 1: Start from the defaults, the result false until the first cycle reads the flags.
	 */
	return true;
}

void demo::Block::All::Run(const Inputs& in, const Outputs& out)
{
	out.Result = std::ranges::all_of(in.Flags, [](const bool flag) { return flag; });
}
