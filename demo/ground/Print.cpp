#include "demo/calc/Print.h"
#include <cstdio>

namespace
{
	/**
	 * How often the ground prints a line through the boost, in its cycles.
	 */
	constexpr uint32_t BOOST_LINES = 5;
}

void Demo::Calc::Print::Run(const Inputs& in, State& self, const Control::cycle_t& cycle)
{
	/*
	 * Step 1: Count time from the first cycle, so a run on the monotonic clock reads like one from zero.
	 */
	if (!self.Clock.Started)
	{
		self.Clock.Started = true;
		self.Clock.Start = cycle.now;
	}
	self.Shown.Cycles++;

	/*
	 * Step 2: Wait for every node's telemetry, then print a line whenever any node's state moves, and every half second through the boost.
	 */
	if (in.Rx.fc1.FcTelemetry.Count == 0 || in.Rx.motor1.MotorTelemetry.Count == 0 || in.Rx.motor2.MotorTelemetry.Count == 0 || in.Rx.pyro1.PyroTelemetry.Count == 0)
		return;

	const Fc::Flight_State flight = in.fc1.Flight.CurrentState;
	const bool changed = self.Shown.Lines == 0 ||
		flight != self.Shown.Fc ||
		in.motor1.Drive.CurrentState != self.Shown.Motor1 ||
		in.motor2.Drive.CurrentState != self.Shown.Motor2 ||
		in.pyro1.Seq.CurrentState != self.Shown.Pyro;
	const bool boosting = flight == Fc::Flight_State::Boost && self.Shown.Cycles % BOOST_LINES == 0;
	if (!changed && !boosting)
		return;

	const double seconds = static_cast<double>(cycle.now - self.Clock.Start) / Control::SECOND;
	printf("%6.1f s  fc %-8s m1 %-6s m2 %-6s pyro %-6s  alt %6.1f m  pitch %5.2f/%4.1f  yaw %5.2f  gimbal %5.2f %5.2f\n",
		seconds,
		Fc::Name(flight),
		Motor::Name(in.motor1.Drive.CurrentState),
		Motor::Name(in.motor2.Drive.CurrentState),
		Pyro::Name(in.pyro1.Seq.CurrentState),
		static_cast<double>(in.fc1.Nav.Altitude),
		static_cast<double>(in.fc1.Nav.Angle.Pitch),
		static_cast<double>(in.fc1.Gnc.Target.Pitch),
		static_cast<double>(in.fc1.Nav.Angle.Yaw),
		static_cast<double>(in.motor1.Axis.Position),
		static_cast<double>(in.motor2.Axis.Position));

	self.Shown.Fc = flight;
	self.Shown.Motor1 = in.motor1.Drive.CurrentState;
	self.Shown.Motor2 = in.motor2.Drive.CurrentState;
	self.Shown.Pyro = in.pyro1.Seq.CurrentState;
	self.Shown.Lines++;
}
