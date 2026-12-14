#include "falcon/nodes/boost_mech/blocks/MechRead_block.h"
#include "boards/BoostMech.h"

bool falcon::Block::MechRead::Init(const Inputs&, const Outputs&)
{
	return true;
}

void falcon::Block::MechRead::Run(const Inputs&, const Outputs& out)
{
	falcon::BoostMechBoard::Inputs read;
	if (!falcon::BoostMechBoard::Read(read))
		return;

	out.sense.separated = read.separated;
	out.sense.legs_down = read.legs_down;
	out.sense.contact = read.contact;
}
