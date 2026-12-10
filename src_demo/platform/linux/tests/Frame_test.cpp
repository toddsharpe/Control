#include "Asserts.h"
#include "check/Model.h"
#include "runtime/Frame.h"
#include "runtime/Wire.h"
#include "demo/Model.h"
#include <cstring>
#include <string>
#include <type_traits>
#include <zlib.h>

namespace
{
	/**
	 * Inflates a message's schema stream as decode.py does, raw DEFLATE that stops at its end and ignores the padding.
	 *
	 * @param schema The stream.
	 * @param length The stream's length in bytes.
	 *
	 * @return The schema text, empty when the stream does not inflate.
	 */
	std::string inflate(const uint8_t* const schema, const size_t length)
	{
		z_stream stream = {};
		if (inflateInit2(&stream, -15) != Z_OK)
			return "";

		char text[4096];
		stream.next_in = const_cast<Bytef*>(schema);
		stream.avail_in = static_cast<uInt>(length);
		stream.next_out = reinterpret_cast<Bytef*>(text);
		stream.avail_out = sizeof(text);
		const int result = inflate(&stream, Z_FINISH);
		const size_t produced = sizeof(text) - stream.avail_out;
		inflateEnd(&stream);
		return result == Z_STREAM_END ? std::string(text, produced) : "";
	}

	/**
	 * Checks a message's schema stream inflates to its schema text.
	 */
	template <class T_message>
	void schema_inflates()
	{
		AssertEqual(inflate(T_message::SCHEMA, sizeof(T_message::SCHEMA)), std::string(T_message::SCHEMA_TEXT));
		AssertEqual(sizeof(T_message::SCHEMA) % Control::FRAGMENT_SIZE, 0u);
		AssertEqual(sizeof(T_message::SCHEMA) / Control::FRAGMENT_SIZE, T_message::SPEC.fragments);
	}
}

