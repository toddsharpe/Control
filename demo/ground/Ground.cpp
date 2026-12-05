#include "demo/ground/Node.h"
#include <cstdio>

void demo::ground::Step(const Inputs& in, State& state, const control::nano_t now)
{
	/*
	 * Step 1: Count time from the first cycle, so a run on the monotonic clock reads like one from zero.
	 */
	if (!state.Clock.Started)
	{
		state.Clock.Started = true;
		state.Clock.Start = now;
	}

	/*
	 * Step 2: Wait for both nodes' telemetry, then print a line whenever either one's phase moves.
	 */
	if (in.Rx.fc.FcTelemetry.Count == 0 || in.Rx.pyro.PyroTelemetry.Count == 0)
		return;

	const fc::Flight_State flight = in.fc.Flight.CurrentState;
	const pyro::Seq_State seq = in.pyro.Seq.CurrentState;
	if (state.Shown.Lines > 0 && flight == state.Shown.Flight && seq == state.Shown.Seq)
		return;

	const double seconds = static_cast<double>(now - state.Clock.Start) / control::SECOND;
	printf("%7.1f s  fc %-8s pyro %-7s alt %7.1f m  apogee %7.1f m  drogue %d  main %d  beacon %d\n",
		seconds,
		fc::Name(flight),
		pyro::Name(seq),
		static_cast<double>(in.fc.Baro.Altitude),
		static_cast<double>(in.fc.Stats.Apogee),
		in.pyro.Channel0.Fired,
		in.pyro.Channel1.Fired,
		in.fc.Flight.Recovery.Beacon);

	state.Shown.Flight = flight;
	state.Shown.Seq = seq;
	state.Shown.Lines++;
}
