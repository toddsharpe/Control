#include "demo/nodes/fc/blocks/BurnoutDetect_block.h"

namespace
{
	/**
	 * Gravity, in m/s², which the detector measures acceleration against.
	 */
	constexpr float G = 9.81f;
}

bool demo::Block::BurnoutDetect::Init(const Inputs&, const Outputs&)
{
	/*
	 * Step 1: Start from the defaults, no burnout until the first cycle reads the accelerometer.
	 */
	return true;
}

void demo::Block::BurnoutDetect::Run(const Inputs& in, const Outputs& out)
{
	out.detect.burnout = in.imu.accel[2] < 0.5f * G;
}
