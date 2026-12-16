#include "demo/nodes/pyro/blocks/BoardRead_block.h"
#include "demo/nodes/pyro/blocks/BoardWrite_block.h"
#include "demo/blocks/Cycle_block.h"
#include "demo/nodes/pyro/blocks/Latch_block.h"
#include "demo/blocks/Mux_block.h"
#include "demo/nodes/pyro/telem/pyro_log_telem.h"
#include "demo/nodes/pyro/telem/pyro_telemetry_telem.h"
#include "demo/pyro1/pyro1.h"
#include "demo/share/fc_to_pyro_share.h"
#include "demo/share/pyro_to_fc_share.h"
#include "runtime/Command.h"
#include "runtime/File.h"
#include "runtime/Multi.h"
#include "runtime/Platform.h"
#include "runtime/Print.h"
#include "runtime/Wire.h"
#include <algorithm>
#include <cstdio>
#include <cstring>
#include <initializer_list>
#include <limits>
#include <map>
#include <string>
#include <string_view>
#include <utility>
#include <vector>

namespace
{
	std::map<uint64_t, std::vector<Control::Platform::UdpRx*>> readers;
	bool refuse = false;
	int64_t now = 0;
	float volts = 0.0f;
	bool armed = false;
	bool fired = false;
	int failures = 0;

	uint64_t Key(const Net::endpoint_t& endpoint)
	{
		return (static_cast<uint64_t>(endpoint.addr.addr) << 16) | endpoint.port;
	}

	void Check(const bool ok, const char* const what)
	{
		printf("%s  %s\n", ok ? "ok  " : "FAIL", what);
		if (!ok)
			failures++;
	}
}

bool Control::Platform::UdpRx::Init(const Net::endpoint_t& endpoint, const size_t, const size_t)
{
	if (refuse)
		return false;
	readers[Key(endpoint)].push_back(this);
	return true;
}

size_t Control::Platform::UdpRx::Read(uint8_t* const buffer, const size_t length)
{
	if (queue.empty())
		return 0;
	const std::vector<uint8_t> frame = queue.front();
	queue.pop_front();
	const size_t size = std::min(length, frame.size());
	memcpy(buffer, frame.data(), size);
	return size;
}

bool Control::Platform::UdpTx::Init(const Net::endpoint_t& endpoint)
{
	key = Key(endpoint);
	return !refuse;
}

bool Control::Platform::UdpTx::Write(const uint8_t* const frame, const size_t length)
{
	for (UdpRx* const reader : readers[key])
		reader->queue.emplace_back(frame, frame + length);
	return true;
}

template <demo::Block::Cycle::Params>
bool demo::Block::Cycle::Init(const Inputs&, const Outputs&)
{
	return true;
}

template <demo::Block::Cycle::Params>
void demo::Block::Cycle::Run(const Inputs&, const Outputs& out)
{
	out.CycleTime = now;
}

#include "demo/blocks/instances/Cycle_block.h"

template <typename T>
bool demo::Block::Mux<T>::Init(const Inputs& in, const Outputs& out)
{
	out.Value = in.Select ? in.Value2 : in.Value1;
	return true;
}

template <typename T>
void demo::Block::Mux<T>::Run(const Inputs& in, const Outputs& out)
{
	out.Value = in.Select ? in.Value2 : in.Value1;
}

#include "demo/blocks/instances/Mux_block.h"

bool demo::Block::BoardRead::Init(const Inputs&, const Outputs&) { return true; }
void demo::Block::BoardRead::Run(const Inputs&, const Outputs& out) { out.board.in.bus = 7.4f; out.board.in.continuity = volts; }
bool demo::Block::Latch::Init(const Inputs&, const Outputs&) { return true; }
void demo::Block::Latch::Run(const Inputs& in, const Outputs& out)
{
	out.igniter.continuity = in.Continuity > 1.0f;
	if (in.seq.igniter.fire && out.igniter.continuity && !out.igniter.fired)
	{
		out.igniter.fired = true;
		Control::Print("igniter fired\n");
	}
}
bool demo::Block::BoardWrite::Init(const Inputs&, const Outputs&) { return true; }
void demo::Block::BoardWrite::Run(const Inputs& in, const Outputs&) { armed = in.Arm; fired = in.Fire; }

