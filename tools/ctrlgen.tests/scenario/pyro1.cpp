#include "demo/nodes/pyro/blocks/BoardRead_block.h"
#include "demo/nodes/pyro/blocks/BoardWrite_block.h"
#include "demo/blocks/Cycle_block.h"
#include "demo/nodes/pyro/blocks/Latch_block.h"
#include "demo/blocks/Mux_block.h"
#include "demo/nodes/pyro/telem/pyro_telemetry_telem.h"
#include "demo/pyro1/pyro1.h"
#include "demo/share/fc_to_pyro_share.h"
#include "demo/share/pyro_to_fc_share.h"
#include "runtime/Command.h"
#include "runtime/Platform.h"
#include "runtime/Wire.h"
#include <algorithm>
#include <cstdio>
#include <cstring>
#include <limits>
#include <map>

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
		out.igniter.fired = true;
}
bool demo::Block::BoardWrite::Init(const Inputs&, const Outputs&) { return true; }
void demo::Block::BoardWrite::Run(const Inputs& in, const Outputs&) { armed = in.Arm; fired = in.Fire; }

namespace
{
	using namespace demo;

	constexpr Control::node_name_t PYRO2 = { 'p', 'y', 'r', 'o', '2', 0, 0 };

	Control::Platform::UdpTx operator_udp;

	constexpr uint32_t Crc32(const char* name)
	{
		uint32_t crc = 0xffffffffu;
		for (; *name != 0; name++)
		{
			crc ^= static_cast<uint8_t>(*name);
			for (int bit = 0; bit < 8; bit++)
				crc = (crc >> 1) ^ ((crc & 1u) != 0 ? 0xedb88320u : 0u);
		}
		return ~crc;
	}

	template <typename T>
	void Order(const char* const name, const T value, const Control::node_name_t& node = pyro1::NODE_NAME)
	{
		uint8_t frame[Control::COMMAND_SIZE];
		Control::PackCommand(frame, node, Crc32(name), value, 0);
		operator_udp.Write(frame, sizeof(frame));
	}

