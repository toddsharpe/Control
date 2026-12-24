#pragma once

#include "ctrl_rt/Net.h"
#include <cstddef>
#include <cstdint>
#include <deque>
#include <map>
#include <string>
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
		bool Init(const char* const name)
		{
			shared = &Named()[name];
			return true;
		}

		T& Back()
		{
			return shared->slots[shared->back];
		}

		void Publish()
		{
			const int published = shared->back;
			shared->back = shared->middle;
			shared->middle = published;
			shared->fresh = true;
		}

		bool Take()
		{
			if (!shared->fresh)
				return false;
			const int taken = shared->middle;
			shared->middle = shared->front;
			shared->front = taken;
			shared->fresh = false;
			return true;
		}

		const T& Front() const
		{
			return shared->slots[shared->front];
		}

	private:
		struct Shared
		{
			T slots[3] = {};
			int back = 0;
			int middle = 1;
			int front = 2;
			bool fresh = false;
		};

		static std::map<std::string, Shared>& Named()
		{
			static std::map<std::string, Shared> named;
			return named;
		}

		Shared* shared = nullptr;
	};
}
