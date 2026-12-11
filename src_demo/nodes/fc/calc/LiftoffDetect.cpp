#include "demo/calc/LiftoffDetect.h"

namespace
{
	/**
	 * Gravity, in m/s², which the detector measures acceleration against.
	 */
	constexpr float G = 9.81f;
}

void demo::Calc::LiftoffDetect::Init(const Inputs&, const Outputs&)
{
	/*
	 * Step 1: Start from the defaults, no liftoff until the first cycle reads the accelerometer.
	 */
}

void demo::Calc::LiftoffDetect::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	out.detect.liftoff = in.imu.accel[2] > 1.5f * G;
}
