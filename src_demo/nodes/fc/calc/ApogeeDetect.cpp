#include "demo/calc/ApogeeDetect.h"

void demo::Calc::ApogeeDetect::Init(const Inputs&, const Outputs&)
{
	/*
	 * Step 1: Start from the defaults, no apogee until the first cycle reads navigation's climb.
	 */
}

void demo::Calc::ApogeeDetect::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	out.detect.apogee = in.nav.velocity < 0.0f;
}
