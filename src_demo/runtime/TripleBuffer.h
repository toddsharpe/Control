#pragma once

#include "runtime/Time.h"
#include <concepts>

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
}