namespace
{
	using namespace demo;

	constexpr Control::node_id_t FC1 = static_cast<Control::node_id_t>(node_id::fc1);
	constexpr Control::node_id_t MOTOR1 = static_cast<Control::node_id_t>(node_id::motor1);

	/**
	 * The hash a command frame carries for each command the scenario sends: the first eight bytes of the MD5 of its name, as a little-endian u64.
	 */
	constexpr std::pair<std::string_view, uint64_t> HASHES[] =
	{
		{ "cmd.arm", 0xee161085a877ac81u },
		{ "cmd.unknown", 0x7d8a16ddc6a464dbu },
		{ "igniter.fired_operator", 0x9f6c0081fe0c9f16u },
		{ "igniter.fired_override", 0x33d425dd0f00df85u },
		{ "board.in.bus_operator", 0x7d8598d6c149fed9u },
		{ "board.in.bus_override", 0x1e6018f42dd49812u },
		{ "shade", 0xba84b5135ac79da7u },
		{ "small", 0x1c2171a899135cebu },
		{ "wide", 0xf04a2a96a3591eb7u },
		{ "flag", 0x3859ad04436c7a32u }
	};

	struct taken_t
	{
		Control::devices_header_t header;
		size_t size;
	};

	/**
	 * The console file as its frames bring it: its text so far, the last frame's header and length, and whether every frame was pyro1's console's next bytes in no more than its service's 128.
	 */
	struct printed_t
	{
		std::string text;
		Control::file_header_t last;
		size_t size;
		bool whole;
	};

	/**
	 * A multi-sample frame as it was taken: its header, its length, whether it is one by its magic, type and length, and its bytes.
	 */
	struct sampled_t
	{
		Control::multi_header_t header;
		size_t size;
		bool valid;
		std::vector<uint8_t> bytes;
	};

	Control::Platform::UdpTx operator_udp;

	constexpr uint64_t Hash(const std::string_view name)
	{
		for (const auto& [known, hash] : HASHES)
		{
			if (known == name)
				return hash;
		}
		return 0;
	}

	template <typename T>
	void Send(Control::Platform::UdpTx& udp, const char* const name, const T value, const Control::node_id_t node)
	{
		Control::command_frame_t frame;
		Control::PackCommand(frame, node, Hash(name), value, now);
		udp.Write(reinterpret_cast<const uint8_t*>(&frame), sizeof(frame));
	}

	template <typename T>
	void Order(const char* const name, const T value, const Control::node_id_t node = pyro1::NODE_ID)
	{
		Send(operator_udp, name, value, node);
	}

	size_t Drain(Control::Platform::UdpRx& udp, std::vector<taken_t>& frames)
	{
		alignas(Control::devices_header_t) uint8_t frame[Control::MAX_FRAME];
		frames.clear();
		for (size_t length = udp.Read(frame, sizeof(frame)); length > 0; length = udp.Read(frame, sizeof(frame)))
			frames.push_back({ Control::Header(frame), length });
		return frames.size();
	}

	size_t Drain(Control::Platform::UdpRx& udp, std::vector<sampled_t>& frames)
	{
		alignas(Control::multi_header_t) uint8_t frame[Control::MAX_FRAME];
		frames.clear();
		for (size_t length = udp.Read(frame, sizeof(frame)); length > 0; length = udp.Read(frame, sizeof(frame)))
			frames.push_back({ Control::MultiHeader(frame), length, Control::IsMulti(frame, length), { frame, frame + length } });
		return frames.size();
	}

	/**
	 * Whether a multi-sample frame holds these values, one a sample and the oldest first, for the device at this offset in one sample.
	 */
	template <typename T>
	bool Holds(const sampled_t& frame, const size_t offset, const std::initializer_list<T> values)
	{
		size_t at = Control::MULTI_HEADER_SIZE + frame.header.sample_count * offset;
		if (!frame.valid || values.size() != frame.header.sample_count || at + values.size() * sizeof(T) > frame.size)
			return false;
		for (const T expected : values)
		{
			T value;
			Control::Get(&frame.bytes[at], value);
			if (value != expected)
				return false;
			at += sizeof(T);
		}
		return true;
	}

