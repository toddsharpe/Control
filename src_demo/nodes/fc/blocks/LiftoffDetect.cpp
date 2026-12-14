#include "demo/nodes/fc/blocks/LiftoffDetect_block.h"

namespace
{
	/**
	 * Gravity, in m/s², which the detector measures acceleration against.
	 */
	constexpr float G = 9.81f;
}

bool demo::Block::LiftoffDetect::Init(const Inputs&, const Outputs&)
{
	/*
	 * Step 1: Start from the defaults, no liftoff until the first cycle reads the accelerometer.
	 */
	return true;
}

void demo::Block::LiftoffDetect::Run(const Inputs& in, const Outputs& out)
{
	out.detect.liftoff = in.imu.accel[2] > 1.5f * G;
}
