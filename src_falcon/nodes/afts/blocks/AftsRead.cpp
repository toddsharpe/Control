#include "falcon/nodes/afts/blocks/AftsRead_block.h"
#include "boards/Afts.h"

bool falcon::Block::AftsRead::Init(const Inputs&, const Outputs&)
{
	return true;
}

void falcon::Block::AftsRead::Run(const Inputs&, const Outputs& out)
{
	falcon::AftsBoard::Inputs read;
	if (!falcon::AftsBoard::Read(read))
		return;

	out.nav.altitude = read.altitude;
	out.nav.climb = read.climb;
	out.nav.pitch = read.pitch;
	out.nav.rate = read.rate;
	out.nav.accel = read.accel;
}
