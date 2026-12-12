#pragma once

#include "runtime/Cycle.h"
#include "runtime/Dispatch.h"
#include "runtime/Frame.h"
#include "runtime/Place.h"
#include "runtime/Time.h"
#include "runtime/Transport.h"
#include <concepts>
#include <cstddef>
#include <cstdint>

namespace Control
{
	/**
	 * Something a loop runs once a period: it has a Cycle taking the cycle's time, and a PERIOD fixed when it compiles.
	 *
	 * @tparam T The runner's type.
	 */
	template <typename T>
	concept Runner = requires(T runner, const nano_t now)
	{
		runner.Cycle(now);
		{ T::PERIOD } -> std::convertible_to<nano_t>;
	};

	/**
	 * The links of a node that runs no tasks beside it, through which it shares nothing.
	 */
	struct NoLinks
	{
	};

	/**
	 * The links every node running no tasks shares, which hold nothing.
	 */
	inline NoLinks NO_LINKS;

	/**
	 * A generated node as it runs: its fields and the views its calcs and messages read and write them through, static so the views are bound as the program compiles, what its calcs keep, the frames it holds until its dispatch takes them, its link, the triple buffers it shares with any tasks beside it, and its cycle count; nodes of one type share their fields and views, so a program runs one at a time.
	 *
	 * @tparam T_node The node's generated Node, which supplies its types, period, whether it runs tasks, and its dispatch as init_t, run_t and receive_t.
	 * @tparam T_transport The node's link.
	 * @tparam T_links Its Links on the platform's triple buffer when it runs tasks, which they hold too, else NoLinks.
	 */
	template <class T_node, Transport T_transport, class T_links = NoLinks>
	class Node
	{
	public:
		using state_t = typename T_node::state_t;
		using inputs_t = typename T_node::inputs_t;
		using memory_t = typename T_node::memory_t;
		using views_t = typename T_node::views_t;
		using inbox_t = typename T_node::inbox_t;

		/**
		 * Whether the node runs tasks beside it, so takes from and publishes to their triple buffers each cycle.
		 */
		static constexpr bool HAS_TASKS = T_node::HAS_TASKS;
		static_assert(HAS_TASKS != std::same_as<T_links, NoLinks>, "a node running tasks shares with them through its Links, and one running none through none");

		/**
		 * The time between cycles, which the loop running the node schedules it by.
		 */
		static constexpr nano_t PERIOD = T_node::PERIOD;

		/**
		 * Whether the loop running the node spins until each cycle is due, on a core of its own, rather than sleeping.
		 */
		static constexpr bool ISOLATED = T_node::ISOLATED;

		/**
		 * Starts every field, and what each calc keeps, at its default, then runs each calc instance's Init in the node's order on the views bound to its fields as the program compiled.
		 *
		 * @param transport The node's link.
		 * @param links The triple buffers it shares with its tasks through, or none.
		 */
		explicit Node(T_transport& transport, T_links& links = NO_LINKS) :
			memory(),
			inbox(),
			transport(transport),
			links(links),
			cycle()
		{
			state = {};
			inputs = {};
			Dispatch<T_node>::Init(views, memory);
		}

		/**
		 * Refuses a copy, which would share the original's fields.
		 */
		Node(const Node&) = delete;

		/**
		 * Runs one cycle: stamps it with its time and counts the periods skipped since the last, takes in every waiting frame through the handler of the service it came in on, a command at once and a message's held until its step, then runs its dispatch, each machine, calc instance, telemetry and share in the order it lists them, a share it takes from a frame held or its task's triple buffer and one it sends or publishes on the cycles it is due.
		 *
		 * @param now The cycle's time.
		 */
		void Cycle(const nano_t now)
		{
			const cycle_view_t::cycle_t& figures = views.Cycle_out.cycle;
			if (cycle > 0 && now - figures.control_time > PERIOD)
				figures.skipped_cycles += static_cast<uint32_t>((now - figures.control_time) / PERIOD - 1);
			figures.control_time = now;

			uint8_t frame[MAX_FRAME];
			size_t length;
			size_t service;
			while ((length = transport.Receive(frame, sizeof(frame), service)) != 0)
				Dispatch<T_node>::Receive(frame, length, service, inbox, views);

			Dispatch<T_node>::Run(transport, links, inbox, views, memory, cycle, now);
			cycle++;
		}

		/**
		 * Keeps how long a cycle took from its wakeup when it is the longest yet, which the loop running the node measures, so a simulation, which never waits, leaves it 0.
		 *
		 * @param duration The cycle's duration.
		 */
		void Took(const nano_t duration)
		{
			nano_t& longest = views.Cycle_out.cycle.max_cycle_time;
			if (duration > longest)
				longest = duration;
		}

		/**
		 * Gives the fields the node's calcs write.
		 *
		 * @return The state.
		 */
		const state_t& State() const
		{
			return state;
		}

		/**
		 * Gives the fields generated code writes.
		 *
		 * @return The inputs.
		 */
		const inputs_t& Inputs() const
		{
			return inputs;
		}

		/**
		 * Counts the cycles run.
		 *
		 * @return The count.
		 */
		uint64_t Cycles() const
		{
			return cycle;
		}

	private:
		static inline constinit state_t state{};
		static inline constinit inputs_t inputs{};
		static inline constinit const Bound<views_t> views{ state, inputs };
		memory_t memory;
		inbox_t inbox;
		T_transport& transport;
		T_links& links;
		uint64_t cycle;
	};

	/**
	 * Makes a generated node that runs no tasks on a link, the link's type taken from the link.
	 *
	 * @tparam T_node The node's generated Node.
	 * @param transport The node's link.
	 *
	 * @return The node.
	 */
	template <class T_node, Transport T_transport>
	Node<T_node, T_transport> MakeNode(T_transport& transport)
	{
		return Node<T_node, T_transport>(transport);
	}

	/**
	 * Makes a generated node on a link and the links it shares with its tasks through, NoLinks for one running none, each type taken from its argument.
	 *
	 * @tparam T_node The node's generated Node.
	 * @param transport The node's link.
	 * @param links The triple buffers it shares with its tasks through.
	 *
	 * @return The node.
	 */
	template <class T_node, Transport T_transport, class T_links>
	Node<T_node, T_transport, T_links> MakeNode(T_transport& transport, T_links& links)
	{
		return Node<T_node, T_transport, T_links>(transport, links);
	}
}
