#include "Asserts.h"
#include "check/Model.h"
#include "check/beta1/Doubler/Task.h"
#include "check/beta1/Links.h"
#include "runtime/Node.h"
#include "runtime/Task.h"
#include "platform/linux/TripleBuffer.h"
#include "sim/Bus.h"
#include "sim/Sim.h"
#include <atomic>
#include <cstdint>
#include <thread>

namespace
{
	/**
	 * A value and its complement, which a reader taking a slot half written would see disagree.
	 */
	struct pair_t
	{
		uint32_t value;
		uint32_t check;
	};
}

void TaskTests()
{
	using bus_t = Sim::Bus<Check::NODE_COUNT>;
	using links_t = Check::beta1::Links<Control::Linux::TripleBuffer>;

	/*
	 * Step 1: Take the newest slot published and none before the first, a reader keeping what it took until a newer one comes.
	 */
	Control::Linux::TripleBuffer<uint32_t> buffer;
	Assert(!buffer.Take());
	AssertEqual(buffer.Front(), 0u);
	buffer.Back() = 1;
	buffer.Publish();
	buffer.Back() = 2;
	buffer.Publish();
	Assert(buffer.Take());
	AssertEqual(buffer.Front(), 2u);
	Assert(!buffer.Take());
	AssertEqual(buffer.Front(), 2u);
	buffer.Back() = 3;
	buffer.Publish();
	Assert(buffer.Take());
	AssertEqual(buffer.Front(), 3u);

	/*
	 * Step 2: Never take a slot half written, nor one older than the last taken, the writer and the reader each on a thread of its own.
	 */
	static Control::Linux::TripleBuffer<pair_t> pairs;
	constexpr uint32_t writes = 200000;
	std::atomic<bool> written = false;
	std::thread writer([&]
	{
		for (uint32_t i = 1; i <= writes; i++)
		{
			pair_t& slot = pairs.Back();
			slot.value = i;
			slot.check = ~i;
			pairs.Publish();
		}
		written = true;
	});
	uint32_t torn = 0;
	uint32_t backwards = 0;
	uint32_t last = 0;
	for (bool finished = false; !finished;)
	{
		finished = written;
		if (!pairs.Take())
			continue;
		const pair_t& slot = pairs.Front();
		torn += slot.check != ~slot.value;
		backwards += slot.value < last;
		last = slot.value;
	}
	writer.join();
	AssertEqual(torn, 0u);
	AssertEqual(backwards, 0u);
	AssertEqual(pairs.Front().value, writes);

	/*
	 * Step 3: Run a node with a task beside it on their links, the task a runner of its own, and a node with none on no links.
	 */
	static_assert(Control::TripleBuffer<Control::Linux::TripleBuffer<Control::stamped_t<Check::Message::Beta_to_Doubler::Payload>>>);
	static_assert(Control::Runner<Control::Task<Check::beta1::Doubler::Task, links_t>>);
	static_assert(Control::Node<Check::beta1::Node, bus_t::Port, links_t>::HOSTS && !Control::Node<Check::alpha1::Node, bus_t::Port>::HOSTS);
	static_assert(Check::beta1::Doubler::Task::PERIOD == 5 * Control::MILLISECOND);
	static_assert(Check::beta1::Beta_to_Doubler::DIVIDER == 1 && Check::beta1::Doubler::Doubler_to_Beta::DIVIDER == 2);

	static bus_t bus;
	bus_t::Port alpha_port = bus.Attach(Check::alpha1::INDEX, Check::alpha1::LISTENS);
	bus_t::Port beta_port = bus.Attach(Check::beta1::INDEX, Check::beta1::LISTENS);
	links_t links;
	auto alpha = Control::MakeNode<Check::alpha1::Node>(alpha_port);
	auto beta = Control::MakeNode<Check::beta1::Node>(beta_port, links);
	auto doubler = Control::MakeTask<Check::beta1::Doubler::Task>(links);

	FILE* const console = stdout;
	stdout = fopen("/dev/null", "w");
	Sim::Simulate(Control::SECOND, [](Control::nano_t) {}, alpha, beta, doubler);
	fclose(stdout);
	stdout = console;
	AssertEqual(beta.Cycles(), 50u);
	AssertEqual(doubler.Cycles(), 200u);

	/*
	 * Step 4: Take what the node last published on the task's next cycle, and what the task published on the node's, each field keeping its name on either side, each side counting in each take, when it took it and when it was published.
	 */
	doubler.Cycle(Control::SECOND);
	Assert(beta.State().Total > 0);
	AssertEqual(doubler.Inputs().Total, beta.State().Total);
	AssertEqual(doubler.State().Doubled, 2 * beta.State().Total);
	AssertEqual(doubler.Inputs().Rx.beta1.Beta_to_Doubler.Count, 50u);
	AssertEqual(doubler.Inputs().Rx.beta1.Beta_to_Doubler.Stamp, 980 * Control::MILLISECOND);
	beta.Cycle(Control::SECOND);
	AssertEqual(beta.Inputs().Doubled, doubler.State().Doubled);
	AssertEqual(beta.Inputs().Rx.Doubler.Doubler_to_Beta.Time, Control::SECOND);
	AssertEqual(beta.Inputs().Rx.Doubler.Doubler_to_Beta.Stamp, Control::SECOND);

	/*
	 * Step 5: Copy an array through a triple buffer element by element, keep each copy as it was when nothing newer came, and publish only on a share's cycles: Doubler_to_Beta on every second of Doubler's.
	 */
	Control::stamped_t<Check::Message::Beta_to_Doubler::Payload>& slot = links.Beta_to_Doubler.Back();
	slot = {};
	slot.payload.alpha1.Ramp[2] = 77;
	links.Beta_to_Doubler.Publish();
	doubler.Cycle(Control::SECOND + 5 * Control::MILLISECOND);
	AssertEqual(doubler.Inputs().alpha1.Ramp[2], 77);
	AssertEqual(doubler.Inputs().Total, 0u);
	Assert(!links.Doubler_to_Beta.Take());
	doubler.Cycle(Control::SECOND + 10 * Control::MILLISECOND);
	AssertEqual(doubler.Inputs().alpha1.Ramp[2], 77);
	Assert(links.Doubler_to_Beta.Take());
	AssertEqual(links.Doubler_to_Beta.Front().payload.Doubled, 0u);
}
