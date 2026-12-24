#pragma once

#include <cstdint>

namespace Control
{
	/**
	 * What every state machine does the same way, whatever its states: stamping the entry to a state, moving to another, and counting the cycles spent in one; ctrlgen renders the rest of a machine from its file.
	 */
	struct Machine
	{
		/**
		 * Stamps the time of the first cycle a machine spends in its state.
		 *
		 * @tparam Inputs The machine's inputs as ctrlgen renders them, the cycle's time among them.
		 * @tparam Outputs The machine's outputs as ctrlgen renders them.
		 * @param in The machine's inputs.
		 * @param[out] out The machine's outputs.
		 */
		template <typename Inputs, typename Outputs>
		static void Enter(const Inputs& in, const Outputs& out)
		{
			if (out.tick == 0u)
				out.state_entry_time = in.cycle_time;
		}

		/**
		 * Moves a machine to another state, keeping the one it leaves and starting the new one's tick and entry time.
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
			out.tick = 0u;
			out.state_entry_time = in.cycle_time;
		}

		template <typename Inputs, typename Outputs>
		static bool Due(const Inputs& in, const Outputs& out, const int64_t time)
		{
			return in.cycle_time - out.state_entry_time >= time && (out.tick == 0u || out.last_time - out.state_entry_time < time);
		}

		/**
		 * Counts a cycle spent in a machine's state, holding at the most the tick holds so a long stay never reads as an entry, and keeps the cycle's time as the last the machine ran.
		 *
		 * @tparam Inputs The machine's inputs as ctrlgen renders them, the cycle's time among them.
		 * @tparam Outputs The machine's outputs as ctrlgen renders them.
		 * @param in The machine's inputs.
		 * @param[out] out The machine's outputs.
		 */
		template <typename Inputs, typename Outputs>
		static void Tick(const Inputs& in, const Outputs& out)
		{
			if (out.tick < UINT32_MAX)
				out.tick++;
			out.last_time = in.cycle_time;
		}
	};
}
