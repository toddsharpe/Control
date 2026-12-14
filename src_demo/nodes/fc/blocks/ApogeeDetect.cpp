#include "demo/nodes/fc/blocks/ApogeeDetect_block.h"

bool demo::Block::ApogeeDetect::Init(const Inputs&, const Outputs&)
{
	/*
	 * Step 1: Start from the defaults, no apogee until the first cycle reads navigation's climb.
	 */
	return true;
}

void demo::Block::ApogeeDetect::Run(const Inputs& in, const Outputs& out)
{
	out.detect.apogee = in.nav.velocity < 0.0f;
}
