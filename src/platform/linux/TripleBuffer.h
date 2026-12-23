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

	TripleState* MapTriple(const char* name, size_t size);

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

		T& Back()
		{
			return shared->slots[shared->state.back];
		}

		void Publish()
		{
			shared->state.back = shared->state.middle.exchange(shared->state.back | FRESH, std::memory_order_acq_rel) & SLOT;
		}

		bool Take()
		{
			if ((shared->state.middle.load(std::memory_order_relaxed) & FRESH) == 0)
				return false;
			shared->state.front = shared->state.middle.exchange(shared->state.front, std::memory_order_acq_rel) & SLOT;
			return true;
		}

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
