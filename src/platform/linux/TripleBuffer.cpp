#include "platform/linux/TripleBuffer.h"
#include <cstdio>
#include <fcntl.h>
#include <sys/file.h>
#include <sys/mman.h>
#include <unistd.h>

namespace
{
	constexpr uint32_t MAGIC = 0x33425254;

	/**
	 * How many looks, a millisecond apart, a state gets before it is set up again; a running writer or reader holds a slot twice only between the two steps of a trade.
	 */
	constexpr int LOOKS = 3;

	/**
	 * Says whether each of a mapped state's three slots is held by one side.
	 *
	 * @param state The mapped state.
	 * @return False when a slot is held twice, as two writers or two readers at once leave it.
	 */
	bool Whole(const Control::Linux::TripleState& state)
	{
		const uint8_t middle = state.middle.load() & Control::Linux::TripleState::SLOT;
		return state.back < 3 && state.front < 3 && (1u << middle | 1u << state.back | 1u << state.front) == 0x7;
	}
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
			int looks = state->magic == MAGIC && state->size == size ? LOOKS : 0;
			while (looks > 0 && !Whole(*state) && --looks > 0)
				usleep(1000);
			if (looks == 0)
			{
				state->middle.store(1);
				state->back = 0;
				state->front = 2;
				state->size = static_cast<uint32_t>(size);
				state->magic = MAGIC;
			}
		}
		flock(file, LOCK_UN);
	}
	close(file);
	return mapped == MAP_FAILED ? nullptr : static_cast<TripleState*>(mapped);
}
