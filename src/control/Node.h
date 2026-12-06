#pragma once

#include "control/Frame.h"
#include "control/Time.h"
#include "control/Transport.h"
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
	 * A generated node as it runs: its fields, what its calcs keep, its link and its cycle count.
	 *
	 * @tparam T_node The node's generated Node, which supplies its types, period, Init, Receive, Run and Send.
	 * @tparam T_transport The node's link.
	 */
	template <class T_node, Transport T_transport>
	class Node
	{
	public:
		using state_t = typename T_node::state_t;
		using inputs_t = typename T_node::inputs_t;
		using memory_t = typename T_node::memory_t;

		/**
		 * The time between cycles, which the loop running the node schedules it by.
		 */
		static constexpr nano_t PERIOD = T_node::PERIOD;

		/**
		 * Starts every field, and what each calc keeps, at its default, then runs each calc instance's Init in the node's order.
		 *
		 * @param transport The node's link.
		 */
		explicit Node(T_transport& transport) :
			state(),
			inputs(),
			memory(),
			transport(transport),
			cycle()
		{
			T_node::Init(state, inputs, memory);
		}

		/**
		 * Runs one cycle: takes in every waiting frame, runs the machines and calcs, then sends what is due.
		 *
		 * @param now The cycle's time.
		 */
		void Cycle(const nano_t now)
		{
			uint8_t frame[MAX_FRAME];
			size_t length;
			while ((length = transport.Receive(frame, sizeof(frame))) != 0)
				T_node::Receive(frame, length, inputs, now);

			T_node::Run(state, inputs, memory, now);
			T_node::Send(transport, cycle, now, state, inputs);
			cycle++;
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
		state_t state;
		inputs_t inputs;
		memory_t memory;
		T_transport& transport;
		uint64_t cycle;
	};

	/**
	 * Makes a generated node on a link, the link's type taken from the link.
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
}
