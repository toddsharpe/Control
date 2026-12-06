#pragma once

#include "control/Frame.h"
#include "control/Platform.h"
#include "control/Time.h"
#include "control/Transport.h"
#include "control/Wire.h"
#include <cstddef>
#include <cstdint>
#include <cstring>

namespace Control
{
	/**
	 * A console frame's length whatever its text: Nighthawk's, a 36-byte header and one chunk of text zero-padded to its end.
	 */
	inline constexpr size_t CONSOLE_SIZE = 1423;

	/**
	 * The console frame's sequence number's offset, a u16 after the shared header's node and time, a reserved u16 after it.
	 */
	inline constexpr size_t CONSOLE_SEQUENCE_OFFSET = 16;

	/**
	 * The console frame's file name's offset, sixteen bytes holding console zero-padded.
	 */
	inline constexpr size_t CONSOLE_FILE_OFFSET = 20;

	/**
	 * The console frame's text's offset; the text runs to the frame's end, zero-padded.
	 */
	inline constexpr size_t CONSOLE_TEXT_OFFSET = 36;

	/**
	 * The most text one console frame carries.
	 */
	inline constexpr size_t CONSOLE_TEXT = CONSOLE_SIZE - CONSOLE_TEXT_OFFSET;

	/**
	 * Packs a console frame: the type, the sender, the time, the sequence number, the file name and as much of the text as fits.
	 *
	 * @param[out] frame The frame.
	 * @param node The sender's name.
	 * @param now The time the frame is stamped with.
	 * @param sequence The frame's place among the sender's console frames.
	 * @param text The text.
	 * @param length The text's length in bytes.
	 */
	inline void PackConsole(uint8_t (&frame)[CONSOLE_SIZE], const node_name_t& node, const nano_t now, const uint16_t sequence, const char* const text, const size_t length)
	{
		static constexpr char FILE[] = "console";
		memset(frame, 0, sizeof(frame));
		frame[0] = static_cast<uint8_t>(frame_type_e::Console);
		memcpy(&frame[NODE_OFFSET], node.data(), NODE_SIZE);
		Put(&frame[STAMP_OFFSET], now);
		Put(&frame[CONSOLE_SEQUENCE_OFFSET], sequence);
		memcpy(&frame[CONSOLE_FILE_OFFSET], FILE, sizeof(FILE) - 1);
		memcpy(&frame[CONSOLE_TEXT_OFFSET], text, length < CONSOLE_TEXT ? length : CONSOLE_TEXT);
	}

	/**
	 * Checks a frame is a console frame: its length and its type.
	 *
	 * @param frame The frame.
	 * @param length The frame's length in bytes.
	 *
	 * @return true when the frame is a console frame.
	 */
	inline bool IsConsole(const uint8_t* const frame, const size_t length)
	{
		return length == CONSOLE_SIZE && frame[0] == static_cast<uint8_t>(frame_type_e::Console);
	}

	/**
	 * Sends what the platform's console took since the last send as one console frame, and nothing when it took nothing.
	 *
	 * @tparam T_console The node's generated Console, with SERVICE and NODE_NAME.
	 * @tparam T_transport The link's type.
	 * @param transport The link the frame goes out on.
	 * @param now The time the frame is stamped with.
	 */
	template <class T_console, Transport T_transport>
	inline void SendConsole(T_transport& transport, const nano_t now)
	{
		static uint16_t sequence = 0;
		char text[CONSOLE_TEXT];
		const size_t length = Platform::ReadConsole(text, sizeof(text));
		if (length == 0)
			return;

		uint8_t frame[CONSOLE_SIZE];
		PackConsole(frame, T_console::NODE_NAME, now, sequence++, text, length);
		transport.Send(T_console::SERVICE, frame, sizeof(frame));
	}

	/**
	 * Writes a console frame's text to this node's console, each line after its sender's name, as the ground shows a board's printf.
	 *
	 * @param frame The frame.
	 */
	inline void ShowConsole(const uint8_t* const frame)
	{
		char name[NODE_SIZE + 2] = {};
		memcpy(name, &frame[NODE_OFFSET], NODE_SIZE);
		const size_t prefix = strlen(name);
		name[prefix] = ':';

		const char* const text = reinterpret_cast<const char*>(&frame[CONSOLE_TEXT_OFFSET]);
		size_t length = 0;
		while (length < CONSOLE_TEXT && text[length] != 0)
			length++;

		size_t start = 0;
		while (start < length)
		{
			size_t end = start;
			while (end < length && text[end] != '\n')
				end++;
			Platform::Write(name, prefix + 1);
			Platform::Write(" ", 1);
			Platform::Write(&text[start], end - start);
			Platform::Write("\n", 1);
			start = end + 1;
		}
	}
}
