#include "Asserts.h"
#include "check/Model.h"
#include "runtime/Frame.h"
#include "runtime/Message.h"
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
	using Data = check::alpha1::alpha_to_beta;

	/*
	 * Step 1: Spell the schema as decode.py reads it: the types the fields name first, each after any it names and an enum qualified by its node, then type:name per field, a bool's b, after the rest.
	 */
	const std::string text = Data::SCHEMA_TEXT;
	Assert(text.starts_with("e:[Idle|Run|Halt]:alpha.Mode;e:[Start|Descent|Approach|Flare|Landed|Safed]:alpha.seq_State;t:f32:meters;e:[Low|Mid|High]:band;s:[u8:low,i32:count]:pair;s:[meters:height,f32[2]:tilt,band:level,pair:pair]:pose;u8:all.u8;"));
	Assert(text.ends_with(";f32[2,3]:grid;alpha.Mode[2]:modes;u16[4]:ramp;alpha.seq_State:seq.current_state;u8[2]:seq.lamps;pose:all.pose;u32:all.pose.tally;pair[2]:pairs;b:all.b"));
	AssertEqual(Data::SIZE, Control::HEADER_SIZE + 1 + 2 + 4 + 8 + 1 + 2 + 4 + 8 + 4 + 8 + 4 + 24 + 8 + 8 + 4 + 2 + 21 + 4 + 10 + 1);

	/*
	 * Step 2: Lay the header out with a fragment of the schema per frame in turn, then the fields, the bool in the low bit of the last byte.
	 */
	check::alpha1::State state{};
	check::alpha1::Inputs in{};
	const Control::Bound<check::alpha1::Views> views{ state, in };
	uint8_t frame[Data::SIZE];
	const uint64_t sequence = Data::SPEC.fragments + 1;
	Control::Pack<check::alpha1::alpha_to_beta>(frame, views.alpha_to_beta_in, 0x0102030405060708LL, sequence);

	const uint16_t index = sequence % Data::SPEC.fragments;
	AssertEqual(frame[0], 0);
	AssertEqual(memcmp(&frame[1], "alpha1\0", 7), 0);
	AssertEqual(frame[8], 0x08);
	AssertEqual(frame[15], 0x01);
	AssertEqual(frame[16] | frame[17] << 8, index);
	AssertEqual(frame[18] | frame[19] << 8, Data::SPEC.fragments);
	AssertEqual(memcmp(&frame[20], Data::SPEC.hash.data(), 16), 0);
	AssertEqual(memcmp(&frame[36], &Data::SCHEMA[index * 16], 16), 0);
	AssertEqual(frame[52], 0xff);
	AssertEqual(frame[Data::SIZE - 1], 1);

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
	in.all.u16 = 0x1234;
	state.all.pose.height = 7.5f;
	in.all.pose.tally = 42u;
	state.pairs[1].count = -6;
	in.seq.lamps[1] = 9;
	Control::Pack<check::alpha1::alpha_to_beta>(frame, views.alpha_to_beta_in, 0, 0);

	check::Message::alpha_to_beta::Payload payload{};
	AssertEqual(Control::Get(&frame[Control::HEADER_SIZE], payload), Data::SIZE - Control::HEADER_SIZE);
	AssertEqual(payload.all.u16, 0x1234);
	AssertEqual(payload.all.pose.height, 7.5f);
	AssertEqual(payload.all.pose.tally, 42u);
	AssertEqual(payload.pairs[1].count, -6);
	AssertEqual(payload.seq.lamps[1], 9);
	Assert(payload.all.b);
	uint8_t packed[Data::SIZE - Control::HEADER_SIZE];
	Control::Put(packed, payload);
	AssertEqual(memcmp(packed, &frame[Control::HEADER_SIZE], sizeof(packed)), 0);

	/*
	 * Step 5: Send one frame per telemetry whatever node sends it, so alpha1's and beta1's health share a schema and only their names tell them apart.
	 */
	static_assert(std::is_base_of_v<check::Message::health, check::alpha1::health> && std::is_base_of_v<check::Message::health, check::beta1::health>);
	Assert(check::alpha1::health::SPEC.hash == check::beta1::health::SPEC.hash);
	Assert(check::alpha1::health::SPEC.node != check::beta1::health::SPEC.node);

	/*
	 * Step 6: Inflate every message's schema stream back to its text, as decode.py will.
	 */
	schema_inflates<check::alpha1::alpha_to_beta>();
	schema_inflates<check::alpha1::alpha_telemetry>();
	schema_inflates<check::alpha1::health>();
	schema_inflates<check::beta1::beta_to_alpha>();
	schema_inflates<check::beta1::beta_telemetry>();
	schema_inflates<check::beta1::health>();
	schema_inflates<demo::fc1::fc_to_pyro>();
	schema_inflates<demo::fc1::fc_telemetry>();
	schema_inflates<demo::pyro1::pyro_to_fc>();
	schema_inflates<demo::pyro1::pyro_telemetry>();

	/*
	 * Step 7: Carry a device list's devices where a frame includes it: alpha's and beta's telemetry each start with receipts'.
	 */
	const std::string alpha = check::alpha1::alpha_telemetry::SCHEMA_TEXT;
	const std::string beta = check::beta1::beta_telemetry::SCHEMA_TEXT;
	Assert(alpha.find(";u32:rx.rejected;u8:all.u8;") != std::string::npos);
	Assert(beta.find(";u32:rx.rejected;u32:count;") != std::string::npos);
}
