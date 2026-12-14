#include "falcon/nodes/pad/blocks/PadRead_block.h"
#include "boards/Pad.h"

bool falcon::Block::PadRead::Init(const Inputs&, const Outputs&)
{
	return true;
}

void falcon::Block::PadRead::Run(const Inputs&, const Outputs& out)
{
	falcon::PadBoard::Inputs read;
	if (!falcon::PadBoard::Read(read))
		return;

	out.clamps.open = read.clamps_open;
}
