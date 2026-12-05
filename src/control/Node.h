#pragma once

#include "control/Frame.h"
#include "control/Time.h"
#include "control/Transport.h"
#include <cstddef>
#include <cstdint>

namespace control
{
	/**
	 * Something a loop runs once a period: a node, whatever its generated type.
	 */
	class Runner
	{
	public:
		virtual ~Runner() = default;

		/**
		 * Runs one cycle.
		 *
		 * @param now The cycle's time.
		 */
		virtual void Cycle(const nano_t now) = 0;

		/**
		 * Gives the time between cycles.
		 *
		 * @return The period.
		 */
		virtual nano_t Period() const = 0;
	};

	/**
	 * A generated node as it runs: its fields, its link and its cycle count.
	 *
	 * @tparam T_node The node's generated Node, which supplies its types, rate, Receive, Run and Send.
	 */
	template <class T_node>
	class Node : public Runner
	{
	public:
		using state_t = typename T_node::state_t;
		using inputs_t = typename T_node::inputs_t;

		/**
		 * Starts every field at its default.
		 *
		 * @param transport The node's link.
		 */
		explicit Node(Transport& transport) :
			state(),
			inputs(),
			transport(transport),
			cycle()
		{
		}

		/**
		 * Runs one cycle: takes in every waiting frame, runs the machines and Step, then sends what is due.
		 *
		 * @param now The cycle's time.
		 */
		void Cycle(const nano_t now) override
		{
			uint8_t frame[MAX_FRAME];
			size_t length;
			while ((length = transport.Receive(frame, sizeof(frame))) != 0)
				T_node::Receive(frame, length, inputs, now);

			T_node::Run(state, inputs, now);
			T_node::Send(transport, cycle, now, state, inputs);
			cycle++;
		}

		nano_t Period() const override
		{
			return T_node::PERIOD;
		}

		/**
		 * Gives the fields the node's code writes.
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
		Transport& transport;
		uint64_t cycle;
	};
}
