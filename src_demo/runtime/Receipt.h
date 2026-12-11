#pragma once

#include "runtime/Time.h"

namespace Control
{
	/**
	 * Clears a receipt's connected once its message's period has passed since the last valid frame or slot it counted in, so it says whether the one due by this cycle came: counting one in sets it, and the cycle one was due on without it clears it.
	 *
	 * @tparam T_receipt The generated receipt, with Count, Time, Stamp and Connected.
	 * @param[in,out] receipt The receipt.
	 * @param now The cycle's time.
	 * @param period The message's period, a whole number of the receiver's cycles.
	 */
	template <typename T_receipt>
	inline void Expect(T_receipt& receipt, const nano_t now, const nano_t period)
	{
		if (now - receipt.time >= period)
			receipt.connected = false;
	}
}
