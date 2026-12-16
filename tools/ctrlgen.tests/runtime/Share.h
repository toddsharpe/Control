#pragma once

#include "runtime/Error.h"
#include "runtime/Frame.h"
#include "runtime/Net.h"
#include "runtime/Platform.h"
#include "runtime/Telemetry.h"
#include "runtime/Time.h"
#include <cstddef>
#include <cstdint>

namespace Control
{
	/**
	 * What a share's receiver keeps of the frames it takes: how many cycles took one, when it last took one, the sender's stamp in that frame, and whether one came within the last period.
	 */
	struct receipt_t
	{
		uint32_t& count;
		nano_t& time;
		nano_t& stamp;
		bool& connected;
	};

	/**
	 * A share that goes by socket: Tx sends it as a telemetry is sent, and Rx takes the frames that reach its service and keeps the newest.
	 *
	 * @tparam M The share as ctrlgen renders it: its constants, the fields its sender reads as Sent and its receiver writes as Taken, Pack and Unpack, which move them into and out of a frame's payload, and how many frames a receiver reads each cycle and the longest of them, as RX_FRAMES and RX_SIZE.
	 */
	template <typename M>
	struct Share
	{
		using Tx = Telemetry<M>;

		struct Rx
		{
			struct Inputs
			{
				const nano_t& CycleTime;
			};

			using Outputs = typename M::Taken;

			struct Params
			{
				node_id_t Sender;
				Net::endpoint_t Service;
			};

			template <Params param>
			static bool Init(const Inputs&, const Outputs&)
			{
				static constexpr Net::endpoint_t ENDPOINT = param.Service;
				RET_IF_NOT(udp<param>.Init(ENDPOINT, M::RX_FRAMES, M::RX_SIZE), false);
				return true;
			}

			template <Params param>
			static void Run(const Inputs& in, const Outputs& out)
			{
				static constexpr frame_spec_t SPEC = { param.Sender, M::HASH, M::SCHEMA, M::FRAGMENTS, M::SIZE };
				frame_t<MAX_FRAME> frame;
				bool taken = false;
				for (size_t i = 0; i < M::RX_FRAMES; i++)
				{
					const size_t length = udp<param>.Read(frame.bytes, sizeof(frame.bytes));
					if (length == 0)
						break;
					if (!Matches(frame.bytes, length, SPEC))
					{
						out.Rejected++;
						continue;
					}

					M::Unpack(&frame.bytes[HEADER_SIZE], out);
					out.Receipt.stamp = GetStamp(frame.bytes);
					taken = true;
				}

				if (taken)
				{
					out.Receipt.count++;
					out.Receipt.time = in.CycleTime;
					out.Receipt.connected = true;
				}
				if (in.CycleTime - out.Receipt.time >= M::PERIOD)
					out.Receipt.connected = false;
			}

		private:
			template <Params param>
			static inline Platform::UdpRx udp;
		};
	};

	/**
	 * A share that goes through shared memory: both ends open one triple buffer by the service's name, Tx packs the frame into it and publishes it, and Rx takes the newest one published.
	 *
	 * @tparam M The share as ctrlgen renders it: its constants, the fields its sender reads as Sent and its receiver writes as Taken, and Pack and Unpack, which move them into and out of a frame's payload.
	 */
	template <typename M>
	struct Shared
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
				const char* Service;
			};

			template <Params param>
			static bool Init(const Inputs&, const Outputs&)
			{
				RET_IF_NOT(link<param.Service>.Init(param.Service), false);
				return true;
			}

			template <Params param>
			static void Run(const Inputs& in, const Outputs&)
			{
				if (in.CycleTime % M::PERIOD != M::PHASE)
					return;
				if (!Open<M>(in))
					return;

				static constexpr frame_spec_t SPEC = { param.Sender, M::HASH, M::SCHEMA, M::FRAGMENTS, M::SIZE };
				uint8_t* const frame = link<param.Service>.Back().bytes;
				WriteHeader(frame, SPEC, in.CycleTime, in.CycleTime / M::PERIOD);
				M::Pack(&frame[HEADER_SIZE], in);
				link<param.Service>.Publish();
			}
		};

		struct Rx
		{
			struct Inputs
			{
				const nano_t& CycleTime;
			};

			using Outputs = typename M::Taken;

			struct Params
			{
				const char* Service;
			};

			template <Params param>
			static bool Init(const Inputs&, const Outputs&)
			{
				RET_IF_NOT(link<param.Service>.Init(param.Service), false);
				link<param.Service>.Take();
				return true;
			}

			template <Params param>
			static void Run(const Inputs& in, const Outputs& out)
			{
				if (link<param.Service>.Take())
				{
					const uint8_t* const frame = link<param.Service>.Front().bytes;
					M::Unpack(&frame[HEADER_SIZE], out);
					out.Receipt.stamp = GetStamp(frame);
					out.Receipt.count++;
					out.Receipt.time = in.CycleTime;
					out.Receipt.connected = true;
				}
				if (in.CycleTime - out.Receipt.time >= M::PERIOD)
					out.Receipt.connected = false;
			}
		};

	private:
		template <const char* service>
		static inline Platform::TripleBuffer<frame_t<M::SIZE>> link;
	};
}
