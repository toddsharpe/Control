#pragma once

#include <atomic>
#include <cstddef>
#include <cstdint>
#include <type_traits>

namespace Control::Linux
{
	struct TripleState
	{
		static constexpr uint8_t SLOT = 0x3;
		static constexpr uint8_t FRESH = 0x4;

		uint32_t magic;
		uint32_t size;
		std::atomic<uint8_t> middle;
		uint8_t back;
		uint8_t front;
	};

	/**
	 * Maps the named shared memory object a triple buffer lives in, setting its state up when the object is new, was left by a buffer of another size, or no longer gives each side a slot of its own.
	 *
	 * @param name The object's name.
	 * @param size The buffer's size, state and slots, in bytes.
	 * @return The mapped state, or null when the object could not be mapped.
	 */
	TripleState* MapTriple(const char* name, size_t size);

	/**
	 * Linux's triple buffer, for a writer and a reader in two processes or on two threads of one: three slots in a named shared memory object each side maps, the writer's back one, the reader's front one, and the middle one each trades its own for with one atomic exchange, which also carries whether the middle holds a slot the reader has not taken.
	 *
	 * @tparam T What each slot holds.
	 */
	template <typename T>
	class TripleBuffer
	{
		static_assert(std::is_trivially_copyable_v<T>);
		static_assert(std::atomic<uint8_t>::is_always_lock_free);

	public:
		using value_type = T;

		bool Init(const char* const name)
		{
			if (shared == nullptr)
				shared = reinterpret_cast<Shared*>(MapTriple(name, sizeof(Shared)));
			return shared != nullptr;
		}

		/**
		 * Gives the slot the writer fills, which the reader sees only once it is published.
		 *
		 * @return The back slot.
		 */
		T& Back()
		{
			return shared->slots[shared->state.back];
		}

		/**
		 * Publishes the back slot whole, trading it for the middle one marked as not yet taken, so the writer next fills the slot the reader last left; the exchange releases what the writer wrote.
		 */
		void Publish()
		{
			shared->state.back = shared->state.middle.exchange(shared->state.back | FRESH, std::memory_order_acq_rel) & SLOT;
		}

		/**
		 * Takes the newest slot published, when one came since the last take, trading the front slot for the middle one; the exchange acquires what the writer wrote.
		 *
		 * @return Whether a newer slot came.
		 */
		bool Take()
		{
			if ((shared->state.middle.load(std::memory_order_relaxed) & FRESH) == 0)
				return false;
			shared->state.front = shared->state.middle.exchange(shared->state.front, std::memory_order_acq_rel) & SLOT;
			return true;
		}

		/**
		 * Gives the slot the reader took last, which the writer touches only after the reader takes another.
		 *
		 * @return The front slot.
		 */
		const T& Front() const
		{
			return shared->slots[shared->state.front];
		}

	private:
		static constexpr uint8_t SLOT = TripleState::SLOT;
		static constexpr uint8_t FRESH = TripleState::FRESH;

		struct Shared
		{
			TripleState state;
			T slots[3];
		};

		Shared* shared = nullptr;
	};
}
