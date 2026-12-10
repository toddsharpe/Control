#include "demo/calc/ApogeeDetect.h"

void demo::Calc::ApogeeDetect::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	out.detect.apogee = in.nav.velocity < 0.0f;
}
