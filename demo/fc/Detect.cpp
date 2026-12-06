#include "demo/calc/ApogeeDetect.h"
#include "demo/calc/BurnoutDetect.h"
#include "demo/calc/LandedDetect.h"
#include "demo/calc/LiftoffDetect.h"

namespace
{
	/**
	 * Gravity, in m/s², which the detectors measure acceleration against.
	 */
	constexpr float G = 9.81f;
}

void demo::calc::LiftoffDetect::Run(const Inputs& in, const Outputs& out, const control::cycle_t&)
{
	out.Detect.Liftoff = in.Imu.Accel[2] > 1.5f * G;
}

void demo::calc::BurnoutDetect::Run(const Inputs& in, const Outputs& out, const control::cycle_t&)
{
	out.Detect.Burnout = in.Imu.Accel[2] < 0.5f * G;
}

void demo::calc::ApogeeDetect::Run(const Inputs& in, const Outputs& out, const control::cycle_t&)
{
	out.Detect.Apogee = in.Nav.Velocity < 0.0f;
}

void demo::calc::LandedDetect::Run(const Inputs& in, const Outputs& out, const control::cycle_t&)
{
	out.Detect.Landed = in.Nav.Altitude <= 0.0f;
}
