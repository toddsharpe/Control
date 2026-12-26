#pragma once

#include "platform/linux/TripleBuffer.h"
#include "platform/linux/UdpReceiver.h"
#include "platform/linux/UdpSender.h"

namespace Platform
{
	using UdpRx = UdpReceiver;

	using UdpTx = UdpSender;
}
