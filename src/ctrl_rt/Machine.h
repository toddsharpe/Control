#pragma once

#include <cstdint>

namespace Control
{
	/**
	 * What every state machine does the same way, whatever its states: stamping the entry to a state, moving to another, and keeping the time of each cycle it runs; ctrlgen renders the rest of a machine from its file.
	 */
	struct Machine
	{
		/**
		 * Stamps the first state's entry with the time of the machine's first cycle, while no state has been entered.
		 *
		 * @tparam Inputs The machine's inputs as ctrlgen renders them, the cycle's time among them.
		 * @tparam Outputs The machine's outputs as ctrlgen renders them.
		 * @param in The machine's inputs.
		 * @param[out] out The machine's outputs.
		 */
		template <typename Inputs, typename Outputs>
		static void Enter(const Inputs& in, const Outputs& out)
		{
			if (out.state_entry_time == 0)
				out.state_entry_time = in.cycle_time;
		}

		/**
		 * Moves a machine to another state, keeping the one it leaves and stamping the new one's entry time.
		 *
		 * @tparam Inputs The machine's inputs as ctrlgen renders them, the cycle's time among them.
		 * @tparam Outputs The machine's outputs as ctrlgen renders them.
		 * @tparam State The machine's states.
		 * @param in The machine's inputs.
		 * @param[out] out The machine's outputs.
		 * @param target The state to move to.
		 */
		template <typename Inputs, typename Outputs, typename State>
		static void Move(const Inputs& in, const Outputs& out, const State target)
		{
			out.previous_state = out.current_state;
			out.current_state = target;
			out.state_entry_time = in.cycle_time;
		}

		template <typename Inputs, typename Outputs>
		static bool Due(const Inputs& in, const Outputs& out, const int64_t time)
		{
			return in.cycle_time - out.state_entry_time >= time && out.last_time - out.state_entry_time < time;
		}

		/**
		 * Keeps the cycle's time as the last the machine ran.
		 *
		 * @tparam Inputs The machine's inputs as ctrlgen renders them, the cycle's time among them.
		 * @tparam Outputs The machine's outputs as ctrlgen renders them.
		 * @param in The machine's inputs.
		 * @param[out] out The machine's outputs.
		 */
		template <typename Inputs, typename Outputs>
		static void Record(const Inputs& in, const Outputs& out)
		{
			out.last_time = in.cycle_time;
		}
	};
}
