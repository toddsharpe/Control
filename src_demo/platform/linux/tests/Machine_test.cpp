#include "Asserts.h"
#include "check/Model.h"
#include <cstdio>
#include <cstdlib>
#include <string>

namespace
{
	using Check::Alpha::Seq_Phase;
	using Check::Alpha::Seq_State;

	/**
	 * Runs alpha's machine one cycle at a time on its views, as the node would before its calcs, and keeps what it traced.
	 */
	struct Rig
	{
		Check::Alpha1::State state{};
		Check::Alpha1::Inputs in{};
		const Check::Alpha1::Views views{ state, in };
		Control::nano_t now = 0;
		std::string trace;

		void Cycle()
		{
			char* text = nullptr;
			size_t length = 0;
			FILE* const captured = open_memstream(&text, &length);
			FILE* const console = stdout;
			stdout = captured;
			Check::Alpha1::Seq::Run(views.Seq_in, views.Seq_out, now);
			fflush(captured);
			stdout = console;
			fclose(captured);
			trace = std::string(text, length);
			free(text);
			now += 10 * Control::MILLISECOND;
		}
	};
}

void MachineTests()
{
	Rig rig;
	Check::Alpha1::Inputs::Seq_t& sm = rig.in.Seq;

	/*
	 * Step 1: Leave the first state on its unconditional trigger, entering the next on the same cycle, the state left kept as the previous, which held the first state before.
	 */
	Assert(sm.PreviousState == Seq_State::Start);
	rig.Cycle();
	Assert(sm.CurrentState == Seq_State::Descent);
	Assert(sm.PreviousState == Seq_State::Start);
	Assert(sm.CurrentPhase == Seq_Phase::Cruise);
	AssertEqual(sm.StateEntryTime, 0);
	AssertEqual(sm.Tick, 1u);
	Assert(sm.Enabled.cruise && sm.Enabled.hold && !sm.Enabled.final);
	AssertEqual(rig.trace, std::string("Seq state=Descent Gear=0 Beacon=false Lamps=[0,0] Signal={1,-3}\n"));

	/*
	 * Step 2: Stay while no trigger holds, then move on the first that does, stamping the entry.
	 */
	rig.Cycle();
	Assert(sm.CurrentState == Seq_State::Descent);
	rig.state.Level = 50;
	rig.Cycle();
	Assert(sm.CurrentState == Seq_State::Approach);
	Assert(sm.PreviousState == Seq_State::Descent);
	AssertEqual(sm.StateEntryTime, 20 * Control::MILLISECOND);
	Assert(sm.CurrentPhase == Seq_Phase::Final);
	Assert(!sm.Enabled.cruise && sm.Enabled.hold && sm.Enabled.final);
	Assert(sm.Beacon);
	AssertEqual(sm.Gear, 0);

	/*
	 * Step 3: Apply each event on its tick after entry: the gear, lamps and signal two cycles in, the signal a struct's members at once.
	 */
	rig.Cycle();
	AssertEqual(sm.Gear, 0);
	rig.Cycle();
	AssertEqual(sm.Gear, 1);
	AssertEqual(sm.Lamps[0], 1);
	AssertEqual(sm.Lamps[1], 2);
	AssertEqual(sm.Signal.Low, 4);
	AssertEqual(sm.Signal.Count, -7);
	AssertEqual(rig.trace, std::string("Seq state=Approach Gear=1 Beacon=true Lamps=[1,2] Signal={4,-7}\n"));

	/*
	 * Step 4: Hold a trigger until every one of its conditions holds.
	 */
	rig.state.Level = 5;
	rig.Cycle();
	Assert(sm.CurrentState == Seq_State::Approach);
	rig.state.Go = true;
	rig.Cycle();
	Assert(sm.CurrentState == Seq_State::Flare);

	/*
	 * Step 5: Raise a timeout on its tick and act on it the cycle after, so a dwell costs one cycle.
	 */
	rig.state.Level = 1;
	rig.Cycle();
	Assert(sm.CurrentState == Seq_State::Landed);
	Assert(sm.CurrentPhase == Seq_Phase::None);
	Assert(!sm.Beacon);
	rig.Cycle();
	Assert(sm.CurrentState == Seq_State::Landed);
	Assert(sm.Pending == Check::Alpha::Seq_Command::SAFE);
	rig.Cycle();
	Assert(sm.CurrentState == Seq_State::Safed);
	Assert(!sm.Enabled.cruise && !sm.Enabled.hold && !sm.Enabled.final);

	/*
	 * Step 6: Stay in a state no command leaves.
	 */
	rig.Cycle();
	rig.Cycle();
	Assert(sm.CurrentState == Seq_State::Safed);
	AssertEqual(sm.Tick, 3u);
}
