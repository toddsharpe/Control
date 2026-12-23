#pragma once

#include "ctrl_rt/Block.h"
#include "ctrl_rt/Error.h"
#include "ctrl_rt/Frame.h"
#include "ctrl_rt/Net.h"
#include "ctrl_rt/Time.h"
#include "ctrl_rt/Transport.h"
#include <cstddef>
#include <cstdint>

namespace Control
{
	/**
	 * A share, one packet a period from one node to one other, whichever link carries it: Tx packs the header and the sender's fields into a frame and writes it to the link, and Rx reads the frames that reach it, takes each that is the share's and keeps the newest.
	 *
	 * @tparam M The share as ctrlgen renders it: its constants, the fields its sender reads as Sent and its receiver writes as Taken, Pack and Unpack, which move them into and out of a frame's payload, and how many frames a receiver reads each cycle and the longest of them, as RX_FRAMES and RX_SIZE.
	 * @tparam S What names the link's end: an address and port for a socket, a name for shared memory.
	 * @tparam Transport What carries the frames, Socket or Memory.
	 */
	template <typename M, typename S, template <typename, auto> typename Transport>
	struct Link
	{
		struct Tx
		{
			using Inputs = typename M::Sent;

			struct Outputs
			{
			};

			struct Params
			{
				node_id_t Sender;
				S Service;
			};

			template <Params param>
			static bool Init(const Inputs&, const Outputs&)
			{
				RET_IF_NOT((Transport<M, param.Service>::OpenTx()), false);
				return true;
			}

			template <Params param>
			static void Run(const Inputs& in, const Outputs&)
			{
				if (in.cycle_time % M::PERIOD != M::PHASE)
					return;
				if (!Gate<M>(in))
					return;

				static constexpr frame_spec_t SPEC = { param.Sender, M::HASH, M::SCHEMA, M::FRAGMENTS, M::SIZE };
				frame_t<M::SIZE> frame;
				WriteHeader(frame.bytes, SPEC, in.cycle_time, in.cycle_time / M::PERIOD);
				M::Pack(&frame.bytes[HEADER_SIZE], in);
				Transport<M, param.Service>::Write(frame.bytes, sizeof(frame.bytes));
			}
		};

		struct Rx
		{
			struct Inputs
			{
				const nano_t& cycle_time;
			};

			using Outputs = typename M::Taken;

			struct Params
			{
				node_id_t Sender;
				S Service;
			};

			template <Params param>
			static bool Init(const Inputs&, const Outputs&)
			{
				RET_IF_NOT((Transport<M, param.Service>::OpenRx()), false);
				return true;
			}

			template <Params param>
			static void Run(const Inputs& in, const Outputs& out)
			{
				static constexpr frame_spec_t SPEC = { param.Sender, M::HASH, M::SCHEMA, M::FRAGMENTS, M::SIZE };
				frame_t<M::RX_SIZE> frame;
				bool taken = false;
				for (size_t i = 0; i < M::RX_FRAMES; i++)
				{
					const size_t length = Transport<M, param.Service>::Read(frame.bytes, sizeof(frame.bytes));
					if (length == 0)
						break;
					if (!Matches(frame.bytes, length, SPEC))
					{
						out.rx_rejected++;
						continue;
					}

					M::Unpack(&frame.bytes[HEADER_SIZE], out);
					out.rx_stamp = reinterpret_cast<const devices_header_t*>(frame.bytes)->timestamp;
					taken = true;
				}

				if (taken)
				{
					out.rx_count++;
					out.rx_time = in.cycle_time;
					out.rx_connected = true;
				}
				if (in.cycle_time - out.rx_time >= M::PERIOD)
					out.rx_connected = false;
			}
		};
	};

	/**
	 * A share that goes by socket, on the address and port of its service.
	 */
	template <typename M>
	using Share = Link<M, Net::endpoint_t, Socket>;

	/**
	 * A share that goes through shared memory, a triple buffer both ends open by its service's name.
	 */
	template <typename M>
	using Shared = Link<M, const char*, Memory>;
}
