#include "falcon/nodes/fin/blocks/FinWrite_block.h"
#include "boards/Fin.h"

bool falcon::Block::FinWrite::Init(const Inputs&, const Outputs&)
{
	falcon::FinBoard::Write({});
	return true;
}

void falcon::Block::FinWrite::Run(const Inputs& in, const Outputs&)
{
	falcon::FinBoard::Write({ in.Deploy, { in.Track ? in.Command : 0.0f, in.Track ? in.Command : 0.0f } });
}
