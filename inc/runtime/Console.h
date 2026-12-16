#pragma once

#include "runtime/Error.h"
#include "runtime/File.h"
#include "runtime/Frame.h"
#include "runtime/Net.h"
#include "runtime/Platform.h"
#include "runtime/Print.h"
#include "runtime/Time.h"
#include <cstddef>
#include <cstdint>

namespace Control
{
	/**
	 * The name of the file a node's prints are sent as.
	 */
	inline constexpr char CONSOLE_NAME[] = "console";

	/**
	 * Sends what a node's program prints as a file stream: each cycle the oldest text the console holds, in one frame.
	 */
	struct Console
	{
		struct Inputs
		{
			const nano_t& CycleTime;
		};

		struct Outputs
		{
			uint64_t& Written;
			uint32_t& Dropped;
		};

		struct Params
		{
			node_id_t Node;
			Net::endpoint_t Service;
			size_t Max;
		};

		template <Params param>
		static bool Init(const Inputs&, const Outputs&)
		{
			static constexpr Net::endpoint_t ENDPOINT = param.Service;
			RET_IF_NOT(udp<param>.Init(ENDPOINT), false);
			return true;
		}

		template <Params param>
		static void Run(const Inputs& in, const Outputs& out)
		{
			static_assert(param.Max > FILE_HEADER_SIZE && param.Max <= MAX_FRAME, "a console's frame holds its header and at least a byte of text");

			frame_t<param.Max> frame;
			const uint64_t offset = Prints::Sent();
			const size_t size = Prints::Pop(&frame.bytes[FILE_HEADER_SIZE], param.Max - FILE_HEADER_SIZE);
			out.Written = Prints::Written();
			out.Dropped = Prints::Dropped();
			if (size == 0)
				return;

			PackFile(frame.bytes, param.Node, CONSOLE_NAME, offset, Prints::Written(), in.CycleTime);
			udp<param>.Write(frame.bytes, FILE_HEADER_SIZE + size);
		}

	private:
		template <Params param>
		static inline Platform::UdpTx udp;
	};
}
