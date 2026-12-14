#include "falcon/blocks/Above_block.h"

template <falcon::Block::Above::Params>
bool falcon::Block::Above::Init(const Inputs&, const Outputs&)
{
	return true;
}

template <falcon::Block::Above::Params param>
void falcon::Block::Above::Run(const Inputs& in, const Outputs& out)
{
	out.Result = in.Value > param.Threshold;
}

#include "falcon/blocks/instances/Above_block.h"
