#include "demo/calc/LandedDetect.h"

void Demo::Calc::LandedDetect::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	out.Detect.Landed = in.Nav.Altitude <= 0.0f;
}
