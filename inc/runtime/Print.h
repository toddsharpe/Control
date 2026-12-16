#pragma once

#include <algorithm>
#include <cstdarg>
#include <cstddef>
#include <cstdint>
#include <cstdio>

namespace Control
{
	/**
	 * How many bytes of text the console holds between one cycle's frame and the next.
	 */
	inline constexpr size_t CONSOLE_SIZE = 4096;

	/**
	 * One more than the most bytes of one print the console takes; a longer print is whole on standard output and cut in the console.
	 */
	inline constexpr size_t PRINT_SIZE = 512;

	/**
	 * What a program has printed and its node's console block has not sent yet: a ring a print fills and the block drains, both in the program's one loop.
	 */
	struct Prints
	{
		/**
		 * Takes text into the ring, as much of it as there is room for, and counts the rest dropped.
		 *
		 * @param text The text.
		 * @param length The text's length in bytes.
		 */
		static void Push(const char* const text, const size_t length)
		{
			const size_t taken = std::min(length, CONSOLE_SIZE - static_cast<size_t>(written - sent));
			for (size_t i = 0; i < taken; i++)
				ring[(written + i) % CONSOLE_SIZE] = text[i];
			written += taken;
			Drop(length - taken);
		}

		/**
		 * Counts bytes of a print the ring was never given.
		 *
		 * @param length How many bytes.
		 */
		static void Drop(const size_t length)
		{
			dropped += static_cast<uint32_t>(length);
		}

		/**
		 * Gives the oldest text the ring holds, and lets go of it.
		 *
		 * @param[out] data Where the text goes.
		 * @param size The most bytes to give.
		 *
		 * @return How many bytes were given.
		 */
		static size_t Pop(uint8_t* const data, const size_t size)
		{
			const size_t given = std::min(size, static_cast<size_t>(written - sent));
			for (size_t i = 0; i < given; i++)
				data[i] = static_cast<uint8_t>(ring[(sent + i) % CONSOLE_SIZE]);
			sent += given;
			return given;
		}

		/**
		 * Counts every byte the ring has taken, which is the console file's length.
		 *
		 * @return The bytes.
		 */
		static uint64_t Written()
		{
			return written;
		}

		/**
		 * Counts every byte the ring has given, which is where in the console file the next byte it gives sits.
		 *
		 * @return The bytes.
		 */
		static uint64_t Sent()
		{
			return sent;
		}

		/**
		 * Counts the bytes printed that the ring never took, for want of room or past a print's most, which are in no file.
		 *
		 * @return The bytes.
		 */
		static uint32_t Dropped()
		{
			return dropped;
		}

	private:
		static inline char ring[CONSOLE_SIZE];
		static inline uint64_t written;
		static inline uint64_t sent;
		static inline uint32_t dropped;
	};

	/**
	 * Prints as printf does, to the program's standard output and to its console, from the program's loop alone.
	 *
	 * @param format What to print, as printf takes it, and its values after.
	 */
	[[gnu::format(printf, 1, 2)]] inline void Print(const char* const format, ...)
	{
		char text[PRINT_SIZE];
		va_list values;
		va_list again;
		va_start(values, format);
		va_copy(again, values);
		vprintf(format, values);
		const int length = vsnprintf(text, sizeof(text), format, again);
		va_end(again);
		va_end(values);
		if (length <= 0)
			return;

		const size_t size = std::min(static_cast<size_t>(length), sizeof(text) - 1);
		Prints::Push(text, size);
		Prints::Drop(static_cast<size_t>(length) - size);
	}
}
