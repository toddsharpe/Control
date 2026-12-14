#include "falcon/nodes/upper_mech/blocks/FairingRead_block.h"
#include "boards/UpperMech.h"

bool falcon::Block::FairingRead::Init(const Inputs&, const Outputs&)
{
	return true;
}

void falcon::Block::FairingRead::Run(const Inputs&, const Outputs& out)
{
	falcon::UpperMechBoard::Inputs read;
	if (!falcon::UpperMechBoard::Read(read))
		return;

	out.sense.fairing_gone = read.fairing_gone;
}
