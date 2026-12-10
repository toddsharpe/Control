#pragma once

#include "runtime/TripleBuffer.h"
#include <cstdint>

namespace Control::Stm32h7
{
	/**
	 * The STM32H7's triple buffer, for a writer and a reader on its one Cortex-M7 core, one or both in an interrupt: three slots, the writer's back one, the reader's front one, and the middle one each trades its own for, the trade made with interrupts masked for its two instructions so neither side can preempt the other partway.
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
		 * Publishes the back slot whole, trading it for the middle one marked as not yet taken, so the writer next fills the slot the reader last left.
		 */
		void Publish()
		{
			back = Exchange(back | FRESH) & SLOT;
		}

		/**
		 * Takes the newest slot published, when one came since the last take, trading the front slot for the middle one.
		 *
		 * @return Whether a newer slot came.
		 */
		bool Take()
		{
			if ((middle & FRESH) == 0)
				return false;
			front = Exchange(front) & SLOT;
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

		/**
		 * Swaps a value into the middle with interrupts masked, restoring the mask after, so the swap is one step to any interrupt; the memory clobbers keep the compiler from moving a slot's reads or writes across it.
		 *
		 * @param value What the middle holds after.
		 *
		 * @return What it held before.
		 */
		uint8_t Exchange(const uint8_t value)
		{
			uint32_t primask;
			__asm volatile("mrs %0, primask\n\tcpsid i" : "=r"(primask) : : "memory");
			const uint8_t was = middle;
			middle = value;
			__asm volatile("msr primask, %0" : : "r"(primask) : "memory");
			return was;
		}

		T slots[3];
		volatile uint8_t middle;
		uint8_t back;
		uint8_t front;
	};

	static_assert(Control::TripleBuffer<TripleBuffer<int>>);
}
