#include "Asserts.h"
#include "runtime/Frame.h"
#include "runtime/Split.h"
#include "platform/linux/Shared.h"
#include <cstdio>
#include <cstring>
#include <sys/mman.h>
#include <unistd.h>

namespace
{
	/**
	 * A link standing for sockets, which counts what it is given and has nothing to take.
	 */
	struct sockets_t
	{
		size_t sent = 0;

		bool Send(const size_t, const uint8_t* const, const size_t)
		{
			sent++;
			return true;
		}

		size_t Receive(uint8_t* const, const size_t, size_t&)
		{
			return 0;
		}
	};
}

void SharedTests()
{
	/*
	 * Step 1: Name the shared service for this process, so two runs at once never share its object, which the test removes after.
	 */
	char name[32];
	snprintf(name, sizeof(name), "test%d", static_cast<int>(getpid()));
	const Control::service_t services[] = { { "sockets", { 239, 255, 1, 1 }, 40000, false, 0 }, { name, {}, 0, true, 0 } };
	const size_t writes[] = { 0 };
	const size_t reads[] = { 0, 1 };

	{
		/*
		 * Step 2: Map the object from a reader and a writer, as the two processes on a machine's two cores would, and take nothing before the first frame.
		 */
		Control::Linux::Shared reader(services, reads);
		Control::Linux::Shared writer(services, writes);
		Assert(reader.Open() && writer.Open());
		uint8_t buffer[Control::MAX_FRAME];
		size_t service = 0;
		AssertEqual(reader.Receive(buffer, sizeof(buffer), service), 0u);

		/*
		 * Step 3: Take only the newest frame, once, on the service it went on, and send nothing on a service with an address.
		 */
		const uint8_t first[] = { 1, 2, 3 };
		const uint8_t second[] = { 4, 5, 6, 7 };
		Assert(writer.Send(1, first, sizeof(first)));
		Assert(writer.Send(1, second, sizeof(second)));
		Assert(!writer.Send(0, first, sizeof(first)));
		AssertEqual(reader.Receive(buffer, sizeof(buffer), service), sizeof(second));
		AssertEqual(service, 1u);
		Assert(memcmp(buffer, second, sizeof(second)) == 0);
		AssertEqual(reader.Receive(buffer, sizeof(buffer), service), 0u);

		/*
		 * Step 4: Send each frame through the link its service says, shared memory or sockets.
		 */
		sockets_t sockets;
		Control::Split link(services, sockets, writer);
		Assert(link.Send(0, first, sizeof(first)));
		Assert(link.Send(1, first, sizeof(first)));
		AssertEqual(sockets.sent, 1u);
		AssertEqual(reader.Receive(buffer, sizeof(buffer), service), sizeof(first));
	}

	char path[48];
	snprintf(path, sizeof(path), "/control.%s", name);
	shm_unlink(path);
}
