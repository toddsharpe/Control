#include "demo/fc/Gnc.h"
#include "demo/fc/Node.h"
#include "demo/fc/Vehicle.h"
#include <algorithm>

namespace
{
	/**
	 * Gravity, in m/s², which the detectors measure acceleration against.
	 */
	constexpr float G = 9.81f;

	/**
	 * One cycle, in seconds.
	 */
	constexpr float DT = static_cast<float>(demo::fc::Node::PERIOD) / control::SECOND;
}

void demo::fc::Step(const Inputs& in, State& state, const control::nano_t)
{
	/*
	 * Step 1: Fly the simulated rocket and read its sensors.
	 */
	vehicle::Fly(in, state, DT);

	/*
	 * Step 2: Navigate on every cycle, and guide and control only while the machine's phase enables them.
	 */
	gnc::Navigate(state, DT);
	if (in.Flight.Enabled.guidance)
		gnc::Guide(state, DT);
	if (in.Flight.Enabled.control)
		gnc::Control(state);
	else
		gnc::Center(state);
	state.Stats.Apogee = std::max(state.Stats.Apogee, state.Nav.Altitude);

	/*
	 * Step 3: Run the detector the phase enables, which the machine moves on next cycle.
	 */
	if (in.Flight.Enabled.liftoff)
		state.Detect.Liftoff = state.Imu.Accel[2] > 1.5f * G;
	if (in.Flight.Enabled.burnout)
		state.Detect.Burnout = state.Imu.Accel[2] < 0.5f * G;
	if (in.Flight.Enabled.apogee)
		state.Detect.Apogee = state.Nav.Velocity < 0.0f;
	if (in.Flight.Enabled.landed)
		state.Detect.Landed = state.Nav.Altitude <= 0.0f;
}
