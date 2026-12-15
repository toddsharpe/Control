#include "platform/linux/UdpSender.h"
#include <arpa/inet.h>
#include <cerrno>
#include <cstdio>
#include <cstdlib>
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

	bool multicast_interface(in_addr& in)
	{
		const char* named = getenv("CONTROL_MULTICAST_IF");
		if (named == nullptr || *named == '\0')
			named = "127.0.0.1";
		if (inet_pton(AF_INET, named, &in) == 1)
			return true;
		fprintf(stderr, "CONTROL_MULTICAST_IF: '%s' is not an interface's IPv4 address\n", named);
		return false;
	}

	int multicast_ttl()
	{
		const char* const named = getenv("CONTROL_MULTICAST_TTL");
		return named == nullptr || *named == '\0' ? 0 : atoi(named);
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
		in_addr interface;
		const int ttl = multicast_ttl();
		const int on = 1;
		if (!multicast_interface(interface) ||
			!option(fd, IPPROTO_IP, IP_MULTICAST_IF, &interface, sizeof(interface), "IP_MULTICAST_IF") ||
			!option(fd, IPPROTO_IP, IP_MULTICAST_TTL, &ttl, sizeof(ttl), "IP_MULTICAST_TTL") ||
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
