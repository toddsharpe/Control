#pragma once

#include "ctrl_rt/Net.h"
#include <cstddef>
#include <cstdint>

namespace Control::Linux
{
	class UdpSender
	{
	public:
		UdpSender();

		~UdpSender();

		UdpSender(const UdpSender&) = delete;

		UdpSender& operator=(const UdpSender&) = delete;

		bool Init(const Net::endpoint_t& endpoint);

		bool Write(const uint8_t* const frame, const size_t length);

	private:
		int fd;
	};
}
