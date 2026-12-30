#include "demo/model/nodes/pyro/blocks/BoardRead_block.h"
#include "demo/model/nodes/pyro/blocks/BoardWrite_block.h"
#include "demo/model/blocks/Cycle_block.h"
#include "demo/model/nodes/pyro/blocks/Latch_block.h"
#include "demo/model/blocks/Mux_block.h"
#include "demo/model/imports/node_id_enum.h"
#include "demo/model/nodes/pyro/telem/pyro_log_telem.h"
#include "demo/model/nodes/pyro/telem/pyro_telemetry_telem.h"
#include "demo/model/pyro1/pyro1.h"
#include "demo/model/share/fc_to_pyro_share.h"
#include "demo/model/share/pyro_to_fc_share.h"
#include "ctrl_rt/Commanding.h"
#include "ctrl_rt/Telemetry.h"
#include "ctrl_rt/Frame.h"
#include "ctrl_rt/Platform.h"
#include <algorithm>
#include <cstdio>
#include <cstring>
#include <initializer_list>
#include <limits>
#include <map>
#include <string_view>
#include <utility>
#include <vector>

namespace
{
	std::map<uint64_t, std::vector<Platform::UdpRx*>> readers;
	bool refuse = false;
	int64_t now = 0;
	float volts = 0.0f;
	bool armed = false;
	bool fired = false;
	int failures = 0;
	constexpr Control::node_id_t PYRO1 = static_cast<Control::node_id_t>(demo::node_id_t::pyro1);
	Control::node_id_t id = PYRO1;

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

Control::node_id_t Platform::GetNodeId()
{
	return id;
}

bool Platform::UdpRx::Init(const Net::endpoint_t& endpoint, const size_t, const size_t)
{
	if (refuse)
		return false;
	readers[Key(endpoint)].push_back(this);
	return true;
}

size_t Platform::UdpRx::Read(uint8_t* const buffer, const size_t length)
{
	if (queue.empty())
		return 0;
	const std::vector<uint8_t> frame = queue.front();
	queue.pop_front();
	const size_t size = std::min(length, frame.size());
	memcpy(buffer, frame.data(), size);
	return size;
}

bool Platform::UdpTx::Init(const Net::endpoint_t& endpoint)
{
	key = Key(endpoint);
	return !refuse;
}

bool Platform::UdpTx::Write(const uint8_t* const frame, const size_t length)
{
	for (UdpRx* const reader : readers[key])
		reader->queue.emplace_back(frame, frame + length);
	return true;
}

template <demo::Cycle::Params>
bool demo::Cycle::Init(const Inputs&, const Outputs&)
{
	return true;
}

template <demo::Cycle::Params>
void demo::Cycle::Run(const Inputs&, const Outputs& out)
{
	out.cycle.time = now;
}

#include "demo/model/blocks/instances/Cycle_block.h"

template <typename T>
bool demo::Mux::Init(const Inputs<T>& in, const Outputs<T>& out)
{
	out.Value = in.Select ? in.Value2 : in.Value1;
	return true;
}

template <typename T>
void demo::Mux::Run(const Inputs<T>& in, const Outputs<T>& out)
{
	out.Value = in.Select ? in.Value2 : in.Value1;
}

#include "demo/model/blocks/instances/Mux_block.h"

bool demo::BoardRead::Init(const Inputs&, const Outputs&) { return true; }
void demo::BoardRead::Run(const Inputs&, const Outputs& out) { out.board.in.bus = 7.4f; out.board.in.continuity = volts; }
bool demo::Latch::Init(const Inputs&, const Outputs&) { return true; }
void demo::Latch::Run(const Inputs& in, const Outputs& out)
{
	out.igniter.continuity = in.Continuity > 1.0f;
	if (in.seq.igniter.fire && out.igniter.continuity && !out.igniter.fired)
	{
		out.igniter.fired = true;
		printf("igniter fired\n");
	}
}
bool demo::BoardWrite::Init(const Inputs&, const Outputs&) { return true; }
void demo::BoardWrite::Run(const Inputs& in, const Outputs&) { armed = in.Arm; fired = in.Fire; }

namespace
{
	using namespace demo;

	constexpr Control::node_id_t FC1 = static_cast<Control::node_id_t>(node_id_t::fc1);
	constexpr Control::node_id_t MOTOR1 = static_cast<Control::node_id_t>(node_id_t::motor1);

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
		{ "cycle.skipped_operator", 0x2da8124a0ef1a015u }
	};

