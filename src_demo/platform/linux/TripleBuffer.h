#pragma once

#include "runtime/TripleBuffer.h"
#include <atomic>
#include <cstdint>

namespace Control::Linux
{
	/**
	 * Linux's triple buffer, for a writer and a reader on two threads: three slots, the writer's back one, the reader's front one, and the middle one each trades its own for with one atomic exchange, which also carries whether the middle holds a slot the reader has not taken.
	 *
	 * @tparam T What each slot holds.
	 */
	template <typename T>
	class TripleBuffer
	{
	public:
		using value_type = T;

		/**
		 * Starts every slot at its default, the middle holding none the reader has not taken.
		 */
		TripleBuffer() :
			slots(),
			middle(1),
			back(0),
			front(2)
		{
		}

		/**
		 * Gives the slot the writer fills, which the reader sees only once it is published.
		 *
		 * @return The back slot.
		 */
		T& Back()
		{
			return slots[back];
		}

		/**
		 * Publishes the back slot whole, trading it for the middle one marked as not yet taken, so the writer next fills the slot the reader last left; the exchange releases what the writer wrote.
		 */
		void Publish()
		{
			back = middle.exchange(back | FRESH, std::memory_order_acq_rel) & SLOT;
		}

		/**
		 * Takes the newest slot published, when one came since the last take, trading the front slot for the middle one; the exchange acquires what the writer wrote.
		 *
		 * @return Whether a newer slot came.
		 */
		bool Take()
		{
			if ((middle.load(std::memory_order_relaxed) & FRESH) == 0)
				return false;
			front = middle.exchange(front, std::memory_order_acq_rel) & SLOT;
			return true;
		}

		/**
		 * Gives the slot the reader took last, which the writer touches only after the reader takes another.
		 *
		 * @return The front slot.
		 */
		const T& Front() const
		{
			return slots[front];
		}

	private:
		static constexpr uint8_t SLOT = 0x3;
		static constexpr uint8_t FRESH = 0x4;

		T slots[3];
		std::atomic<uint8_t> middle;
		uint8_t back;
		uint8_t front;
	};

	static_assert(Control::TripleBuffer<TripleBuffer<int>>);
}
