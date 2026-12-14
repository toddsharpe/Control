#include "falcon/blocks/gnc/GncRead_block.h"
#include "boards/Gnc.h"

bool falcon::Block::GncRead::Init(const Inputs&, const Outputs&)
{
	return true;
}

void falcon::Block::GncRead::Run(const Inputs&, const Outputs& out)
{
	falcon::GncBoard::Inputs read;
	if (!falcon::GncBoard::Read(read))
		return;

	out.nav.x = read.x;
	out.nav.z = read.z;
	out.nav.vx = read.vx;
	out.nav.vz = read.vz;
	out.nav.pitch = read.pitch;
	out.nav.rate = read.rate;
	out.nav.accel = read.accel;
	out.tank.prop = read.prop;
}