	struct taken_t
	{
		Control::devices_header_t header;
		size_t size;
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

	Platform::UdpTx operator_udp;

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
	void Send(Platform::UdpTx& udp, const char* const name, const T value, const Control::node_id_t node)
	{
		Control::command_frame_t frame;
		Control::PackCommand(frame, node, Hash(name), value, now);
		udp.Write(reinterpret_cast<const uint8_t*>(&frame), sizeof(frame));
	}

	template <typename T>
	void Order(const char* const name, const T value, const Control::node_id_t node = PYRO1)
	{
		Send(operator_udp, name, value, node);
	}

	size_t Drain(Platform::UdpRx& udp, std::vector<taken_t>& frames)
	{
		alignas(Control::devices_header_t) uint8_t frame[Control::MAX_FRAME];
		frames.clear();
		for (size_t length = udp.Read(frame, sizeof(frame)); length > 0; length = udp.Read(frame, sizeof(frame)))
			frames.push_back({ *reinterpret_cast<const Control::devices_header_t*>(frame), length });
		return frames.size();
	}

	size_t Drain(Platform::UdpRx& udp, std::vector<sampled_t>& frames)
	{
		alignas(Control::multi_header_t) uint8_t frame[Control::MAX_FRAME];
		frames.clear();
		for (size_t length = udp.Read(frame, sizeof(frame)); length > 0; length = udp.Read(frame, sizeof(frame)))
			frames.push_back({ *reinterpret_cast<const Control::multi_header_t*>(frame), length, Control::IsMulti(frame, length), { frame, frame + length } });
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
		using log_t = pyro_log::Frame;
		const Control::multi_header_t& header = frame.header;
		return frame.valid && frame.size == Control::MULTI_HEADER_SIZE + samples * (log_t::SIZE - Control::HEADER_SIZE) &&
			header.node == PYRO1 && header.serial == Control::SERIAL &&
			header.timestamp == first * pyro1::PERIOD && header.sample_count == samples && header.sample_period == pyro1::PERIOD && header.sequence == sequence &&
			header.fragment_idx == sequence % log_t::FRAGMENTS && header.fragment_count == log_t::FRAGMENTS &&
			memcmp(header.hash, log_t::HASH.data(), Control::HASH_SIZE) == 0 &&
			memcmp(header.fragment, &log_t::SCHEMA[header.fragment_idx * Control::FRAGMENT_SIZE], Control::FRAGMENT_SIZE) == 0;
	}
}

int main()
{
	refuse = true;
	Check(!pyro1::Node::Init(), "Init fails when a block's Init does (the lines above name the condition)");
	refuse = false;
	readers.clear();

	Platform::UdpRx telemetry;
	Platform::UdpRx share;
	Platform::UdpRx log;
	Platform::UdpTx fc1;
	telemetry.Init({ Net::ipv4_addr_t(239, 255, 47, 2), 47201 }, 4, Control::MAX_FRAME);
	share.Init({ Net::ipv4_addr_t(239, 255, 48, 6), 47305 }, 4, Control::MAX_FRAME);
	log.Init({ Net::ipv4_addr_t(239, 255, 47, 5), 47204 }, 4, Control::MAX_FRAME);
	fc1.Init({ Net::ipv4_addr_t(239, 255, 48, 5), 47304 });
	operator_udp.Init({ Net::ipv4_addr_t(239, 255, 49, 2), 47401 });

	pyro1::State& state = pyro1::Node::state;
	auto cycle = [&]() { pyro1::Node::Dispatch(); now += pyro1::PERIOD; };
	std::vector<taken_t> frames;

	Check(pyro1::Node::Init(), "Init succeeds");
	Check(state.board.in.bus == 0.0f && state.seq.current_state == seq_state_t::SAFE, "every field starts at zero");
	Check(state.pyro_telemetry_0.node_id == PYRO1 && state.pyro_telemetry_4.node_id == PYRO1 && state.pyro_log.node_id == PYRO1 && state.fc1.pyro_to_fc.node_id == PYRO1 && state.commands.node_id == PYRO1, "but each sender and the command set take the platform's node id into a node_id of their own at Init");

	now = 5 * pyro1::PERIOD;
	cycle();
	Check(state.cycle.time == 5 * pyro1::PERIOD, "the Cycle block's time reaches the node's cycle.time field through its mux");
	Check(Drain(telemetry, frames) == 5 && std::all_of(frames.begin(), frames.end(), [](const taken_t& i) { return i.size <= 96; }), "telemetry goes when the cycle's time is a multiple of its period, as five frames, none past 96 bytes");
	struct split_t
	{
		const uint8_t* hash;
		uint16_t fragments;
		size_t size;
	};
	const split_t splits[] = {
		{ pyro_telemetry_0::Frame::HASH.data(), pyro_telemetry_0::Frame::FRAGMENTS, pyro_telemetry_0::Frame::SIZE },
		{ pyro_telemetry_1::Frame::HASH.data(), pyro_telemetry_1::Frame::FRAGMENTS, pyro_telemetry_1::Frame::SIZE },
		{ pyro_telemetry_2::Frame::HASH.data(), pyro_telemetry_2::Frame::FRAGMENTS, pyro_telemetry_2::Frame::SIZE },
		{ pyro_telemetry_3::Frame::HASH.data(), pyro_telemetry_3::Frame::FRAGMENTS, pyro_telemetry_3::Frame::SIZE },
		{ pyro_telemetry_4::Frame::HASH.data(), pyro_telemetry_4::Frame::FRAGMENTS, pyro_telemetry_4::Frame::SIZE },
	};
	bool own = true;
	for (size_t i = 0; i < frames.size(); i++)
	{
		const Control::devices_header_t& header = frames[i].header;
		own = own && memcmp(header.magic, "NMP1", 4) == 0 && header.type == Control::frame_type_e::Devices && header.node == PYRO1 && header.timestamp == 5 * pyro1::PERIOD && header.serial == Control::SERIAL;
		own = own && header.sequence == 1 && header.atomic_idx == 0 && header.atomic_count == 1 && memcmp(header.hash, splits[i].hash, Control::HASH_SIZE) == 0;
		own = own && header.fragment_idx == 1 % splits[i].fragments && frames[i].size == splits[i].size;
	}
	Check(own, "the five are telemetries of their own, pyro_telemetry_0 to _4: each whole in its frame, under its own hash and schema, and none an atomic part");
	for (int i = 0; i < 4; i++)
		cycle();
	Check(Drain(telemetry, frames) == 0, "telemetry waits out the four cycles between");
	id = MOTOR1;
	state.pyro_telemetry_0.node_id = MOTOR1;
	state.fc1.pyro_to_fc.node_id = MOTOR1;
	cycle();
	Check(Drain(telemetry, frames) == 5 && frames[0].header.sequence == 2 && frames[4].header.sequence == 2, "all five go again a period later, under the next sequence number");
	Check(frames[0].header.node == MOTOR1 && std::all_of(frames.begin() + 1, frames.end(), [](const taken_t& i) { return i.header.node == PYRO1; }), "each telemetry goes under the id in its own node_id, which the platform's id changing after Init leaves alone");
	id = PYRO1;
	state.pyro_telemetry_0.node_id = PYRO1;
	state.fc1.pyro_to_fc.node_id = PYRO1;
	Check(Drain(share, frames) == 6 && frames[0].size == 70, "the share goes every cycle, 70 bytes");
	Check(frames.back().header.node == MOTOR1 && frames.front().header.node == PYRO1, "and so does the share, its frame of that cycle under the id in its node_id then");

	Order("cmd.arm", true, MOTOR1);
	Order("cmd.unknown", true);
	cycle();
	Check(state.seq.current_state == seq_state_t::SAFE && state.commands.rx_valid == 0, "a command for another node is ignored");
	Check(state.commands.rx_invalid == 1, "an unknown command counts as invalid");

	Order("cmd.arm", true);
	cycle();
	Check(state.cmd.arm && state.commands.rx_valid == 1, "cmd.arm is taken");
	Check(state.seq.current_state == seq_state_t::ARMED && state.seq.igniter.arm && armed, "a command acts the cycle it arrives: the machine arms and the board sees it through the mux");
	Check(state.seq.state_entry_time == state.cycle.time, "the machine stamps its state's entry with the cycle's time");

	volts = 2.0f;
	alignas(Control::devices_header_t) uint8_t ignition[fc_to_pyro::Frame::SIZE];
	Control::WriteHeader(ignition, { FC1, fc_to_pyro::Frame::HASH, fc_to_pyro::Frame::SCHEMA, fc_to_pyro::Frame::FRAGMENTS, fc_to_pyro::Frame::SIZE }, now, 0);
	Control::Put(&ignition[64], flight_state_t::IGNITION);
	fc1.Write(ignition, sizeof(ignition));
	const uint8_t noise[60] = { 9 };
	fc1.Write(noise, sizeof(noise));
	cycle();
	Check(state.fc1.flight.current_state == flight_state_t::IGNITION && state.fc1.fc_to_pyro.rx_count == 1 && state.fc1.fc_to_pyro.rx_connected, "fc1's share is taken");
	Check(state.fc1.fc_to_pyro.rx_rejected == 1 && state.commands.rx_rejected == 0, "a frame nothing sends is rejected by the share whose service it came on");
	Check(state.seq.current_state == seq_state_t::FIRING && fired, "ignition fires the igniter");
	Check(state.igniter.fired && state.igniter.fired_ctrl, "the latch records the firing");

	cycle();
	Check(!state.fc1.fc_to_pyro.rx_connected, "a share that stops arriving is disconnected");
	for (int i = 0; i < 25; i++)
		cycle();
	Check(state.seq.current_state == seq_state_t::SPENT && !fired, "the pulse ends after 25 ticks and the machine is SPENT");

	Order("igniter.fired_operator", false);
	Order("igniter.fired_override", true);
	Order("board.in.bus_operator", 3.3f);
	Order("board.in.bus_override", true);
	cycle();
	Check(!state.igniter.fired && state.igniter.fired_ctrl, "the operator overrides a bool while its writer keeps writing");
	Check(state.commands.rx_valid == 5 && state.board.in.bus_override, "a cycle takes a burst of commands whole, up to as many as the service's nodes have commands");
	cycle();
	Check(state.board.in.bus == 3.3f && state.board.in.bus_ctrl == 7.4f, "the operator overrides a float");

	alignas(Control::devices_header_t) uint8_t frame[Control::MAX_FRAME];
	size_t last = 0;
	for (size_t length = share.Read(frame, sizeof(frame)); length > 0; length = share.Read(frame, sizeof(frame)))
		last = length;
	seq_state_t got_state = seq_state_t::SAFE;
	bool got_continuity = false;
	bool got_fired = true;
	const bool matches = Control::Matches(frame, last, pyro_to_fc::Frame::HASH, pyro_to_fc::Frame::SIZE) && reinterpret_cast<const Control::devices_header_t*>(frame)->node == PYRO1;
	Control::Get(&frame[64], got_state);
	Control::Get(&frame[68], got_continuity);
	Control::Get(&frame[69], got_fired);
	Check(matches && got_state == seq_state_t::SPENT && got_continuity && !got_fired, "what pyro1 sends reads back, bools included");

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
	Check(Holds(logged[0], 0, { seq_state_t::SPENT, seq_state_t::SPENT, seq_state_t::SPENT, seq_state_t::SPENT, seq_state_t::SPENT }) && Holds<int64_t>(logged[0], 4, { 41 * P, 42 * P, 43 * P, 44 * P, 45 * P }), "its payload is an array a device, oldest sample first, each starting the device's offset in one sample times the samples in the frame");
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
		Platform::UdpRx taker;
		Platform::UdpTx sender;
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
		Control::multi_header_t& header = *reinterpret_cast<Control::multi_header_t*>(frame);
		header.sample_count = 0;
		const bool none = Control::IsMulti(frame, 70);
		header.sample_count = 2;
		header.type = Control::frame_type_e::Devices;
		const bool devices = Control::IsMulti(frame, 70);
		header.type = Control::frame_type_e::MultiDevices;
		frame[3] = '0';
		Check(!none && !devices && !Control::IsMulti(frame, 70), "and by its magic, its type and a count of at least one sample");
	}