	/**
	 * Whether a multi-sample frame is pyro1's log's with this many samples, the first taken at this cycle, sent under this sequence number.
	 */
	bool Logged(const sampled_t& frame, const int64_t first, const uint16_t samples, const uint16_t sequence)
	{
		using log_t = pyro::Message::pyro_log;
		const Control::multi_header_t& header = frame.header;
		return frame.valid && frame.size == Control::MULTI_HEADER_SIZE + samples * (log_t::SIZE - Control::HEADER_SIZE) &&
			header.node == pyro1::NODE_ID && header.serial == Control::SERIAL &&
			header.timestamp == first * pyro1::PERIOD && header.sample_count == samples && header.sample_period == pyro1::PERIOD && header.sequence == sequence &&
			header.fragment_idx == sequence % log_t::FRAGMENTS && header.fragment_count == log_t::FRAGMENTS &&
			memcmp(header.hash, log_t::HASH.data(), Control::HASH_SIZE) == 0 &&
			memcmp(header.fragment, &log_t::SCHEMA[header.fragment_idx * Control::FRAGMENT_SIZE], Control::FRAGMENT_SIZE) == 0;
	}

	size_t Drain(Control::Platform::UdpRx& udp, printed_t& file)
	{
		alignas(Control::file_header_t) uint8_t frame[Control::MAX_FRAME];
		size_t count = 0;
		for (size_t length = udp.Read(frame, sizeof(frame)); length > 0; length = udp.Read(frame, sizeof(frame)))
		{
			const Control::file_header_t& header = Control::FileHeader(frame);
			file.whole = file.whole && Control::IsFile(frame, length) && length <= 128 && header.node == pyro1::NODE_ID && header.serial == Control::SERIAL && Control::FileName(header) == "console" && header.offset == file.text.size();
			file.text.append(reinterpret_cast<const char*>(&frame[Control::FILE_HEADER_SIZE]), length - std::min(length, Control::FILE_HEADER_SIZE));
			file.last = header;
			file.size = length;
			count++;
		}
		return count;
	}
}

