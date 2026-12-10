#include "Asserts.h"
#include "check/Model.h"
#include <cstdio>
#include <iterator>
#include <type_traits>

void CalcTests()
{
	const Control::cycle_t cycle = { 0, 10 * Control::MILLISECOND };

	/*
	 * Step 1: Give a calc only references: read-only to what it reads, writable to what it writes, so it can write nothing else.
	 */
	static_assert(std::is_same_v<decltype(Check::Calc::Descend::Inputs::Cmd_t::Go), const bool&>);
	static_assert(std::is_same_v<decltype(Check::Calc::Descend::Outputs::All_t::U32), uint32_t&>);
	static_assert(std::is_same_v<decltype(Check::Calc::Descend::Outputs::Grid), float (&)[2][3]>);
	static_assert(std::is_same_v<decltype(Check::Calc::Notice::Inputs::Rx_t::alpha1_t::Alpha_to_Beta_t::Count), const uint32_t&>);
	AssertEqual(cycle.Dt(), 0.01f);

	/*
	 * Step 2: Run a calc on values of the test's own, with no node: Notice copies the count and height it is given into the outputs it is given.
	 */
	const uint32_t frames = 3;
	const Check::Meters height = 4.5f;
	uint32_t count = 0;
	bool seen = false;
	Check::Meters top = 0;
	Check::Calc::Notice::Run({ { { { frames } } }, height }, { count, seen, top }, cycle);
	AssertEqual(count, 3u);
	Assert(seen);
	AssertEqual(top, 4.5f);

	/*
	 * Step 3: Run alpha's calcs in its order, Trim only while the Final phase enables it, which Seq enters on the ninth cycle once Descend has brought Level down to 60.
	 */
	Check::Alpha1::State state{};
	Check::Alpha1::Inputs in{};
	Check::Alpha1::Memory memory{};
	const Check::Alpha1::Views views(state, in);
	FILE* const console = stdout;
	stdout = fopen("/dev/null", "w");
	for (int i = 0; i < 8; i++)
		Check::Alpha1::Node::Run(views, memory, i * 10 * Control::MILLISECOND);
	const bool before = in.Seq.Enabled.Trim;
	const uint32_t idle = state.Trim.Count;
	Check::Alpha1::Node::Run(views, memory, 80 * Control::MILLISECOND);
	const uint32_t first = state.Trim.Count;
	const uint32_t first_lag = state.Lag;
	Check::Alpha1::Node::Run(views, memory, 90 * Control::MILLISECOND);
	fclose(stdout);
	stdout = console;

	Assert(!before);
	AssertEqual(idle, 0u);
	Assert(in.Seq.CurrentState == Check::Alpha::Seq_State::Approach && in.Seq.Enabled.Trim);
	AssertEqual(first, 1u);
	AssertEqual(state.Trim.Count, 2u);
	AssertEqual(state.Level, 50);
	AssertEqual(state.All.U32, 7u + 10u);

	/*
	 * Step 4: Run one calc as two instances, each wired to its own field with its own params and its own memory: Tally counts every cycle by two, into All.Pose.Tally beside Descend's Pose.
	 */
	AssertEqual(state.All.Pose.Tally, 20u);
	AssertEqual(memory.Tally.Runs, 10u);
	AssertEqual(memory.Trim.Runs, 2u);

	/*
	 * Step 5: Read a prev input as the last cycle left it: Descend runs before Trim, so it sees Trim's count a cycle late.
	 */
	AssertEqual(first_lag, 0u);
	AssertEqual(state.Lag, 1u);

	/*
	 * Step 6: Start each instance once, before its first cycle, with its own params as its Init's template argument: Tally's step is two and Trim's one.
	 */
	Check::Alpha1::Memory started{};
	Check::Alpha1::Node::Init(views, started);
	AssertEqual(started.Tally.Started, 2u);
	AssertEqual(started.Trim.Started, 1u);
	AssertEqual(started.Tally.Marked, -12);
	AssertEqual(started.Tally.Runs, 0u);

	/*
	 * Step 7: Read a list input through the addresses of the fields its instance names, bound once: Sum adds up the test's own counts alone, and on beta1, whose views are bound before its fields are set, its receive count, Notice's copy of it, alpha1's All.U32 and a constant 100, which its Views holds.
	 */
	static_assert(std::is_same_v<decltype(Check::Calc::Sum::Inputs::Counts), Control::List<uint32_t>>);
	static_assert(std::forward_iterator<Control::List<uint32_t>::Iterator>);
	const uint32_t counts[] = { 1, 2, 3 };
	const uint32_t* const fields[] = { &counts[0], &counts[1], &counts[2] };
	uint32_t total = 0;
	Check::Calc::Sum::Run({ fields }, { total }, cycle);
	AssertEqual(total, 6u);

	Check::Beta1::State beta{};
	Check::Beta1::Inputs beta_in{};
	Check::Beta1::Memory beta_memory{};
	const Check::Beta1::Views beta_views(beta, beta_in);
	beta_in.Rx.alpha1.Alpha_to_Beta.Count = 3;
	beta_in.alpha1.All.U32 = 4;
	Check::Beta1::RunNotice(beta_views, beta_memory, cycle);
	Check::Beta1::RunSum(beta_views, beta_memory, cycle);
	AssertEqual(beta.Total, 110u);
	AssertEqual(Check::Beta1::Views::value_Sum_Counts_3, 100u);
}
