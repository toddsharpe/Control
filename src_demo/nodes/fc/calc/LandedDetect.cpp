#include "demo/calc/LandedDetect.h"

void demo::Calc::LandedDetect::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	out.detect.landed = in.nav.altitude <= 0.0f;
}
