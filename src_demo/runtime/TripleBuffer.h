#pragma once

#include "runtime/Time.h"
#include <concepts>
#include <cstddef>
#include <type_traits>

namespace Control
{
	/**
	 * A triple buffer, which one writer and one reader share with no lock, each on a clock of its own: the writer fills the back slot and publishes it whole, and the reader takes the newest slot published, never one half written; each platform gives its own.
	 *
	 * @tparam T The buffer's type.
	 */
	template <typename T>
	concept TripleBuffer = requires(T buffer, const T& constant)
	{
		typename T::value_type;
		{ buffer.Back() } -> std::same_as<typename T::value_type&>;
		buffer.Publish();
		{ buffer.Take() } -> std::same_as<bool>;
		{ constant.Front() } -> std::same_as<const typename T::value_type&>;
	};

	/**
	 * Copies a value into or out of a triple buffer's slot, an array element by element, since C++ assigns no array whole.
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
	 * A share's slot in a triple buffer: its devices and when its writer published them, which go together, so a reader's receipt says when what it took was sent.
	 *
	 * @tparam T The share's devices.
	 */
	template <typename T>
	struct stamped_t
	{
		nano_t stamp;
		T payload;
	};

	/**
	 * Counts a share's slot in: one more taken, when it was taken and when it was published, and connected.
	 *
	 * @tparam T The share's devices.
	 * @tparam T_receipt The generated receipt, with Count, Time, Stamp and Connected.
	 * @param slot The slot taken.
	 * @param[in,out] receipt The receipt.
	 * @param now The time it was taken.
	 */
	template <typename T, typename T_receipt>
	inline void Taken(const stamped_t<T>& slot, T_receipt& receipt, const nano_t now)
	{
		receipt.count++;
		receipt.time = now;
		receipt.stamp = slot.stamp;
		receipt.connected = true;
	}
}