int main()
{
	refuse = true;
	Check(!pyro1::Node::Init(), "Init fails when a block's Init does (the lines above name the condition)");
	refuse = false;
	readers.clear();

	Control::Platform::UdpRx telemetry;
	Control::Platform::UdpRx share;
	Control::Platform::UdpRx console;
	Control::Platform::UdpRx log;
	Control::Platform::UdpTx fc1;
	telemetry.Init({ Net::ipv4_addr_t(239, 255, 47, 2), 47201 }, 4, Control::MAX_FRAME);
	share.Init({ Net::ipv4_addr_t(239, 255, 48, 6), 47305 }, 4, Control::MAX_FRAME);
	console.Init({ Net::ipv4_addr_t(239, 255, 50, 1), 47500 }, 4, Control::MAX_FRAME);
	log.Init({ Net::ipv4_addr_t(239, 255, 47, 5), 47204 }, 4, Control::MAX_FRAME);
	fc1.Init({ Net::ipv4_addr_t(239, 255, 48, 5), 47304 });
	operator_udp.Init({ Net::ipv4_addr_t(239, 255, 49, 2), 47401 });

	pyro1::State& state = pyro1::Node::state;
	auto cycle = [&]() { pyro1::Node::Dispatch(); now += pyro1::PERIOD; };
	std::vector<taken_t> frames;
	printed_t printed = { {}, {}, 0, true };

	Check(pyro1::Node::Init(), "Init succeeds");
	Check(state.board.in.bus == 0.0f && state.seq.current_state == pyro::seq_State::Safe, "every field starts at zero");

	now = 5 * pyro1::PERIOD;
	cycle();
	Check(state.CycleTime == 5 * pyro1::PERIOD, "the Cycle block's time reaches the node's CycleTime field through its mux");
	Check(Drain(console, printed) == 1 && printed.whole && printed.size == 128 && printed.text.starts_with("Error: "), "the console sends one frame a cycle, as full as its service's 128 bytes allow: first the start of what Init printed as it failed");
	Check(printed.last.timestamp == 5 * pyro1::PERIOD && printed.last.length == state.console.written && state.console.written > 64 && state.console.dropped == 0, "stamped with the cycle's time and carrying the file's length, every byte printed so far");
	Check(Drain(telemetry, frames) == 5 && std::all_of(frames.begin(), frames.end(), [](const taken_t& i) { return i.size <= 96; }), "telemetry goes when the cycle's time is a multiple of its period, as five frames, none past 96 bytes");
	size_t payload = 0;
	bool set = true;
	for (size_t i = 0; i < frames.size(); i++)
	{
		const Control::devices_header_t& header = frames[i].header;
		set = set && memcmp(header.magic, "NMP1", 4) == 0 && header.type == Control::frame_type_e::Devices && header.node == pyro1::NODE_ID && header.timestamp == 5 * pyro1::PERIOD && header.serial == Control::SERIAL;
		set = set && header.sequence == 1 && header.atomic_idx == i && header.atomic_count == 5 && header.fragment_idx == (5 + i) % pyro::Message::pyro_telemetry::FRAGMENTS;
		payload += frames[i].size - Control::HEADER_SIZE;
	}
	Check(set, "the five are one atomic set: one sender, stamp and sequence number, each frame its place among the five and the schema's next fragment");
	Check(Control::HEADER_SIZE + payload == pyro::Message::pyro_telemetry::SIZE, "and their payloads together are the whole message");
	for (int i = 0; i < 4; i++)
		cycle();
	Check(Drain(telemetry, frames) == 0, "telemetry waits out the four cycles between");
	cycle();
	Check(Drain(telemetry, frames) == 5 && frames[0].header.sequence == 2 && frames[4].header.sequence == 2, "the whole set goes again a period later, under the next sequence number");
	Check(Drain(share, frames) == 6 && frames[0].size == 70, "the share goes every cycle, 70 bytes");

	Order("cmd.arm", true, MOTOR1);
	Order("cmd.unknown", true);
	cycle();
	Check(state.seq.current_state == pyro::seq_State::Safe && state.commands.rx_valid == 0, "a command for another node is ignored");
	Check(state.commands.rx_invalid == 1, "an unknown command counts as invalid");

	Order("cmd.arm", true);
	cycle();
	Check(state.cmd.arm && state.commands.rx_valid == 1, "cmd.arm is taken");
	Check(state.seq.current_state == pyro::seq_State::Armed && state.seq.igniter.arm && armed, "a command acts the cycle it arrives: the machine arms and the board sees it through the mux");
	Check(state.seq.state_entry_time == state.CycleTime, "the machine stamps its state's entry with the cycle's time");

	volts = 2.0f;
	alignas(Control::devices_header_t) uint8_t ignition[Message::fc_to_pyro::SIZE];
	Control::WriteHeader(ignition, { FC1, Message::fc_to_pyro::HASH, Message::fc_to_pyro::SCHEMA, Message::fc_to_pyro::FRAGMENTS, Message::fc_to_pyro::SIZE }, now, 0);
	Control::Put(&ignition[64], fc::flight_State::Ignition);
	fc1.Write(ignition, sizeof(ignition));
	const uint8_t noise[60] = { 9 };
	fc1.Write(noise, sizeof(noise));
	cycle();
	Check(state.fc1.flight.current_state == fc::flight_State::Ignition && state.fc1.fc_to_pyro.rx_count == 1 && state.fc1.fc_to_pyro.rx_connected, "fc1's share is taken");
	Check(state.fc1.fc_to_pyro.rx_rejected == 1 && state.commands.rx_rejected == 0, "a frame nothing sends is rejected by the share whose service it came on");
	Check(state.seq.current_state == pyro::seq_State::Firing && fired, "ignition fires the igniter");
	Check(state.igniter.fired && state.igniter.fired_ctrl, "the latch records the firing");
	const uint64_t written = state.console.written;

	cycle();
	Check(!state.fc1.fc_to_pyro.rx_connected, "a share that stops arriving is disconnected");
	for (int i = 0; i < 25; i++)
		cycle();
	Check(state.seq.current_state == pyro::seq_State::Spent && !fired, "the pulse ends after 25 ticks and the machine is Spent");

	Order("igniter.fired_operator", false);
	Order("igniter.fired_override", true);
	Order("board.in.bus_operator", 3.3f);
	Order("board.in.bus_override", true);
	cycle();
	Check(!state.igniter.fired && state.igniter.fired_ctrl, "the operator overrides a bool while its writer keeps writing");
	Check(state.commands.rx_valid == 5 && state.board.in.bus_override, "a cycle takes a burst of commands whole, up to as many as the service's nodes have commands");
	Check(Drain(console, printed) > 1 && printed.whole && printed.text.size() == written && printed.last.length == written, "the console's frames are its file's bytes in order, each from the offset the one before ended at, up to all that was printed");
	Check(printed.text.ends_with("igniter fired\n") && state.console.written == written, "a block's print is in the file as it was printed");
	cycle();
	Check(Drain(console, printed) == 0, "a cycle with nothing printed sends no console frame");
	Check(state.board.in.bus == 3.3f && state.board.in.bus_ctrl == 7.4f, "the operator overrides a float");

	alignas(Control::devices_header_t) uint8_t frame[Control::MAX_FRAME];
	size_t last = 0;
	for (size_t length = share.Read(frame, sizeof(frame)); length > 0; length = share.Read(frame, sizeof(frame)))
		last = length;
	pyro::seq_State got_state = pyro::seq_State::Safe;
	bool got_continuity = false;
	bool got_fired = true;
	const bool matches = Control::Matches(frame, last, { pyro1::NODE_ID, Message::pyro_to_fc::HASH, Message::pyro_to_fc::SCHEMA, Message::pyro_to_fc::FRAGMENTS, Message::pyro_to_fc::SIZE });
	Control::Get(&frame[64], got_state);
	Control::Get(&frame[68], got_continuity);
	Control::Get(&frame[69], got_fired);
	Check(matches && got_state == pyro::seq_State::Spent && got_continuity && !got_fired, "what pyro1 sends reads back, bools included");

	const int64_t P = pyro1::PERIOD;
	std::vector<sampled_t> logged;
	Check(Drain(log, logged) == 6 && Logged(logged[0], 13, 3, 0), "the log samples only while its gate is true: its first frame starts at the cycle the igniter had continuity, with the three samples up to its period's end");
	bool full = logged.size() == 6;
	for (size_t i = 1; full && i < logged.size(); i++)
		full = Logged(logged[i], 16 + 5 * (i - 1), 5, i);
	Check(full, "each frame after holds a period's five samples, stamped with the first's time and their spacing, under the next sequence number and with the schema's next fragment");

	for (int i = 1; i <= 4; i++)
	{
		if (i == 3)
			Order("igniter.fired_operator", true);
		volts = 2.0f + 0.25f * i;
		cycle();
	}
	Check(Drain(log, logged) == 1 && Logged(logged[0], 41, 5, 6), "a frame goes as its period ends, with the sample of that cycle its last");
	Check(Holds(logged[0], 0, { pyro::seq_State::Spent, pyro::seq_State::Spent, pyro::seq_State::Spent, pyro::seq_State::Spent, pyro::seq_State::Spent }) && Holds<int64_t>(logged[0], 4, { 41 * P, 42 * P, 43 * P, 44 * P, 45 * P }), "its payload is an array a device, oldest sample first, each starting the device's offset in one sample times the samples in the frame");
	Check(Holds(logged[0], 28, { 2.0f, 2.25f, 2.5f, 2.75f, 3.0f }) && Holds(logged[0], 32, { 2.0f, 2.25f, 2.5f, 2.75f, 3.0f }), "a float's values are what its field held each cycle");
	Check(Holds(logged[0], 40, { false, false, false, true, true }) && Holds(logged[0], 41, { true, true, true, true, true }) && Holds(logged[0], 42, { false, false, false, true, true }) && Holds(logged[0], 45, { true, true, true, true, true }), "and each bool's are a byte a sample, after every other device's");

	cycle();
	cycle();
	now += P;
	cycle();
	Check(Drain(log, logged) == 1 && Logged(logged[0], 46, 2, 7) && Holds<int64_t>(logged[0], 4, { 46 * P, 47 * P }), "no frame spans a cycle the node skipped: the sample after it first sends the two held, a short frame");
	cycle();
	Check(Drain(log, logged) == 1 && Logged(logged[0], 49, 2, 8) && Holds<int64_t>(logged[0], 4, { 49 * P, 50 * P }), "and starts the frame its period's end sends");

	cycle();
	cycle();
	volts = 0.0f;
	cycle();
	Check(Drain(log, logged) == 1 && Logged(logged[0], 51, 2, 9), "a gate turning false sends what is held and takes no sample");
	cycle();
	cycle();
	Check(Drain(log, logged) == 0, "nothing goes while it stays false, as a period ends or not");
	volts = 2.0f;
	for (int i = 0; i < 5; i++)
		cycle();
	Check(Drain(log, logged) == 1 && Logged(logged[0], 56, 5, 10), "the samples start again the cycle it turns true, under the sequence number after the last frame sent");

	{
		static constexpr Net::endpoint_t SERVICE = { Net::ipv4_addr_t(239, 255, 47, 9), 47209 };
		static constexpr uint16_t WIDTHS[] = { 2, 1 };
		uint8_t schema[2 * Control::FRAGMENT_SIZE];
		for (size_t i = 0; i < sizeof(schema); i++)
			schema[i] = static_cast<uint8_t>(i);
		const Control::multi_spec_t spec = { MOTOR1, { 7 }, schema, 2, 10, WIDTHS };
		const uint8_t taken[5][3] = { { 1, 2, 3 }, { 4, 5, 6 }, { 7, 8, 9 }, { 10, 11, 12 }, { 13, 14, 15 } };
		Control::Samples<3, 2> held;
		Control::Platform::UdpRx taker;
		Control::Platform::UdpTx sender;
		taker.Init(SERVICE, 4, Control::MAX_FRAME);
		sender.Init(SERVICE);

		for (int i = 0; i < 5; i++)
			held.Take(taken[i], 100 + 10 * i, spec, sender);
		Check(Drain(taker, logged) == 2 && logged[0].size == 70 && logged[1].size == 70, "the runtime's Samples alone, two samples a frame: a frame goes as it fills, however many samples its period has");
		held.Send(spec, sender);
		held.Send(spec, sender);
		std::vector<sampled_t> rest;
		Check(Drain(taker, rest) == 1 && rest[0].size == 67 && rest[0].header.sample_count == 1 && rest[0].header.timestamp == 140 && rest[0].header.sequence == 2, "what is left goes when it is sent, one frame, and sending with nothing held sends none");
		bool stamped = logged.size() == 2;
		for (size_t i = 0; stamped && i < logged.size(); i++)
		{
			const Control::multi_header_t& header = logged[i].header;
			stamped = logged[i].valid && header.node == MOTOR1 && header.timestamp == static_cast<int64_t>(100 + 20 * i) && header.sample_count == 2 && header.sample_period == 10 && header.sequence == i;
			stamped = stamped && header.fragment_idx == i && header.fragment_count == 2 && header.hash[0] == 7 && memcmp(header.fragment, &schema[i * Control::FRAGMENT_SIZE], Control::FRAGMENT_SIZE) == 0;
		}
		Check(stamped, "each frame stands alone: its own first sample's time, its count, the spacing, a sequence number and a fragment of the schema");
		const uint8_t first[] = { 1, 2, 4, 5, 3, 6 };
		const uint8_t second[] = { 7, 8, 10, 11, 9, 12 };
		const uint8_t last[] = { 13, 14, 15 };
		Check(stamped && memcmp(&logged[0].bytes[64], first, sizeof(first)) == 0 && memcmp(&logged[1].bytes[64], second, sizeof(second)) == 0 && memcmp(&rest[0].bytes[64], last, sizeof(last)) == 0, "a frame's samples are turned from a sample after a sample into an array a device");

		held.Take(taken[0], 200, spec, sender);
		held.Take(taken[1], 220, spec, sender);
		Check(Drain(taker, rest) == 1 && rest[0].header.sample_count == 1 && rest[0].header.timestamp == 200 && rest[0].header.sequence == 3, "a sample that is not one sample period after the last held sends what is held first");

		alignas(Control::multi_header_t) uint8_t frame[70];
		memcpy(frame, logged[0].bytes.data(), sizeof(frame));
		Check(Control::IsMulti(frame, 70) && !Control::IsMulti(frame, 69) && !Control::IsMulti(frame, 63), "a multi-sample frame is one by its length: a whole header and a whole number of samples");
		Control::MultiHeader(frame).sample_count = 0;
		const bool none = Control::IsMulti(frame, 70);
		Control::MultiHeader(frame).sample_count = 2;
		Control::MultiHeader(frame).type = Control::frame_type_e::Devices;
		const bool devices = Control::IsMulti(frame, 70);
		Control::MultiHeader(frame).type = Control::frame_type_e::MultiDevices;
		frame[3] = '0';
		Check(!none && !devices && !Control::IsMulti(frame, 70), "and by its magic, its type and a count of at least one sample");
	}

	{
		enum class color_e : uint32_t { Red, Green, Blue };
		static constexpr Net::endpoint_t SERVICE = { Net::ipv4_addr_t(239, 255, 49, 9), 47409 };
		static constexpr Control::Commands::Params PARAM = { MOTOR1, SERVICE, 8 };
		color_e shade = color_e::Red;
		uint8_t small = 0;
		double wide = 0.0;
		bool flag = false;
		uint32_t valid = 0;
		uint32_t invalid = 0;
		uint32_t rejected = 0;
		const Control::command_t table[] = { { Hash("shade"), shade, 3 }, { Hash("small"), small }, { Hash("wide"), wide }, { Hash("flag"), flag } };
		const Control::Commands::Inputs in = {};
		const Control::Commands::Outputs out = { table, valid, invalid, rejected };
		Control::Platform::UdpTx sender;
		sender.Init(SERVICE);
		const auto send = [&](const char* const name, const auto value, const Control::node_id_t to = MOTOR1) { Send(sender, name, value, to); };

		Check(Control::Commands::Init<PARAM>(in, out), "the runtime's Commands block starts alone, on a table written by hand");
		send("shade", color_e::Blue);
		send("small", uint8_t{ 200 });
		send("wide", 2.5);
		send("flag", true);
		Control::Commands::Run<PARAM>(in, out);
		Check(shade == color_e::Blue && small == 200 && wide == 2.5 && flag && valid == 4 && invalid == 0, "a table's command sets its field as its type: an enum, an integer, a double and a bool");

		send("shade", uint32_t{ 3 });
		send("small", uint16_t{ 7 });
		send("wide", 1.5f);
		send("wide", std::numeric_limits<double>::quiet_NaN());
		send("flag", false, pyro1::NODE_ID);
		sender.Write(noise, sizeof(noise));
		Control::command_frame_t stale;
		Control::PackCommand(stale, MOTOR1, Hash("flag"), false, now);
		stale.magic[3] = '0';
		sender.Write(reinterpret_cast<const uint8_t*>(&stale), sizeof(stale));
		Control::Commands::Run<PARAM>(in, out);
		Check(shade == color_e::Blue && small == 200 && wide == 2.5 && valid == 4 && invalid == 4, "an ordinal past its enum's members, a value of another type and a NaN are each refused and leave the field");
		Check(flag && rejected == 2, "another node's command is ignored and a frame that is no command, by its length or by its magic, is rejected");

		send("shade", uint32_t{ 1 });
		Control::Commands::Run<PARAM>(in, out);
		Check(shade == color_e::Green && valid == 5, "an enum's command travels as its ordinal");

		for (int i = 0; i < 9; i++)
			send("small", static_cast<uint8_t>(i));
		Control::Commands::Run<PARAM>(in, out);
		Check(small == 7 && valid == 13, "a cycle takes as many frames as the block's Frames param allows, here eight of nine");
		Control::Commands::Run<PARAM>(in, out);
		Check(small == 8 && valid == 14, "and the ninth the cycle after");
	}

	printf("%d failed\n", failures);
	return failures;
}
