#include "Asserts.h"
#include "check/Model.h"
#include <cstdio>
#include <type_traits>

void CalcTests()
{
	const control::cycle_t cycle = { 0, 10 * control::MILLISECOND };

	/*
	 * Step 1: Give a calc only references: read-only to what it reads, writable to what it writes, so it can write nothing else.
	 */
	static_assert(std::is_same_v<decltype(check::calc::Descend::Inputs::Cmd_t::Go), const bool&>);
	static_assert(std::is_same_v<decltype(check::calc::Descend::Outputs::All_t::U32), uint32_t&>);
	static_assert(std::is_same_v<decltype(check::calc::Descend::Outputs::Grid), float (&)[2][3]>);
	static_assert(std::is_same_v<decltype(check::calc::Notice::Inputs::Rx_t::alpha1_t::Data_t::Count), const uint32_t&>);
	AssertEqual(cycle.Dt(), 0.01f);

	/*
	 * Step 2: Run a calc on values of the test's own, with no node: Notice copies the count it is given into the outputs it is given.
	 */
	const uint32_t frames = 3;
	uint32_t count = 0;
	bool seen = false;
	check::calc::Notice::Run({ { { { frames } } } }, { count, seen }, cycle);
	AssertEqual(count, 3u);
	Assert(seen);

	/*
	 * Step 3: Run alpha's calcs in its order, Trim only while the Final phase enables it, which Seq enters on the ninth cycle once Descend has brought Level down to 60.
	 */
	check::alpha1::State state{};
	check::alpha1::Inputs in{};
	check::alpha1::Memory memory{};
	FILE* const console = stdout;
	stdout = fopen("/dev/null", "w");
	for (int i = 0; i < 8; i++)
		check::alpha1::Node::Run(state, in, memory, i * 10 * control::MILLISECOND);
	const bool before = in.Seq.Enabled.Trim;
	const uint32_t idle = state.Trim.Count;
	check::alpha1::Node::Run(state, in, memory, 80 * control::MILLISECOND);
	const uint32_t first = state.Trim.Count;
	const uint32_t first_lag = state.Lag;
	check::alpha1::Node::Run(state, in, memory, 90 * control::MILLISECOND);
	fclose(stdout);
	stdout = console;

	Assert(!before);
	AssertEqual(idle, 0u);
	Assert(in.Seq.CurrentState == check::Alpha::Seq_State::Approach && in.Seq.Enabled.Trim);
	AssertEqual(first, 1u);
	AssertEqual(state.Trim.Count, 2u);
	AssertEqual(state.Level, 50);
	AssertEqual(state.All.U32, 7u + 10u);

	/*
	 * Step 4: Run one calc as two instances, each wired to its own field with its own params and its own memory: Tally counts every cycle by two.
	 */
	AssertEqual(state.Tally.Count, 20u);
	AssertEqual(memory.Tally.Runs, 10u);
	AssertEqual(memory.Trim.Runs, 2u);

	/*
	 * Step 5: Read a prev input as the last cycle left it: Descend runs before Trim, so it sees Trim's count a cycle late.
	 */
	AssertEqual(first_lag, 0u);
	AssertEqual(state.Lag, 1u);
}
