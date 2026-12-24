#pragma once

#include <cstdint>

namespace Control
{
	/**
	 * What every alarm does the same way: counting the cycles a condition has held and latching that the alarm was active; ctrlgen renders each alarm's conditions from its file.
	 */
	struct Alarm
	{
		/**
		 * Counts the cycles in a row a condition has held, stopping at the most a count holds rather than wrapping to none, and starts again from none when it does not hold.
		 *
		 * @param held Whether the condition holds this cycle.
		 * @param count The count before this cycle.
		 *
		 * @return The count after this cycle.
		 */
		static uint32_t Count(const bool held, const uint32_t count)
		{
			return held ? (count == UINT32_MAX ? count : count + 1u) : 0u;
		}

		/**
		 * Latches an alarm's alarmed flag, which stays true once the alarm clears until the cycle the operator's reset goes from false to true. A task takes no commands, so its reset stays false and its latch stays set.
		 *
		 * @param alarm The alarm, as this cycle left it.
		 * @param reset The operator's reset command.
		 * @param[in,out] previous The reset command as the cycle before found it.
		 * @param[out] alarmed The alarm's latch.
		 */
		static void Latch(const bool alarm, const bool reset, bool& previous, bool& alarmed)
		{
			alarmed = alarm || (alarmed && (!reset || previous));
			previous = reset;
		}
	};
}
