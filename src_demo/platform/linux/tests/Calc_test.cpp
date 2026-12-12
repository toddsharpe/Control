#include "Asserts.h"
#include "check/Model.h"
#include "runtime/Dispatch.h"
#include "runtime/Node.h"
#include <cstdio>
#include <iterator>
#include <type_traits>

namespace
{
	/**
	 * A link that drops what a node sends and brings it nothing, for a test running a node's dispatch on its own.
	 */
	struct Dropped
	{
		bool Send(const size_t, const uint8_t* const, const size_t)
		{
			return true;
		}

		size_t Receive(uint8_t* const, const size_t, size_t&)
		{
			return 0;
		}
	};
}

void CalcTests()
{
	const Control::cycle_t cycle = { 0, 10 * Control::MILLISECOND };

	/*
	 * Step 1: Give a calc only references: read-only to what it reads, writable to what it writes, so it can write nothing else.
	 */
	static_assert(std::is_same_v<decltype(check::Calc::Descend::Inputs::cmd_t::go), const bool&>);
	static_assert(std::is_same_v<decltype(check::Calc::Descend::Outputs::all_t::u32), uint32_t&>);
	static_assert(std::is_same_v<decltype(check::Calc::Descend::Outputs::Grid), float (&)[2][3]>);
	static_assert(std::is_same_v<decltype(check::Calc::Notice::Inputs::rx_t::alpha1_t::alpha_to_beta_t::count), const uint32_t&>);
	AssertEqual(cycle.Dt(), 0.01f);

	/*
	 * Step 2: Run a calc on values of the test's own, with no node: Notice copies the count and height it is given into the outputs it is given.
	 */
	const uint32_t frames = 3;
	const check::meters height = 4.5f;
	uint32_t count = 0;
	bool seen = false;
	check::meters top = 0;
	check::Calc::Notice::Run({ { { { frames } } }, height }, { count, seen, top }, cycle);
	AssertEqual(count, 3u);
	Assert(seen);
	AssertEqual(top, 4.5f);

	/*
	 * Step 3: Run alpha's calcs in its order, Trim only while the Final phase enables it, which seq enters on the ninth cycle once Descend has brought Level down to 60.
	 */
	check::alpha1::State state{};
	check::alpha1::Inputs in{};
	check::alpha1::Memory memory{};
	check::alpha1::Inbox inbox{};
	const Control::Bound<check::alpha1::Views> views{ state, in };
	Dropped link;
	FILE* const console = stdout;
	stdout = fopen("/dev/null", "w");
	for (int i = 0; i < 8; i++)
		Control::Dispatch<check::alpha1::Node>::Run(link, Control::NO_LINKS, inbox, views, memory, i, i * 10 * Control::MILLISECOND);
	const bool before = in.seq.enabled.Trim;
	const uint32_t idle = in.trim.count;
	Control::Dispatch<check::alpha1::Node>::Run(link, Control::NO_LINKS, inbox, views, memory, 8, 80 * Control::MILLISECOND);
	const uint32_t first = in.trim.count;
	const uint32_t first_lag = in.lag;
	Control::Dispatch<check::alpha1::Node>::Run(link, Control::NO_LINKS, inbox, views, memory, 9, 90 * Control::MILLISECOND);
	fclose(stdout);
	stdout = console;

	Assert(!before);
	AssertEqual(idle, 0u);
	Assert(in.seq.current_state == check::alpha::seq_State::Approach && in.seq.enabled.Trim);
	AssertEqual(first, 1u);
	AssertEqual(in.trim.count, 2u);
	AssertEqual(in.level, 50);
	AssertEqual(in.all.u32, 7u + 10u);

	/*
	 * Step 4: Run one calc as two instances, each wired to its own field with its own params and its own memory: Tally counts every cycle by two, into All.Pose.Tally beside Descend's Pose.
	 */
	AssertEqual(in.all.pose.tally, 20u);
	AssertEqual(memory.Tally.Runs, 10u);
	AssertEqual(memory.Trim.Runs, 2u);

	/*
	 * Step 5: Read a prev input as the last cycle left it: Descend runs before Trim, so it sees Trim's count a cycle late.
	 */
	AssertEqual(first_lag, 0u);
	AssertEqual(in.lag, 1u);

	/*
	 * Step 6: Start each instance once, before its first cycle, with its own params as its Init's template argument: Tally's step is two and Trim's one.
	 */
	check::alpha1::Memory started{};
	Control::Dispatch<check::alpha1::Node>::Init(views, started);
	AssertEqual(started.Tally.Started, 2u);
	AssertEqual(started.Trim.Started, 1u);
	AssertEqual(started.Tally.Marked, -12);
	AssertEqual(started.Tally.Runs, 0u);

	/*
	 * Step 7: Read a list input through the addresses of the fields its instance names, bound once: Sum adds up the test's own counts alone, and on beta1, whose views are bound before its fields are set, its receive count, Notice's copy of it, alpha1's All.U32 and a constant 100, which its Views holds.
	 */
	static_assert(std::is_same_v<decltype(check::Calc::Sum::Inputs::Counts), Control::List<uint32_t>>);
	static_assert(std::forward_iterator<Control::List<uint32_t>::Iterator>);
	const uint32_t counts[] = { 1, 2, 3 };
	const uint32_t* const fields[] = { &counts[0], &counts[1], &counts[2] };
	uint32_t total = 0;
	check::Calc::Sum::Run({ fields }, { total }, cycle);
	AssertEqual(total, 6u);

	check::beta1::State beta{};
	check::beta1::Inputs beta_in{};
	const Control::Bound<check::beta1::Views> beta_views{ beta, beta_in };
	beta_in.rx.alpha1.alpha_to_beta.count = 3;
	beta_in.alpha1.all.u32 = 4;
	check::Calc::Notice::Run(beta_views.Notice_in, beta_views.Notice_out, cycle);
	Control::Override::Run(beta_views.Notice_override, cycle);
	check::Calc::Sum::Run(beta_views.Sum_in, beta_views.Sum_out, cycle);
	AssertEqual(beta.total_ctrl, 110u);
	AssertEqual(check::beta1::Views::value_Sum_Counts_3, 100u);
}
