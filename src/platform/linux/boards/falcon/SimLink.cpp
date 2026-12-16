#include "platform/linux/boards/falcon/SimLink.h"
#include "platform/linux/Node.h"
#include <arpa/inet.h>
#include <cerrno>
#include <cstring>
#include <netinet/in.h>
#include <sys/socket.h>
#include <unistd.h>

namespace
{
	constexpr int DRAIN = 64;

	int Socket()
	{
		static int fd = -1;
		if (fd >= 0)
			return fd;

		fd = socket(AF_INET, SOCK_DGRAM | SOCK_NONBLOCK, 0);
		if (fd < 0)
			return -1;

		sockaddr_in sim = {};
		sim.sin_family = AF_INET;
		sim.sin_port = htons(Control::Linux::SimLink::PORT);
		sim.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
		if (connect(fd, reinterpret_cast<const sockaddr*>(&sim), sizeof(sim)) != 0)
		{
			close(fd);
			fd = -1;
		}
		return fd;
	}
}

bool Control::Linux::SimLink::Send(const void* const data, const size_t size)
{
	const int fd = Socket();
	if (fd < 0 || size > MAX - NAME)
		return false;

	uint8_t frame[MAX] = {};
	const char* const node = NodeName();
	memcpy(frame, node, strnlen(node, NAME));
	memcpy(&frame[NAME], data, size);
	return send(fd, frame, NAME + size, 0) == static_cast<ssize_t>(NAME + size);
}

bool Control::Linux::SimLink::Receive(void* const data, const size_t size)
{
	const int fd = Socket();
	if (fd < 0)
		return false;

	bool received = false;
	uint8_t frame[MAX];
	for (int i = 0; i < DRAIN; i++)
	{
		const ssize_t length = recv(fd, frame, sizeof(frame), 0);
		if (length < 0 && (errno == EAGAIN || errno == EWOULDBLOCK))
			break;
		if (length != static_cast<ssize_t>(size))
			continue;

		memcpy(data, frame, size);
		received = true;
	}
	return received;
}
