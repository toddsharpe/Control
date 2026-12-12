#include "Asserts.h"
#include "check/Model.h"
#include "runtime/Dispatch.h"
#include "runtime/Machine.h"
#include <cstdio>
#include <cstdlib>
#include <string>

namespace
{
	using check::alpha::seq_Phase;
	using check::alpha::seq_State;

	/**
	 * Runs alpha's machine one cycle at a time on its views, then writes each of its outputs the operator may override, as the node would before its calcs, and keeps what it traced.
	 */
	struct Rig
	{
		check::alpha1::State state{};
		check::alpha1::Inputs in{};
		const Control::Bound<check::alpha1::Views> views{ state, in };
		Control::nano_t now = 0;
		std::string trace;

		void Cycle()
		{
			char* text = nullptr;
			size_t length = 0;
			FILE* const captured = open_memstream(&text, &length);
			FILE* const console = stdout;
			stdout = captured;
			const Control::cycle_t cycle{ now, check::alpha1::Node::PERIOD };
			Control::Machine<check::alpha1::seq>::Run(views.seq_in, views.seq_out, cycle);
			Control::Override::Run(views.seq_override, cycle);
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
	check::alpha1::Inputs::seq_t& sm = rig.in.seq;

	/*
	 * Step 1: Leave the first state on its unconditional trigger, entering the next on the same cycle, the state left kept as the previous, which held the first state before.
	 */
	Assert(sm.previous_state == seq_State::Start);
	rig.Cycle();
	Assert(sm.current_state == seq_State::Descent);
	Assert(sm.previous_state == seq_State::Start);
	Assert(sm.current_phase == seq_Phase::Cruise);
	AssertEqual(sm.state_entry_time, 0);
	AssertEqual(sm.tick, 1u);
	Assert(sm.enabled.cruise && sm.enabled.hold && !sm.enabled.final);
	AssertEqual(rig.trace, std::string("seq state=Descent gear=0 beacon=false lamps=[0,0] signal={1,-3}\n"));

	/*
	 * Step 2: Stay while no trigger holds, then move on the first that does, stamping the entry.
	 */
	rig.Cycle();
	Assert(sm.current_state == seq_State::Descent);
	rig.in.level = 50;
	rig.Cycle();
	Assert(sm.current_state == seq_State::Approach);
	Assert(sm.previous_state == seq_State::Descent);
	AssertEqual(sm.state_entry_time, 20 * Control::MILLISECOND);
	Assert(sm.current_phase == seq_Phase::Final);
	Assert(!sm.enabled.cruise && sm.enabled.hold && sm.enabled.final);
	Assert(sm.beacon);
	AssertEqual(sm.gear, 0);

	/*
	 * Step 3: Apply each event on its tick after entry: the gear, lamps and signal two cycles in, the signal a struct's members at once.
	 */
	rig.Cycle();
	AssertEqual(sm.gear, 0);
	rig.Cycle();
	AssertEqual(sm.gear, 1);
	AssertEqual(sm.lamps[0], 1);
	AssertEqual(sm.lamps[1], 2);
	AssertEqual(sm.signal.low, 4);
	AssertEqual(sm.signal.count, -7);
	AssertEqual(rig.trace, std::string("seq state=Approach gear=1 beacon=true lamps=[1,2] signal={4,-7}\n"));

	/*
	 * Step 4: Hold a trigger until every one of its conditions holds.
	 */
	rig.in.level = 5;
	rig.Cycle();
	Assert(sm.current_state == seq_State::Approach);
	rig.in.go = true;
	rig.Cycle();
	Assert(sm.current_state == seq_State::Flare);

	/*
	 * Step 5: Raise a timeout on its tick and act on it the cycle after, so a dwell costs one cycle.
	 */
	rig.in.level = 1;
	rig.Cycle();
	Assert(sm.current_state == seq_State::Landed);
	Assert(sm.current_phase == seq_Phase::None);
	Assert(!sm.beacon);
	rig.Cycle();
	Assert(sm.current_state == seq_State::Landed);
	Assert(sm.pending == check::alpha::seq_Command::SAFE);
	rig.Cycle();
	Assert(sm.current_state == seq_State::Safed);
	Assert(!sm.enabled.cruise && !sm.enabled.hold && !sm.enabled.final);

	/*
	 * Step 6: Stay in a state no command leaves.
	 */
	rig.Cycle();
	rig.Cycle();
	Assert(sm.current_state == seq_State::Safed);
	AssertEqual(sm.tick, 3u);
}
