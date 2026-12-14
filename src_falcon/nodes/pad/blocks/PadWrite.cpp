#include "falcon/nodes/pad/blocks/PadWrite_block.h"
#include "boards/Pad.h"

bool falcon::Block::PadWrite::Init(const Inputs&, const Outputs&)
{
	falcon::PadBoard::Write({});
	return true;
}

void falcon::Block::PadWrite::Run(const Inputs& in, const Outputs&)
{
	falcon::PadBoard::Write({ in.Release });
}
