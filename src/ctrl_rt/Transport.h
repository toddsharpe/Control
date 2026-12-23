#pragma once

#include "ctrl_rt/Error.h"
#include "ctrl_rt/Frame.h"
#include "ctrl_rt/Platform.h"
#include <cstddef>
#include <cstdint>
#include <cstring>

namespace Control
{
	template <typename M, auto service>
	struct Socket
	{
		static bool OpenTx()
		{
			return tx.Init(service);
		}

		static bool OpenRx()
		{
			return rx.Init(service, M::RX_FRAMES, M::RX_SIZE);
		}

		static void Write(const uint8_t* const frame, const size_t length)
		{
			tx.Write(frame, length);
		}

		static size_t Read(uint8_t* const frame, const size_t length)
		{
			return rx.Read(frame, length);
		}

	private:
		static inline Platform::UdpTx tx;
		static inline Platform::UdpRx rx;
	};

	template <typename M, auto service>
	struct Memory
	{
		static bool OpenTx()
		{
			return buffer.Init(service);
		}

		static bool OpenRx()
		{
			RET_IF_NOT(buffer.Init(service), false);
			buffer.Take();
			return true;
		}

		static void Write(const uint8_t* const frame, const size_t length)
		{
			memcpy(buffer.Back().bytes, frame, length);
			buffer.Publish();
		}

		static size_t Read(uint8_t* const frame, const size_t length)
		{
			if (!buffer.Take())
				return 0;
			const size_t size = length < M::SIZE ? length : M::SIZE;
			memcpy(frame, buffer.Front().bytes, size);
			return size;
		}

	private:
		static inline Platform::TripleBuffer<frame_t<M::SIZE>> buffer;
	};
}
