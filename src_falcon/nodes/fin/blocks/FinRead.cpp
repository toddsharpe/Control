#include "falcon/nodes/fin/blocks/FinRead_block.h"
#include "boards/Fin.h"

bool falcon::Block::FinRead::Init(const Inputs&, const Outputs&)
{
	return true;
}

void falcon::Block::FinRead::Run(const Inputs&, const Outputs& out)
{
	falcon::FinBoard::Inputs read;
	if (!falcon::FinBoard::Read(read))
		return;

	out.fin.position[0] = read.position[0];
	out.fin.position[1] = read.position[1];
	out.fin.deployed = read.deployed;
}
