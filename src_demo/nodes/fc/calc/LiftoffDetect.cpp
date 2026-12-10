#include "demo/calc/LiftoffDetect.h"

namespace
{
	/**
	 * Gravity, in m/s², which the detector measures acceleration against.
	 */
	constexpr float G = 9.81f;
}

void Demo::Calc::LiftoffDetect::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	out.Detect.Liftoff = in.Imu.Accel[2] > 1.5f * G;
}