	size_t Drain(Control::Platform::UdpRx& udp, std::vector<size_t>& sizes)
	{
		uint8_t frame[Control::MAX_FRAME];
		sizes.clear();
		for (size_t length = udp.Read(frame, sizeof(frame)); length > 0; length = udp.Read(frame, sizeof(frame)))
			sizes.push_back(length);
		return sizes.size();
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
	Control::Platform::UdpTx fc1;
	telemetry.Init({ Net::ipv4_addr_t(239, 255, 47, 2), 47201 }, 4, Control::MAX_FRAME);
	share.Init({ Net::ipv4_addr_t(239, 255, 48, 6), 47305 }, 4, Control::MAX_FRAME);
	fc1.Init({ Net::ipv4_addr_t(239, 255, 48, 5), 47304 });
	operator_udp.Init({ Net::ipv4_addr_t(239, 255, 49, 2), 47401 });

	pyro1::State& state = pyro1::Node::state;
	auto cycle = [&]() { pyro1::Node::Dispatch(); now += pyro1::PERIOD; };
	std::vector<size_t> sizes;

	Check(pyro1::Node::Init(), "Init succeeds");
	Check(state.board.in.bus == 0.0f && state.seq.current_state == pyro::seq_State::Safe, "every field starts at zero");

	now = 5 * pyro1::PERIOD;
	cycle();
	Check(state.CycleTime == 5 * pyro1::PERIOD, "the Cycle block's time reaches the node's CycleTime field through its mux");
	Check(Drain(telemetry, sizes) == 4 && sizes[0] == pyro::Message::pyro_telemetry_1::SIZE && sizes[0] <= 96 && sizes[1] <= 96 && sizes[2] <= 96 && sizes[3] <= 96, "telemetry goes when the cycle's time is a multiple of its period, as four frames, none past 96 bytes");
	for (int i = 0; i < 4; i++)
		cycle();
	Check(Drain(telemetry, sizes) == 0, "telemetry waits out the four cycles between");
	cycle();
	Check(Drain(telemetry, sizes) == 4, "every section goes again a period later");
	Check(Drain(share, sizes) == 6 && sizes[0] == 58, "the share goes every cycle, 58 bytes");

	Order("cmd.arm", true, PYRO2);
	Order("cmd.unknown", true);
	cycle();
	Check(state.seq.current_state == pyro::seq_State::Safe && state.rx.commands.valid == 0, "a command for another node is ignored");
	Check(state.rx.commands.invalid == 1, "an unknown command counts as invalid");

	Order("cmd.arm", true);
	cycle();
	Check(state.cmd.arm && state.rx.commands.valid == 1, "cmd.arm is taken");
	Check(state.seq.current_state == pyro::seq_State::Armed && state.seq.igniter.arm && armed, "a command acts the cycle it arrives: the machine arms and the board sees it through the mux");
	Check(state.seq.state_entry_time == state.CycleTime, "the machine stamps its state's entry with the cycle's time");

	volts = 2.0f;
	uint8_t ignition[Message::fc_to_pyro::SIZE];
	Control::WriteHeader(ignition, { { 'f', 'c', '1', 0, 0, 0, 0 }, Message::fc_to_pyro::HASH, Message::fc_to_pyro::SCHEMA, Message::fc_to_pyro::FRAGMENTS, Message::fc_to_pyro::SIZE }, now, 0);
	Control::Put(&ignition[52], fc::flight_State::Ignition);
	fc1.Write(ignition, sizeof(ignition));
	const uint8_t noise[60] = { 9 };
	fc1.Write(noise, sizeof(noise));
	cycle();
	Check(state.fc1.flight.current_state == fc::flight_State::Ignition && state.rx.fc1.fc_to_pyro.count == 1 && state.rx.fc1.fc_to_pyro.connected, "fc1's share is taken");
	Check(state.rx.rejected == 1, "a frame nothing sends is rejected");
	Check(state.seq.current_state == pyro::seq_State::Firing && fired, "ignition fires the igniter");
	Check(state.igniter.fired && state.igniter.fired_ctrl, "the latch records the firing");

	cycle();
	Check(!state.rx.fc1.fc_to_pyro.connected, "a share that stops arriving is disconnected");
	for (int i = 0; i < 25; i++)
		cycle();
	Check(state.seq.current_state == pyro::seq_State::Spent && !fired, "the pulse ends after 25 ticks and the machine is Spent");

	Order("igniter.fired_operator", false);
	Order("igniter.fired_override", true);
	Order("board.in.bus_operator", 3.3f);
	Order("board.in.bus_override", true);
	cycle();
	Check(!state.igniter.fired && state.igniter.fired_ctrl, "the operator overrides a bool while its writer keeps writing");
	Check(state.rx.commands.valid == 5 && state.board.in.bus_override, "a cycle takes a burst of commands whole, up to as many as the service's nodes have commands");
	cycle();
	Check(state.board.in.bus == 3.3f && state.board.in.bus_ctrl == 7.4f, "the operator overrides a float");

	uint8_t frame[Control::MAX_FRAME];
	size_t last = 0;
	for (size_t length = share.Read(frame, sizeof(frame)); length > 0; length = share.Read(frame, sizeof(frame)))
		last = length;
	pyro::seq_State got_state = pyro::seq_State::Safe;
	bool got_continuity = false;
	bool got_fired = true;
	const bool matches = Control::Matches(frame, last, { pyro1::NODE_NAME, Message::pyro_to_fc::HASH, Message::pyro_to_fc::SCHEMA, Message::pyro_to_fc::FRAGMENTS, Message::pyro_to_fc::SIZE });
	Control::Get(&frame[52], got_state);
	Control::Get(&frame[56], got_continuity);
	Control::Get(&frame[57], got_fired);
	Check(matches && got_state == pyro::seq_State::Spent && got_continuity && !got_fired, "what pyro1 sends reads back, bools included");

	{
		enum class color_e : uint32_t { Red, Green, Blue };
		static constexpr Net::endpoint_t SERVICE = { Net::ipv4_addr_t(239, 255, 49, 9), 47409 };
		static constexpr Control::Commands::Params PARAM = { PYRO2, SERVICE, 8 };
		color_e shade = color_e::Red;
		uint8_t small = 0;
		double wide = 0.0;
		bool flag = false;
		uint32_t valid = 0;
		uint32_t invalid = 0;
		uint32_t rejected = 0;
		const Control::command_t table[] = { { Crc32("shade"), shade, 3 }, { Crc32("small"), small }, { Crc32("wide"), wide }, { Crc32("flag"), flag } };
		const Control::Commands::Inputs in = {};
		const Control::Commands::Outputs out = { table, { valid, invalid }, rejected };
		Control::Platform::UdpTx sender;
		sender.Init(SERVICE);
		const auto send = [&](const char* const name, const auto value, const Control::node_name_t& to = PYRO2)
		{
			uint8_t command[Control::COMMAND_SIZE];
			Control::PackCommand(command, to, Crc32(name), value, 0);
			sender.Write(command, sizeof(command));
		};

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
		send("flag", false, pyro1::NODE_NAME);
		sender.Write(noise, sizeof(noise));
		Control::Commands::Run<PARAM>(in, out);
		Check(shade == color_e::Blue && small == 200 && wide == 2.5 && valid == 4 && invalid == 4, "an ordinal past its enum's members, a value of another type and a NaN are each refused and leave the field");
		Check(flag && rejected == 1, "another node's command is ignored and a frame that is no command is rejected");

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