	{
		enum class color_e : uint32_t { Red, Green, Blue, last_color_e };
		namespace commands = pyro1::pyro_commands;
		static constexpr commands::Params PARAM = { 8 };
		id = MOTOR1;
		color_e shade = color_e::Red;
		pyro1::State held = {};
		const commands::Inputs in = {};
		const commands::Outputs out =
		{
			{ { held.board.in.bus_operator, held.board.in.bus_override, held.board.in.continuity_operator, held.board.in.continuity_override } },
			{ held.cmd.arm },
			{ held.cycle.duration_operator, held.cycle.duration_override, held.cycle.latency_operator, held.cycle.latency_override, held.cycle.skipped_operator, held.cycle.skipped_override, held.cycle.time_operator, held.cycle.time_override },
			{ held.igniter.continuity_operator, held.igniter.continuity_override, held.igniter.fired_operator, held.igniter.fired_override },
			held.commands.node_id,
			held.commands.rx_invalid,
			held.commands.rx_rejected,
			held.commands.rx_valid,
			{ { held.seq.igniter.arm_operator, held.seq.igniter.arm_override, held.seq.igniter.fire_operator, held.seq.igniter.fire_override } }
		};
		const uint32_t& valid = held.commands.rx_valid;
		const uint32_t& invalid = held.commands.rx_invalid;
		Platform::UdpTx sender;
		sender.Init(commands::SERVICE);
		const auto send = [&](const char* const name, const auto value, const Control::node_id_t to = MOTOR1) { Send(sender, name, value, to); };

		Check(commands::Init<PARAM>(in, out) && held.commands.node_id == MOTOR1, "a node's command block starts apart from its node, on a state of its own, and takes the platform's node id into its node_id");
		id = PYRO1;
		send("cmd.arm", true);
		send("cycle.skipped_operator", uint32_t{ 200 });
		send("board.in.bus_operator", 2.5f);
		send("igniter.fired_operator", true);
		commands::Run<PARAM>(in, out);
		Check(held.cmd.arm && valid == 4 && invalid == 0, "a command the set lists, addressed to the node id in its node_id, sets its output, whatever the platform gives after Init");
		Check(held.cycle.skipped_operator == 200 && held.board.in.bus_operator == 2.5f && held.igniter.fired_operator, "and one the node adds sets its output the same way, as its type: an integer, a float and a bool");

		send("cmd.arm", uint8_t{ 0 });
		send("cycle.skipped_operator", uint16_t{ 7 });
		send("board.in.bus_operator", 1.5);
		send("board.in.bus_operator", std::numeric_limits<float>::quiet_NaN());
		send("cmd.unknown", false);
		send("igniter.fired_operator", false, PYRO1);
		sender.Write(noise, sizeof(noise));
		Control::command_frame_t stale;
		Control::PackCommand(stale, MOTOR1, Hash("igniter.fired_operator"), false, now);
		stale.magic[3] = '0';
		sender.Write(reinterpret_cast<const uint8_t*>(&stale), sizeof(stale));
		commands::Run<PARAM>(in, out);
		Check(held.cmd.arm && valid == 4 && invalid == 5, "a listed command of another type is refused and leaves its output, and so is one the node does not take");
		Check(held.cycle.skipped_operator == 200 && held.board.in.bus_operator == 2.5f, "an added command of another type and a NaN are each refused and leave the output");
		Check(held.igniter.fired_operator && held.commands.rx_rejected == 2, "another node's command is ignored and a frame that is no command, by its length or by its magic, is rejected");

		for (uint32_t i = 0; i < 9; i++)
			send("cycle.skipped_operator", i);
		commands::Run<PARAM>(in, out);
		Check(held.cycle.skipped_operator == 7 && valid == 12, "a cycle takes as many frames as the block's Frames param allows, here eight of nine");
		commands::Run<PARAM>(in, out);
		Check(held.cycle.skipped_operator == 8 && valid == 13, "and the ninth the cycle after");

		Control::command_frame_t ordinal;
		Control::PackCommand(ordinal, MOTOR1, Hash("shade"), uint32_t{ 2 }, now);
		const bool inside = Control::TakeCommand(ordinal, shade, color_e::last_color_e);
		Control::PackCommand(ordinal, MOTOR1, Hash("shade"), uint32_t{ 3 }, now);
		const bool past = Control::TakeCommand(ordinal, shade, color_e::last_color_e);
		Control::PackCommand(ordinal, MOTOR1, Hash("shade"), uint16_t{ 1 }, now);
		const bool narrow = Control::TakeCommand(ordinal, shade, color_e::last_color_e);
		Check(inside && !past && !narrow && shade == color_e::Blue, "an enum command takes an ordinal below its enum's last_ member, of the enum's own type code, and leaves the output otherwise");
	}

	printf("%d failed\n", failures);
	return failures;
}
