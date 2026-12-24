#include "nighthawk/rocket/nodes/fc/blocks/Detect_block.h"
#include <cmath>

namespace
{
	constexpr float G = 9.81f;
}

bool nighthawk::Block::Detect::Init(const Inputs&, const Outputs&)
{
	return true;
}

void nighthawk::Block::Detect::Run(const Inputs& in, const Outputs& out)
{
	out.detect.liftoff = in.Accel > 1.5f * G;
	out.detect.burnout = in.Accel < 0.5f * G;
	out.detect.apogee = in.Velocity < 0.0f;
	out.detect.landed = in.Altitude < 1.0f && std::fabs(in.Velocity) < 1.0f;
}
