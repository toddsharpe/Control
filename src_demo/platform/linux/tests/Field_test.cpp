#include "Asserts.h"
#include "check/Model.h"
#include "check/alpha1/Fields.h"
#include "sim/Field.h"
#include <string>

namespace
{
	/**
	 * Formats the field a table names, as a ground tool walking fields would.
	 */
	template <size_t N>
	std::string format(const std::array<Control::field_t, N>& fields, const void* const record, const std::string& name)
	{
		for (const Control::field_t& field : fields)
		{
			if (name == field.name)
			{
				char text[128];
				Control::Format(field, record, text, sizeof(text));
				return text;
			}
		}
		return "missing";
	}

	/**
	 * Reads any field through its tag, which is how code generic over fields reaches one.
	 */
	template <class T_tag, typename T_record>
	const typename T_tag::type& read(const T_record& record)
	{
		return T_tag::place_t::Of(record);
	}
}

void FieldTests()
{
	/*
	 * Step 1: Format every shape of field from the generated table, by name, a struct as a row per member and an array of structs as each slot's; one the operator may override is an input, and what its calc wrote, its _ctrl, its own.
	 */
	const check::alpha1::State state{};
	const check::alpha1::Inputs in{};
	AssertEqual(format(check::alpha1::INPUT_FIELDS, &in, "all.b"), "true");
	AssertEqual(format(check::alpha1::STATE_FIELDS, &state, "all.b_ctrl"), "true");
	AssertEqual(format(check::alpha1::INPUT_FIELDS, &in, "all.u64"), "18446744073709551615");
	AssertEqual(format(check::alpha1::INPUT_FIELDS, &in, "all.i64"), "-9223372036854775808");
	AssertEqual(format(check::alpha1::INPUT_FIELDS, &in, "all.i32"), "-2147483648");
	AssertEqual(format(check::alpha1::INPUT_FIELDS, &in, "all.f64"), "-0.25");
	AssertEqual(format(check::alpha1::INPUT_FIELDS, &in, "alpha.mode"), "Run");
	AssertEqual(format(check::alpha1::STATE_FIELDS, &state, "grid"), "[1, 2, 3, 4, 5, 6]");
	AssertEqual(format(check::alpha1::STATE_FIELDS, &state, "modes"), "[Halt, Idle]");
	AssertEqual(format(check::alpha1::STATE_FIELDS, &state, "ramp"), "[9, 9, 9, 9]");
	AssertEqual(format(check::alpha1::STATE_FIELDS, &state, "all.pose.height"), "2.5");
	AssertEqual(format(check::alpha1::STATE_FIELDS, &state, "all.pose.tilt"), "[1, -1]");
	AssertEqual(format(check::alpha1::STATE_FIELDS, &state, "all.pose.level"), "High");
	AssertEqual(format(check::alpha1::STATE_FIELDS, &state, "all.pose.pair.count"), "-3");
	AssertEqual(format(check::alpha1::INPUT_FIELDS, &in, "all.pose.tally"), "0");
	AssertEqual(format(check::alpha1::STATE_FIELDS, &state, "pairs[1].count"), "-6");
	AssertEqual(format(check::alpha1::STATE_FIELDS, &state, "all.pose"), "missing");
	AssertEqual(format(check::alpha1::INPUT_FIELDS, &in, "seq.current_state"), "Start");
	AssertEqual(format(check::alpha1::INPUT_FIELDS, &in, "cmd.gain"), "1");
	AssertEqual(check::alpha1::STATE_FIELDS.size(), 29u);

	/*
	 * Step 2: Reach fields through their tags, typed, in State and in Inputs alike.
	 */
	AssertEqual(std::string(check::alpha1::Field::grid::NAME), "grid");
	AssertEqual(read<check::alpha1::Field::grid>(state)[1][2], 6.0f);
	Assert(read<check::alpha1::Field::alpha_mode>(in) == check::alpha::Mode::Run);
	AssertEqual(read<check::alpha1::Field::cmd_gain>(in), 1.0f);
}
