#include "boards/Sim.h"
#include "platform/linux/boards/falcon/SimLink.h"
#include <arpa/inet.h>
#include <cerrno>
#include <cstdio>
#include <cstring>
#include <netinet/in.h>
#include <sys/socket.h>
#include <unistd.h>

namespace
{
	using namespace falcon::SimBoard;

	constexpr int BOARDS = ENGINES + FINS + STAGES + 1 + 1 + STAGES + 1;

	/**
	 * How many frames of each board the socket holds, so a read that comes cycles late still finds the newest.
	 */
	constexpr int WAITING = 16;

	/**
	 * What the kernel charges the socket for one board's frame, in bytes; it grants a socket twice the room asked for.
	 */
	constexpr int CHARGED = 1024;

	constexpr const char* ENGINE[ENGINES] = { "m1", "m2", "m3", "m4", "m5", "m6", "m7", "m8", "m9", "mvac" };

	constexpr const char* FIN[FINS] = { "fin1", "fin2" };

	constexpr const char* GNC[STAGES] = { "s1_gnc", "s2_gnc" };

	constexpr const char* AFTS[STAGES] = { "s1_afts", "s2_afts" };

	int fd = -1;

	Inputs driven = {};

	const Outputs none = {};

	sockaddr_in addresses[BOARDS] = {};

	bool known[BOARDS] = {};

	template <typename T_visit>
	void Each(Inputs& in, const Outputs& out, T_visit&& visit)
	{
		int board = 0;
		for (int i = 0; i < ENGINES; i++)
			visit(board++, ENGINE[i], in.engine[i], out.engine[i]);
		for (int i = 0; i < FINS; i++)
			visit(board++, FIN[i], in.fin[i], out.fin[i]);
		for (int i = 0; i < STAGES; i++)
			visit(board++, GNC[i], in.gnc[i], out.gnc[i]);
		visit(board++, "s1_mech", in.boost_mech, out.boost_mech);
		visit(board++, "s2_mech", in.upper_mech, out.upper_mech);
		for (int i = 0; i < STAGES; i++)
			visit(board++, AFTS[i], in.afts[i], out.afts[i]);
		visit(board++, "pad1", in.pad, out.pad);
	}

	bool Open()
	{
		if (fd >= 0)
			return true;

		fd = socket(AF_INET, SOCK_DGRAM | SOCK_NONBLOCK, 0);
		if (fd < 0)
		{
			perror("socket");
			return false;
		}

		const int held = BOARDS * WAITING * CHARGED / 2;
		setsockopt(fd, SOL_SOCKET, SO_RCVBUF, &held, sizeof(held));

		sockaddr_in local = {};
		local.sin_family = AF_INET;
		local.sin_port = htons(Control::Linux::SimLink::PORT);
		local.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
		if (bind(fd, reinterpret_cast<const sockaddr*>(&local), sizeof(local)) != 0)
		{
			fprintf(stderr, "bind port %u: %s\n", Control::Linux::SimLink::PORT, strerror(errno));
			close(fd);
			fd = -1;
		}
		return fd >= 0;
	}
}

bool falcon::SimBoard::Init()
{
	return Open();
}

bool falcon::SimBoard::Read(Inputs& in)
{
	if (!Open())
		return false;

	using Control::Linux::SimLink::NAME;
	uint8_t frame[Control::Linux::SimLink::MAX];
	while (true)
	{
		sockaddr_in from = {};
		socklen_t size = sizeof(from);
		const ssize_t length = recvfrom(fd, frame, sizeof(frame), 0, reinterpret_cast<sockaddr*>(&from), &size);
		if (length < 0)
			break;

		Each(driven, none, [&](const int board, const char* const name, auto& drive, const auto&)
		{
			if (length != static_cast<ssize_t>(NAME + sizeof(drive)) || strncmp(reinterpret_cast<const char*>(frame), name, NAME) != 0)
				return;

			memcpy(&drive, &frame[NAME], sizeof(drive));
			addresses[board] = from;
			known[board] = true;
		});
	}

	in = driven;
	return true;
}

bool falcon::SimBoard::Write(const Outputs& out)
{
	if (!Open())
		return false;

	Each(driven, out, [&](const int board, const char*, auto&, const auto& sense)
	{
		if (known[board])
			sendto(fd, &sense, sizeof(sense), 0, reinterpret_cast<const sockaddr*>(&addresses[board]), sizeof(addresses[board]));
	});
	return true;
}
