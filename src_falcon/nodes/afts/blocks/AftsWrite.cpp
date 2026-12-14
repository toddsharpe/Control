#include "falcon/nodes/afts/blocks/AftsWrite_block.h"
#include "boards/Afts.h"

bool falcon::Block::AftsWrite::Init(const Inputs&, const Outputs&)
{
	falcon::AftsBoard::Write({});
	return true;
}

void falcon::Block::AftsWrite::Run(const Inputs& in, const Outputs&)
{
	falcon::AftsBoard::Write({ in.Destruct });
}