void FrameTests()
{
	using Data = Check::Alpha1::Alpha_to_Beta;

	/*
	 * Step 1: Spell the schema as decode.py reads it: the types the fields name first, each after any it names and an enum qualified by its node, then type:name per field.
	 */
	const std::string text = Data::SCHEMA_TEXT;
	Assert(text.starts_with("e:[Idle|Run|Halt]:Alpha.Mode;e:[Start|Descent|Approach|Flare|Landed|Safed]:Alpha.Seq_State;t:f32:Meters;e:[Low|Mid|High]:Band;s:[u8:Low,i32:Count]:Pair;s:[Meters:Height,f32[2]:Tilt,Band:Level,Pair:Pair]:Pose;bool:All.B;u8:All.U8;"));
	Assert(text.find(";f32[2,3]:Grid;Alpha.Mode[2]:Modes;u16[4]:Ramp;Alpha.Seq_State:Seq.CurrentState;u8[2]:Seq.Lamps;Pose:All.Pose;u32:All.Pose.Tally;Pair[2]:Pairs") != std::string::npos);
	AssertEqual(Data::SIZE, Control::HEADER_SIZE + 1 + 1 + 2 + 4 + 8 + 1 + 2 + 4 + 8 + 4 + 8 + 4 + 24 + 8 + 8 + 4 + 2 + 21 + 4 + 10);

	/*
	 * Step 2: Lay the header out as Nighthawk's telemetry does, a fragment of the schema per frame in turn.
	 */
	Check::Alpha1::State state{};
	Check::Alpha1::Inputs in{};
	const Check::Alpha1::Views views{ state, in };
	uint8_t frame[Data::SIZE];
	const uint64_t sequence = Data::SPEC.fragments + 1;
	Check::Alpha1::PackAlpha_to_Beta(frame, views.Alpha_to_Beta_in, 0x0102030405060708LL, sequence);

	const uint16_t index = sequence % Data::SPEC.fragments;
	AssertEqual(frame[0], 0);
	AssertEqual(memcmp(&frame[1], "alpha1\0", 7), 0);
	AssertEqual(frame[8], 0x08);
	AssertEqual(frame[15], 0x01);
	AssertEqual(frame[16] | frame[17] << 8, index);
	AssertEqual(frame[18] | frame[19] << 8, Data::SPEC.fragments);
	AssertEqual(memcmp(&frame[20], Data::SPEC.hash.data(), 16), 0);
	AssertEqual(memcmp(&frame[36], &Data::SCHEMA[index * 16], 16), 0);
	AssertEqual(frame[52], 1);
	AssertEqual(frame[53], 0xff);

	/*
	 * Step 3: Match only the message's frames: its length, type, sender and hash.
	 */
	Assert(Control::Matches(frame, sizeof(frame), Data::SPEC));
	Assert(!Control::Matches(frame, sizeof(frame) - 1, Data::SPEC));
	frame[0] = 2;
	Assert(!Control::Matches(frame, sizeof(frame), Data::SPEC));
	frame[0] = 0;
	frame[1] = 'b';
	Assert(!Control::Matches(frame, sizeof(frame), Data::SPEC));
	frame[1] = 'a';
	frame[35] ^= 1;
	Assert(!Control::Matches(frame, sizeof(frame), Data::SPEC));

	/*
	 * Step 4: Take a frame's payload into the struct the share's own header declares, and pack the same bytes back from it, as code built without the model can.
	 */
	state.All.U16 = 0x1234;
	state.All.Pose.Height = 7.5f;
	state.All.Pose.Tally = 42u;
	state.Pairs[1].Count = -6;
	in.Seq.Lamps[1] = 9;
	Check::Alpha1::PackAlpha_to_Beta(frame, views.Alpha_to_Beta_in, 0, 0);

	Check::Message::Alpha_to_Beta::Payload payload{};
	AssertEqual(Control::Get(&frame[Control::HEADER_SIZE], payload), Data::SIZE - Control::HEADER_SIZE);
	AssertEqual(payload.All.U16, 0x1234);
	AssertEqual(payload.All.Pose.Height, 7.5f);
	AssertEqual(payload.All.Pose.Tally, 42u);
	AssertEqual(payload.Pairs[1].Count, -6);
	AssertEqual(payload.Seq.Lamps[1], 9);
	uint8_t packed[Data::SIZE - Control::HEADER_SIZE];
	Control::Put(packed, payload);
	AssertEqual(memcmp(packed, &frame[Control::HEADER_SIZE], sizeof(packed)), 0);

	/*
	 * Step 5: Send one frame per telemetry whatever node sends it, so alpha1's and beta1's Health share a schema and only their names tell them apart.
	 */
	static_assert(std::is_base_of_v<Check::Message::Health, Check::Alpha1::Health> && std::is_base_of_v<Check::Message::Health, Check::Beta1::Health>);
	Assert(Check::Alpha1::Health::SPEC.hash == Check::Beta1::Health::SPEC.hash);
	Assert(Check::Alpha1::Health::SPEC.node != Check::Beta1::Health::SPEC.node);

	/*
	 * Step 6: Inflate every message's schema stream back to its text, as decode.py will.
	 */
	schema_inflates<Check::Alpha1::Alpha_to_Beta>();
	schema_inflates<Check::Alpha1::AlphaTelemetry>();
	schema_inflates<Check::Alpha1::Health>();
	schema_inflates<Check::Beta1::Beta_to_Alpha>();
	schema_inflates<Check::Beta1::BetaTelemetry>();
	schema_inflates<Check::Beta1::Health>();
	schema_inflates<Demo::Fc1::Fc_to_Pyro>();
	schema_inflates<Demo::Fc1::FcTelemetry>();
	schema_inflates<Demo::Pyro1::Pyro_to_Fc>();
	schema_inflates<Demo::Pyro1::PyroTelemetry>();

	/*
	 * Step 7: Carry a device list's devices where a frame includes it: alpha's and beta's telemetry each start with Receipts'.
	 */
	const std::string alpha = Check::Alpha1::AlphaTelemetry::SCHEMA_TEXT;
	const std::string beta = Check::Beta1::BetaTelemetry::SCHEMA_TEXT;
	Assert(alpha.find(";u32:Rx.Rejected;bool:All.B;") != std::string::npos);
	Assert(beta.find(";u32:Rx.Rejected;u32:Count;") != std::string::npos);
}
