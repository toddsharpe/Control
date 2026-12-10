#include "platform/linux/Shared.h"
#include <atomic>
#include <cerrno>
#include <cstdio>
#include <cstring>
#include <fcntl.h>
#include <new>
#include <sys/file.h>
#include <sys/mman.h>
#include <sys/stat.h>
#include <unistd.h>

namespace
{
	/**
	 * The mark a service's object holds once this link has started it, "CSM1".
	 */
	constexpr uint32_t MAGIC = 0x43534d31;

	static_assert(std::atomic<uint8_t>::is_always_lock_free, "a triple buffer two processes share trades through an atomic that takes no lock");
}

Control::Linux::Shared::Shared(const std::span<const service_t> services, const std::span<const size_t> listens) :
	services(services),
	listens(listens),
	regions(),
	next()
{
}

Control::Linux::Shared::~Shared()
{
	for (region_t* const region : regions)
	{
		if (region != nullptr)
			munmap(region, sizeof(region_t));
	}
}

bool Control::Linux::Shared::Open()
{
	/*
	 * Step 1: Map each shared service the node listens on, and drop the frame its object may hold from before, a previous run's, so the first taken is one its writer sends now.
	 */
	for (const size_t service : listens)
	{
		if (service < services.size() && service < MAX_SERVICES && services[service].shared && regions[service] == nullptr)
		{
			regions[service] = Map(service);
			if (regions[service] == nullptr)
				return false;
			regions[service]->buffer.Take();
		}
	}
	return true;
}

bool Control::Linux::Shared::Send(const size_t service, const uint8_t* const frame, const size_t length)
{
	if (service >= services.size() || service >= MAX_SERVICES || !services[service].shared || length > MAX_FRAME)
		return false;
	if (regions[service] == nullptr)
		regions[service] = Map(service);
	if (regions[service] == nullptr)
		return false;

	/*
	 * Step 1: Fill the back slot and publish it whole, so the reader takes this frame or the one before, never part of either.
	 */
	slot_t& slot = regions[service]->buffer.Back();
	slot.length = static_cast<uint32_t>(length);
	memcpy(slot.bytes, frame, length);
	regions[service]->buffer.Publish();
	return true;
}

size_t Control::Linux::Shared::Receive(uint8_t* const buffer, const size_t length, size_t& service)
{
	for (size_t tried = 0; tried < listens.size(); tried++)
	{
		const size_t i = (next + tried) % listens.size();
		region_t* const region = listens[i] < MAX_SERVICES ? regions[listens[i]] : nullptr;
		if (region == nullptr || !region->buffer.Take())
			continue;

		next = (i + 1) % listens.size();
		const slot_t& slot = region->buffer.Front();
		if (slot.length > length)
			return 0;
		memcpy(buffer, slot.bytes, slot.length);
		service = listens[i];
		return slot.length;
	}
	return 0;
}

Control::Linux::Shared::region_t* Control::Linux::Shared::Map(const size_t service)
{
	/*
	 * Step 1: Open the service's object, making it when no node has, and hold its lock so only one node starts it.
	 */
	char name[80];
	snprintf(name, sizeof(name), "/control.%s", services[service].name);
	const int fd = shm_open(name, O_CREAT | O_RDWR, 0600);
	if (fd < 0)
	{
		fprintf(stderr, "shm_open %s: %s\n", name, strerror(errno));
		return nullptr;
	}
	flock(fd, LOCK_EX);

	/*
	 * Step 2: Size it for the triple buffer when it is new or another size, and map it.
	 */
	struct stat status = {};
	fstat(fd, &status);
	const bool fresh = status.st_size != static_cast<off_t>(sizeof(region_t));
	if (fresh && ftruncate(fd, sizeof(region_t)) != 0)
	{
		fprintf(stderr, "ftruncate %s: %s\n", name, strerror(errno));
		close(fd);
		return nullptr;
	}
	void* const at = mmap(nullptr, sizeof(region_t), PROT_READ | PROT_WRITE, MAP_SHARED, fd, 0);
	if (at == MAP_FAILED)
	{
		fprintf(stderr, "mmap %s: %s\n", name, strerror(errno));
		close(fd);
		return nullptr;
	}

	/*
	 * Step 3: Start the triple buffer in it unless a node already has, then let the other node in.
	 */
	region_t* const region = static_cast<region_t*>(at);
	if (fresh || region->magic != MAGIC)
	{
		new (region) region_t();
		region->magic = MAGIC;
	}
	flock(fd, LOCK_UN);
	close(fd);
	return region;
}
