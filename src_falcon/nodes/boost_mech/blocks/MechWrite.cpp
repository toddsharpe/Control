#include "falcon/nodes/boost_mech/blocks/MechWrite_block.h"
#include "boards/BoostMech.h"

bool falcon::Block::MechWrite::Init(const Inputs&, const Outputs&)
{
	falcon::BoostMechBoard::Write({});
	return true;
}

void falcon::Block::MechWrite::Run(const Inputs& in, const Outputs&)
{
	falcon::BoostMechBoard::Write({ in.Separate, in.Legs });
}
