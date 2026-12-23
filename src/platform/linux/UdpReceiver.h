#pragma once

#include "ctrl_rt/Net.h"
#include <cstddef>
#include <cstdint>

namespace Control::Linux
{
	class UdpReceiver
	{
	public:
		UdpReceiver();

		~UdpReceiver();

		UdpReceiver(const UdpReceiver&) = delete;

		UdpReceiver& operator=(const UdpReceiver&) = delete;

		bool Init(const Net::endpoint_t& endpoint, const size_t frames, const size_t size);

		size_t Read(uint8_t* const buffer, const size_t length);

	private:
		int fd;
	};
}
