#include "demo/calc/LandedDetect.h"

void demo::Calc::LandedDetect::Init(const Inputs&, const Outputs&)
{
	/*
	 * Step 1: Start from the defaults, not landed until the first cycle reads navigation's altitude.
	 */
}

void demo::Calc::LandedDetect::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	out.detect.landed = in.nav.altitude <= 0.0f;
}
