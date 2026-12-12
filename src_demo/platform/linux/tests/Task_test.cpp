#include "Asserts.h"
#include "check/Model.h"
#include "check/beta1/doubler/Task.h"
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
	using bus_t = Sim::Bus<check::NODE_COUNT>;
	using links_t = check::beta1::Links<Control::Linux::TripleBuffer>;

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
	 * Step 3: Run a node with a task beside it on their links, the task a runner of its own, and a node with none on no links, the task's receipt connected once the run ends.
	 */
	static_assert(Control::TripleBuffer<Control::Linux::TripleBuffer<Control::stamped_t<check::Message::beta_to_doubler::Payload>>>);
	static_assert(Control::Runner<Control::Task<check::beta1::doubler::Task, links_t>>);
	static_assert(Control::Node<check::beta1::Node, bus_t::Port, links_t>::HAS_TASKS && !Control::Node<check::alpha1::Node, bus_t::Port>::HAS_TASKS);
	static_assert(check::beta1::doubler::Task::PERIOD == 5 * Control::MILLISECOND);
	static_assert(check::beta1::beta_to_doubler::DIVIDER == 1 && check::beta1::doubler::doubler_to_beta::DIVIDER == 4);

	static bus_t bus;
	bus_t::Port alpha_port = bus.Attach(check::alpha1::INDEX, check::alpha1::LISTENS);
	bus_t::Port beta_port = bus.Attach(check::beta1::INDEX, check::beta1::LISTENS);
	links_t links;
	auto alpha = Control::MakeNode<check::alpha1::Node>(alpha_port);
	auto beta = Control::MakeNode<check::beta1::Node>(beta_port, links);
	auto doubler = Control::MakeTask<check::beta1::doubler::Task>(links);

	FILE* const console = stdout;
	stdout = fopen("/dev/null", "w");
	Sim::Simulate(Control::SECOND, [](Control::nano_t) {}, alpha, beta, doubler);
	fclose(stdout);
	stdout = console;
	AssertEqual(beta.Cycles(), 50u);
	AssertEqual(doubler.Cycles(), 200u);
	Assert(doubler.Inputs().rx.beta1.beta_to_doubler.connected);

	/*
	 * Step 4: Take what the node last published on the task's next cycle, and what the task published on the node's, each field keeping its name on either side, each side counting in each take, when it took it and when it was published.
	 */
	doubler.Cycle(Control::SECOND);
	Assert(beta.Inputs().total > 0);
	AssertEqual(doubler.Inputs().total, beta.Inputs().total);
	AssertEqual(doubler.State().doubled, 2 * beta.Inputs().total);
	AssertEqual(doubler.Inputs().rx.beta1.beta_to_doubler.count, 50u);
	AssertEqual(doubler.Inputs().rx.beta1.beta_to_doubler.stamp, 980 * Control::MILLISECOND);
	beta.Cycle(Control::SECOND);
	AssertEqual(beta.Inputs().doubled, doubler.State().doubled);
	AssertEqual(beta.Inputs().rx.doubler.doubler_to_beta.time, Control::SECOND);
	AssertEqual(beta.Inputs().rx.doubler.doubler_to_beta.stamp, Control::SECOND);
	Assert(beta.Inputs().rx.doubler.doubler_to_beta.connected);

	/*
	 * Step 5: Copy an array through a triple buffer element by element, keep each copy as it was when nothing newer came, and publish only on a share's cycles: doubler_to_beta on every fourth of doubler's.
	 */
	Control::stamped_t<check::Message::beta_to_doubler::Payload>& slot = links.Get<check::Message::beta_to_doubler>().Back();
	slot = {};
	slot.payload.alpha1.ramp[2] = 77;
	links.Get<check::Message::beta_to_doubler>().Publish();
	doubler.Cycle(Control::SECOND + 5 * Control::MILLISECOND);
	AssertEqual(doubler.Inputs().alpha1.ramp[2], 77);
	AssertEqual(doubler.Inputs().total, 0u);
	Assert(!links.Get<check::Message::doubler_to_beta>().Take());
	doubler.Cycle(Control::SECOND + 10 * Control::MILLISECOND);
	doubler.Cycle(Control::SECOND + 15 * Control::MILLISECOND);
	Assert(!links.Get<check::Message::doubler_to_beta>().Take());
	doubler.Cycle(Control::SECOND + 20 * Control::MILLISECOND);
	AssertEqual(doubler.Inputs().alpha1.ramp[2], 77);
	Assert(links.Get<check::Message::doubler_to_beta>().Take());
	AssertEqual(links.Get<check::Message::doubler_to_beta>().Front().payload.doubled, 0u);

	/*
	 * Step 6: Keep a share connected while its period has not passed since the last slot taken, and drop it on the cycle one was due and none came: beta_to_doubler, last taken at 1005 ms, due again by 1025 ms.
	 */
	Assert(doubler.Inputs().rx.beta1.beta_to_doubler.connected);
	doubler.Cycle(Control::SECOND + 25 * Control::MILLISECOND);
	AssertEqual(doubler.Inputs().rx.beta1.beta_to_doubler.time, Control::SECOND + 5 * Control::MILLISECOND);
	Assert(!doubler.Inputs().rx.beta1.beta_to_doubler.connected);
}
