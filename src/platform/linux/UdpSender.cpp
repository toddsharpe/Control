#include "platform/linux/UdpSender.h"
#include <arpa/inet.h>
#include <cerrno>
#include <cstdio>
#include <cstring>
#include <netinet/in.h>
#include <sys/socket.h>
#include <unistd.h>

namespace
{
	bool is_multicast(const Net::endpoint_t& endpoint)
	{
		return (endpoint.addr.addr >> 28) == 0xE;
	}

	bool option(const int fd, const int level, const int name, const void* const value, const socklen_t length, const char* const what)
	{
		if (setsockopt(fd, level, name, value, length) == 0)
			return true;
		fprintf(stderr, "%s: %s\n", what, strerror(errno));
		return false;
	}
}

Control::Linux::UdpSender::UdpSender() :
	fd(-1)
{
}

Control::Linux::UdpSender::~UdpSender()
{
	if (fd >= 0)
		close(fd);
}

bool Control::Linux::UdpSender::Init(const Net::endpoint_t& endpoint)
{
	if (fd >= 0)
		close(fd);
	fd = socket(AF_INET, SOCK_DGRAM | SOCK_NONBLOCK, 0);
	if (fd < 0)
	{
		perror("socket");
		return false;
	}

	if (is_multicast(endpoint))
	{
		const int on = 1;
		const int hops = 1;
		if (!option(fd, IPPROTO_IP, IP_MULTICAST_TTL, &hops, sizeof(hops), "IP_MULTICAST_TTL") ||
			!option(fd, IPPROTO_IP, IP_MULTICAST_LOOP, &on, sizeof(on), "IP_MULTICAST_LOOP"))
			return false;
	}

	sockaddr_in address = {};
	address.sin_family = AF_INET;
	address.sin_port = htons(endpoint.port);
	address.sin_addr.s_addr = htonl(endpoint.addr.addr);
	if (connect(fd, reinterpret_cast<const sockaddr*>(&address), sizeof(address)) != 0)
	{
		fprintf(stderr, "connect port %u: %s\n", endpoint.port, strerror(errno));
		return false;
	}
	return true;
}

bool Control::Linux::UdpSender::Write(const uint8_t* const frame, const size_t length)
{
	return fd >= 0 && send(fd, frame, length, 0) == static_cast<ssize_t>(length);
}
