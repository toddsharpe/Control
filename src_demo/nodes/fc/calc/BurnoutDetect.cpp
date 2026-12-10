#include "demo/calc/BurnoutDetect.h"

namespace
{
	/**
	 * Gravity, in m/s², which the detector measures acceleration against.
	 */
	constexpr float G = 9.81f;
}

void Demo::Calc::BurnoutDetect::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	out.Detect.Burnout = in.Imu.Accel[2] < 0.5f * G;
}
