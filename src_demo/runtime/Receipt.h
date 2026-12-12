#pragma once

#include "runtime/Time.h"
#include <cstddef>
#include <cstdint>
#include <type_traits>

namespace Control
{
	/**
	 * A message's newest valid frame as its receiver holds it, from when it came until the step of its dispatch that takes it: its devices, when it was sent, and whether one waits.
	 *
	 * @tparam T The message's devices.
	 */
	template <typename T>
	struct held_t
	{
		nano_t stamp;
		T payload;
		bool waiting;
	};

	/**
	 * A message's receipt as the step taking it writes it: how many it took, when it took the last, when that one was sent, and whether one came when last due.
	 */
	struct receipt_t
	{
		uint32_t& count;
		nano_t& time;
		nano_t& stamp;
		bool& connected;
	};

	/**
	 * Takes a held frame once: whether one waits, which then no longer does.
	 *
	 * @tparam T The message's devices.
	 * @param[in,out] held The held frame.
	 *
	 * @return Whether one was waiting.
	 */
	template <typename T>
	inline bool Claim(held_t<T>& held)
	{
		const bool waiting = held.waiting;
		held.waiting = false;
		return waiting;
	}

	/**
	 * Copies a value into or out of a held frame or a triple buffer's slot, an array element by element, since C++ assigns no array whole.
	 *
	 * @tparam T The value's type.
	 * @param[out] to Where the value goes.
	 * @param from The value.
	 */
	template <typename T>
	constexpr void Copy(T& to, const T& from)
	{
		if constexpr (std::is_array_v<T>)
		{
			for (size_t i = 0; i < std::extent_v<T>; i++)
				Copy(to[i], from[i]);
		}
		else
		{
			to = from;
		}
	}

	/**
	 * Counts a held frame or a triple buffer's slot in as its step takes it: one more taken, when it was taken and when it was sent, and connected.
	 *
	 * @tparam T_slot The held frame's or slot's type, with its stamp.
	 * @tparam T_receipt The generated receipt, with Count, Time, Stamp and Connected.
	 * @param slot The held frame or slot taken.
	 * @param[in,out] receipt The receipt.
	 * @param now The time it was taken.
	 */
	template <typename T_slot, typename T_receipt>
	inline void Taken(const T_slot& slot, T_receipt& receipt, const nano_t now)
	{
		receipt.count++;
		receipt.time = now;
		receipt.stamp = slot.stamp;
		receipt.connected = true;
	}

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
