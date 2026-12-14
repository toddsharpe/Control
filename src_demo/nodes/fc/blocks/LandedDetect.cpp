#include "demo/nodes/fc/blocks/LandedDetect_block.h"

bool demo::Block::LandedDetect::Init(const Inputs&, const Outputs&)
{
	/*
	 * Step 1: Start from the defaults, not landed until the first cycle reads navigation's altitude.
	 */
	return true;
}

void demo::Block::LandedDetect::Run(const Inputs& in, const Outputs& out)
{
	out.detect.landed = in.nav.altitude <= 0.0f;
}
