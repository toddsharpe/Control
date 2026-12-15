#include "platform/linux/UdpReceiver.h"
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
	/**
	 * What the kernel charges a socket for a frame from the loopback beyond twice its length, in bytes: it counts the buffer a frame arrives in, not the frame, and a network interface's buffers are larger.
	 */
	constexpr size_t CHARGED = 1024;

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

	bool option(const int fd, const int level, const int name, const void* const value, const socklen_t length, const char* const what)
	{
		if (setsockopt(fd, level, name, value, length) == 0)
			return true;
		fprintf(stderr, "%s: %s\n", what, strerror(errno));
		return false;
	}
}

Control::Linux::UdpReceiver::UdpReceiver() :
	fd(-1)
{
}

Control::Linux::UdpReceiver::~UdpReceiver()
{
	if (fd >= 0)
		close(fd);
}

bool Control::Linux::UdpReceiver::Init(const Net::endpoint_t& endpoint, const size_t frames, const size_t size)
{
	if (fd >= 0)
		close(fd);
	fd = socket(AF_INET, SOCK_DGRAM | SOCK_NONBLOCK, 0);
	if (fd < 0)
	{
		perror("socket");
		return false;
	}

	const int on = 1;
	const int held = static_cast<int>(frames * (2 * size + CHARGED) / 2);
	if (!option(fd, SOL_SOCKET, SO_REUSEADDR, &on, sizeof(on), "SO_REUSEADDR") ||
		!option(fd, SOL_SOCKET, SO_RCVBUF, &held, sizeof(held), "SO_RCVBUF"))
		return false;

	int given = 0;
	socklen_t length = sizeof(given);
	if (getsockopt(fd, SOL_SOCKET, SO_RCVBUF, &given, &length) == 0 && given / 2 < held)
		fprintf(stderr, "SO_RCVBUF: port %u is given %d of the %d bytes its frames take, so a cycle full of them loses some; raise net.core.rmem_max\n", endpoint.port, given / 2, held);

	const bool multicast = is_multicast(endpoint);
	sockaddr_in address = {};
	address.sin_family = AF_INET;
	address.sin_port = htons(endpoint.port);
	address.sin_addr.s_addr = multicast ? htonl(INADDR_ANY) : htonl(endpoint.addr.addr);
	if (bind(fd, reinterpret_cast<const sockaddr*>(&address), sizeof(address)) != 0)
	{
		fprintf(stderr, "bind port %u: %s\n", endpoint.port, strerror(errno));
		return false;
	}

	if (multicast)
	{
		ip_mreq membership = {};
		membership.imr_multiaddr.s_addr = htonl(endpoint.addr.addr);
		const int off = 0;
		if (!multicast_interface(membership.imr_interface) ||
			!option(fd, IPPROTO_IP, IP_ADD_MEMBERSHIP, &membership, sizeof(membership), "IP_ADD_MEMBERSHIP") ||
			!option(fd, IPPROTO_IP, IP_MULTICAST_ALL, &off, sizeof(off), "IP_MULTICAST_ALL"))
			return false;
	}
	return true;
}

size_t Control::Linux::UdpReceiver::Read(uint8_t* const buffer, const size_t length)
{
	if (fd < 0)
		return 0;
	const ssize_t received = recv(fd, buffer, length, 0);
	return received > 0 ? static_cast<size_t>(received) : 0;
}
