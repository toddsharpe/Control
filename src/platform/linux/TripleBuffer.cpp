#include "platform/linux/TripleBuffer.h"
#include <cstdio>
#include <fcntl.h>
#include <sys/file.h>
#include <sys/mman.h>
#include <unistd.h>

namespace
{
	constexpr uint32_t MAGIC = 0x33425254;
}

Control::Linux::TripleState* Control::Linux::MapTriple(const char* const name, const size_t size)
{
	char path[128];
	const int length = snprintf(path, sizeof(path), "/control.%s", name);
	if (length < 0 || static_cast<size_t>(length) >= sizeof(path))
		return nullptr;

	const int file = shm_open(path, O_CREAT | O_RDWR, 0600);
	if (file < 0)
		return nullptr;

	void* mapped = MAP_FAILED;
	if (flock(file, LOCK_EX) == 0)
	{
		if (ftruncate(file, static_cast<off_t>(size)) == 0)
			mapped = mmap(nullptr, size, PROT_READ | PROT_WRITE, MAP_SHARED, file, 0);
		if (mapped != MAP_FAILED)
		{
			TripleState* const state = static_cast<TripleState*>(mapped);
			if (state->magic != MAGIC)
			{
				state->middle.store(1);
				state->back = 0;
				state->front = 2;
				state->magic = MAGIC;
			}
		}
		flock(file, LOCK_UN);
	}
	close(file);
	return mapped == MAP_FAILED ? nullptr : static_cast<TripleState*>(mapped);
}
