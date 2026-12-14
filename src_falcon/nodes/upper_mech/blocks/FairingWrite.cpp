#include "falcon/nodes/upper_mech/blocks/FairingWrite_block.h"
#include "boards/UpperMech.h"

bool falcon::Block::FairingWrite::Init(const Inputs&, const Outputs&)
{
	falcon::UpperMechBoard::Write({});
	return true;
}

void falcon::Block::FairingWrite::Run(const Inputs& in, const Outputs&)
{
	falcon::UpperMechBoard::Write({ in.Jettison });
}
