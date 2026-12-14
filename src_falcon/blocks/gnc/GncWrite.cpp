#include "falcon/blocks/gnc/GncWrite_block.h"
#include "boards/Gnc.h"

bool falcon::Block::GncWrite::Init(const Inputs&, const Outputs&)
{
	falcon::GncBoard::Write({});
	return true;
}

void falcon::Block::GncWrite::Run(const Inputs& in, const Outputs&)
{
	falcon::GncBoard::Write({ in.Rcs });
}
