#pragma once

#include "ctrl_rt/Block.h"
#include "ctrl_rt/Error.h"
#include "ctrl_rt/Frame.h"
#include "ctrl_rt/Net.h"
#include "ctrl_rt/Platform.h"
#include "ctrl_rt/Time.h"
#include <cstddef>
#include <cstdint>

namespace Control
{
	template <typename M>
	inline bool Due(const typename M::Sent& in)
	{
		return in.cycle_time % M::PERIOD == M::PHASE && Gate<M>(in);
	}

	template <typename M>
	inline void Arrived(const nano_t now, const typename M::Taken& out, const bool taken)
	{
		if (taken)
		{
			out.rx_count++;
			out.rx_time = now;
			out.rx_connected = true;
		}
		if (now - out.rx_time >= M::PERIOD)
			out.rx_connected = false;
	}

	template <typename M>
	struct Share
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
				Net::endpoint_t Service;
			};

			template <Params param>
			static bool Init(const Inputs&, const Outputs&)
			{
				RET_IF_NOT(udp<param>.Init(param.Service), false);
				return true;
			}

			template <Params param>
			static void Run(const Inputs& in, const Outputs&)
			{
				if (!Due<M>(in))
					return;

				frame_t<M::SIZE> frame;
				WriteHeader(frame.bytes, SPEC<param>, in.cycle_time, in.cycle_time / M::PERIOD);
				M::Pack(&frame.bytes[HEADER_SIZE], in);
				udp<param>.Write(frame.bytes, M::SIZE);
			}

		private:
			template <Params param>
			static constexpr frame_spec_t SPEC = { param.Sender, M::HASH, M::SCHEMA, M::FRAGMENTS, M::SIZE };

			template <Params param>
			static inline Platform::UdpTx udp;
		};

		struct Rx
		{
			static constexpr size_t FRAMES = 2;

			struct Inputs
			{
				const nano_t& cycle_time;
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
				RET_IF_NOT(udp<param>.Init(param.Service, FRAMES, M::RX_SIZE), false);
				return true;
			}

			template <Params param>
			static void Run(const Inputs& in, const Outputs& out)
			{
				bool taken = false;
				for (size_t i = 0; i < FRAMES; i++)
				{
					frame_t<M::RX_SIZE> frame;
					const size_t length = udp<param>.Read(frame.bytes, M::RX_SIZE);
					if (length == 0)
						break;
					if (!Matches(frame.bytes, length, SPEC<param>))
					{
						out.rx_rejected++;
						continue;
					}

					M::Unpack(&frame.bytes[HEADER_SIZE], out);
					out.rx_stamp = Stamp(frame.bytes);
					taken = true;
				}
				Arrived<M>(in.cycle_time, out, taken);
			}

		private:
			template <Params param>
			static constexpr frame_spec_t SPEC = { param.Sender, M::HASH, M::SCHEMA, M::FRAGMENTS, M::SIZE };

			template <Params param>
			static inline Platform::UdpRx udp;
		};
	};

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
				RET_IF_NOT(buffer<param>.Init(param.Service), false);
				return true;
			}

			template <Params param>
			static void Run(const Inputs& in, const Outputs&)
			{
				if (!Due<M>(in))
					return;

				frame_t<M::SIZE>& frame = buffer<param>.Back();
				WriteHeader(frame.bytes, SPEC<param>, in.cycle_time, in.cycle_time / M::PERIOD);
				M::Pack(&frame.bytes[HEADER_SIZE], in);
				buffer<param>.Publish();
			}

		private:
			template <Params param>
			static constexpr frame_spec_t SPEC = { param.Sender, M::HASH, M::SCHEMA, M::FRAGMENTS, M::SIZE };

			template <Params param>
			static inline Platform::TripleBuffer<frame_t<M::SIZE>> buffer;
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
				const char* Service;
			};

			template <Params param>
			static bool Init(const Inputs&, const Outputs&)
			{
				RET_IF_NOT(buffer<param>.Init(param.Service), false);
				buffer<param>.Take();
				return true;
			}

			template <Params param>
			static void Run(const Inputs& in, const Outputs& out)
			{
				bool taken = false;
				if (buffer<param>.Take())
				{
					const frame_t<M::SIZE>& frame = buffer<param>.Front();
					if (Matches(frame.bytes, M::SIZE, SPEC<param>))
					{
						M::Unpack(&frame.bytes[HEADER_SIZE], out);
						out.rx_stamp = Stamp(frame.bytes);
						taken = true;
					}
					else
						out.rx_rejected++;
				}
				Arrived<M>(in.cycle_time, out, taken);
			}

		private:
			template <Params param>
			static constexpr frame_spec_t SPEC = { param.Sender, M::HASH, M::SCHEMA, M::FRAGMENTS, M::SIZE };

			template <Params param>
			static inline Platform::TripleBuffer<frame_t<M::SIZE>> buffer;
		};
	};
}
