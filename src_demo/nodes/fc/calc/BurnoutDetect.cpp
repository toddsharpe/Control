#include "demo/calc/BurnoutDetect.h"

namespace
{
	/**
	 * Gravity, in m/s², which the detector measures acceleration against.
	 */
	constexpr float G = 9.81f;
}

void demo::Calc::BurnoutDetect::Init(const Inputs&, const Outputs&)
{
	/*
	 * Step 1: Start from the defaults, no burnout until the first cycle reads the accelerometer.
	 */
}

void demo::Calc::BurnoutDetect::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	out.detect.burnout = in.imu.accel[2] < 0.5f * G;
}
