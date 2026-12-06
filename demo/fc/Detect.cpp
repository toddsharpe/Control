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

void Demo::Calc::LiftoffDetect::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	out.Detect.Liftoff = in.Imu.Accel[2] > 1.5f * G;
}

void Demo::Calc::BurnoutDetect::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	out.Detect.Burnout = in.Imu.Accel[2] < 0.5f * G;
}

void Demo::Calc::ApogeeDetect::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	out.Detect.Apogee = in.Nav.Velocity < 0.0f;
}

void Demo::Calc::LandedDetect::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	out.Detect.Landed = in.Nav.Altitude <= 0.0f;
}
