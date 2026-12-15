#pragma once

#include "runtime/Net.h"
#include <cstddef>
#include <cstdint>
#include <deque>
#include <vector>

namespace Control::Platform
{
	class UdpRx
	{
	public:
		bool Init(const Net::endpoint_t& endpoint, size_t frames, size_t size);
		size_t Read(uint8_t* buffer, size_t length);

		std::deque<std::vector<uint8_t>> queue;
	};

	class UdpTx
	{
	public:
		bool Init(const Net::endpoint_t& endpoint);
		bool Write(const uint8_t* frame, size_t length);

	private:
		uint64_t key = 0;
	};

	template <typename T>
	class TripleBuffer
	{
	public:
		bool Init(const char*)
		{
			return true;
		}

		T& Back()
		{
			return slots[back];
		}

		void Publish()
		{
			const int published = back;
			back = middle;
			middle = published;
			fresh = true;
		}

		bool Take()
		{
			if (!fresh)
				return false;
			const int taken = middle;
			middle = front;
			front = taken;
			fresh = false;
			return true;
		}

		const T& Front() const
		{
			return slots[front];
		}

	private:
		T slots[3] = {};
		int back = 0;
		int middle = 1;
		int front = 2;
		bool fresh = false;
	};
}
