#include "platform/linux/Udp.h"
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
	in_addr to_in_addr(const std::array<uint8_t, 4>& address)
	{
		in_addr in;
		memcpy(&in.s_addr, address.data(), sizeof(in.s_addr));
		return in;
	}

	sockaddr_in endpoint(const Control::service_t& service)
	{
		sockaddr_in address = {};
		address.sin_family = AF_INET;
		address.sin_port = htons(service.port);
		address.sin_addr = to_in_addr(service.address);
		return address;
	}

	/**
	 * Reads the interface multicast goes out on and joins on: CONTROL_MULTICAST_IF, else the loopback.
	 */
	in_addr multicast_interface()
	{
		in_addr in;
		const char* const named = getenv("CONTROL_MULTICAST_IF");
		if (named == nullptr || *named == '\0' || inet_pton(AF_INET, named, &in) != 1)
			inet_pton(AF_INET, "127.0.0.1", &in);
		return in;
	}

	/**
	 * Reads how far multicast travels: CONTROL_MULTICAST_TTL, else 0, which keeps it on the host.
	 */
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

Control::Udp::Udp(const std::span<const service_t> services, const std::span<const size_t> sends, const std::span<const size_t> listens) :
	services(services),
	sends(sends),
	listens(listens),
	send_fds(),
	listen_fds(),
	next()
{
	send_fds.fill(-1);
	listen_fds.fill(-1);
}

Control::Udp::~Udp()
{
	for (const int fd : send_fds)
	{
		if (fd >= 0)
			close(fd);
	}
	for (const int fd : listen_fds)
	{
		if (fd >= 0)
			close(fd);
	}
}

bool Control::Udp::Open()
{
	/*
	 * Step 1: Open a nonblocking socket per service the node sends on, a multicast one's frames leaving by the chosen interface and going no further than its TTL, and a shared-memory one none, which another link takes.
	 */
	const in_addr interface = multicast_interface();
	const int ttl = multicast_ttl();
	const int on = 1;
	if (sends.size() > MAX_SENDS)
	{
		fprintf(stderr, "a node sends on at most %zu services, not %zu\n", MAX_SENDS, sends.size());
		return false;
	}
	for (size_t i = 0; i < sends.size(); i++)
	{
		const service_t& service = services[sends[i]];
		if (service.shared)
			continue;
		const int fd = socket(AF_INET, SOCK_DGRAM | SOCK_NONBLOCK, 0);
		send_fds[i] = fd;
		if (fd < 0)
		{
			perror("socket");
			return false;
		}
		if (service.IsMulticast() &&
			(!option(fd, IPPROTO_IP, IP_MULTICAST_IF, &interface, sizeof(interface), "IP_MULTICAST_IF") ||
			!option(fd, IPPROTO_IP, IP_MULTICAST_TTL, &ttl, sizeof(ttl), "IP_MULTICAST_TTL") ||
			!option(fd, IPPROTO_IP, IP_MULTICAST_LOOP, &on, sizeof(on), "IP_MULTICAST_LOOP")))
			return false;
	}

	/*
	 * Step 2: Listen on each service on a nonblocking socket holding LISTEN_FRAMES of its longest frame, asking for half as Linux doubles what it is asked for, and holding no less than its least, 2304 bytes, which takes a third frame shorter than about 600 bytes: a multicast one by joining its group on its port, which other nodes share, a unicast one by binding its address, and a shared-memory one not at all, which another link takes.
	 */
	if (listens.size() > MAX_LISTENS)
	{
		fprintf(stderr, "a node listens on at most %zu services, not %zu\n", MAX_LISTENS, listens.size());
		return false;
	}
	for (size_t i = 0; i < listens.size(); i++)
	{
		const service_t& service = services[listens[i]];
		if (service.shared)
			continue;
		const int fd = socket(AF_INET, SOCK_DGRAM | SOCK_NONBLOCK, 0);
		listen_fds[i] = fd;
		const int held = static_cast<int>(LISTEN_FRAMES * service.longest / 2);
		if (fd < 0 || !option(fd, SOL_SOCKET, SO_REUSEADDR, &on, sizeof(on), "SO_REUSEADDR") ||
			!option(fd, SOL_SOCKET, SO_RCVBUF, &held, sizeof(held), "SO_RCVBUF"))
			return false;

		sockaddr_in address = endpoint(service);
		if (service.IsMulticast())
			address.sin_addr.s_addr = htonl(INADDR_ANY);
		if (bind(fd, reinterpret_cast<const sockaddr*>(&address), sizeof(address)) != 0)
		{
			fprintf(stderr, "bind %s on port %u: %s\n", service.name, service.port, strerror(errno));
			return false;
		}

		if (service.IsMulticast())
		{
			ip_mreq membership = {};
			membership.imr_multiaddr = to_in_addr(service.address);
			membership.imr_interface = interface;
			const int off = 0;
			if (!option(fd, IPPROTO_IP, IP_ADD_MEMBERSHIP, &membership, sizeof(membership), service.name) ||
				!option(fd, IPPROTO_IP, IP_MULTICAST_ALL, &off, sizeof(off), "IP_MULTICAST_ALL"))
				return false;
		}
	}

	return true;
}

bool Control::Udp::Send(const size_t service, const uint8_t* const frame, const size_t length)
{
	for (size_t i = 0; i < sends.size(); i++)
	{
		if (sends[i] != service || send_fds[i] < 0)
			continue;
		const sockaddr_in address = endpoint(services[service]);
		return sendto(send_fds[i], frame, length, 0, reinterpret_cast<const sockaddr*>(&address), sizeof(address)) == static_cast<ssize_t>(length);
	}
	return false;
}

size_t Control::Udp::Receive(uint8_t* const buffer, const size_t length, size_t& service)
{
	for (size_t tried = 0; tried < listens.size(); tried++)
	{
		const size_t i = (next + tried) % listens.size();
		if (listen_fds[i] < 0)
			continue;
		const ssize_t received = recv(listen_fds[i], buffer, length, 0);
		if (received > 0)
		{
			next = (i + 1) % listens.size();
			service = listens[i];
			return static_cast<size_t>(received);
		}
	}
	return 0;
}
