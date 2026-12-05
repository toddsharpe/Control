#include "platform/Linux/Udp.h"
#include <arpa/inet.h>
#include <cerrno>
#include <cstdio>
#include <cstring>
#include <netinet/in.h>
#include <sys/socket.h>
#include <unistd.h>

namespace
{
	sockaddr_in loopback(const uint16_t port)
	{
		sockaddr_in address = {};
		address.sin_family = AF_INET;
		address.sin_port = htons(port);
		address.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
		return address;
	}
}

control::Udp::Udp(const size_t self, const uint16_t base) :
	self(self),
	base(base),
	socket_fd(-1)
{
}

control::Udp::~Udp()
{
	if (socket_fd >= 0)
		close(socket_fd);
}

bool control::Udp::Open()
{
	socket_fd = socket(AF_INET, SOCK_DGRAM, 0);
	if (socket_fd < 0)
	{
		perror("socket");
		return false;
	}

	const sockaddr_in address = loopback(static_cast<uint16_t>(base + self));
	if (bind(socket_fd, reinterpret_cast<const sockaddr*>(&address), sizeof(address)) != 0)
	{
		fprintf(stderr, "bind 127.0.0.1:%u: %s\n", base + static_cast<unsigned>(self), strerror(errno));
		return false;
	}

	return true;
}

bool control::Udp::Send(const size_t node, const uint8_t* const frame, const size_t length)
{
	const sockaddr_in address = loopback(static_cast<uint16_t>(base + node));
	return sendto(socket_fd, frame, length, 0, reinterpret_cast<const sockaddr*>(&address), sizeof(address)) == static_cast<ssize_t>(length);
}

size_t control::Udp::Receive(uint8_t* const buffer, const size_t length)
{
	const ssize_t received = recv(socket_fd, buffer, length, MSG_DONTWAIT);
	return received > 0 ? static_cast<size_t>(received) : 0;
}
