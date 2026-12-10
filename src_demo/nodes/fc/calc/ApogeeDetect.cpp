#include "demo/calc/ApogeeDetect.h"

void Demo::Calc::ApogeeDetect::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	out.Detect.Apogee = in.Nav.Velocity < 0.0f;
}
