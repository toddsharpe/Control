#include "Asserts.h"
#include "check/Model.h"
#include "runtime/Field.h"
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
		return T_tag::Get(record);
	}
}

void FieldTests()
{
	/*
	 * Step 1: Format every shape of field from the generated table, by name, a struct as a row per member and an array of structs as each slot's.
	 */
	const Check::alpha1::State state{};
	AssertEqual(format(Check::alpha1::STATE_FIELDS, &state, "All.B"), "true");
	AssertEqual(format(Check::alpha1::STATE_FIELDS, &state, "All.U64"), "18446744073709551615");
	AssertEqual(format(Check::alpha1::STATE_FIELDS, &state, "All.I64"), "-9223372036854775808");
	AssertEqual(format(Check::alpha1::STATE_FIELDS, &state, "All.I32"), "-2147483648");
	AssertEqual(format(Check::alpha1::STATE_FIELDS, &state, "All.F64"), "-0.25");
	AssertEqual(format(Check::alpha1::STATE_FIELDS, &state, "Alpha.Mode"), "Run");
	AssertEqual(format(Check::alpha1::STATE_FIELDS, &state, "Grid"), "[1, 2, 3, 4, 5, 6]");
	AssertEqual(format(Check::alpha1::STATE_FIELDS, &state, "Modes"), "[Halt, Idle]");
	AssertEqual(format(Check::alpha1::STATE_FIELDS, &state, "Ramp"), "[9, 9, 9, 9]");
	AssertEqual(format(Check::alpha1::STATE_FIELDS, &state, "All.Pose.Height"), "2.5");
	AssertEqual(format(Check::alpha1::STATE_FIELDS, &state, "All.Pose.Tilt"), "[1, -1]");
	AssertEqual(format(Check::alpha1::STATE_FIELDS, &state, "All.Pose.Level"), "High");
	AssertEqual(format(Check::alpha1::STATE_FIELDS, &state, "All.Pose.Pair.Count"), "-3");
	AssertEqual(format(Check::alpha1::STATE_FIELDS, &state, "All.Pose.Tally"), "0");
	AssertEqual(format(Check::alpha1::STATE_FIELDS, &state, "Pairs[1].Count"), "-6");
	AssertEqual(format(Check::alpha1::STATE_FIELDS, &state, "All.Pose"), "missing");

	const Check::alpha1::Inputs in{};
	AssertEqual(format(Check::alpha1::INPUT_FIELDS, &in, "Seq.CurrentState"), "Start");
	AssertEqual(format(Check::alpha1::INPUT_FIELDS, &in, "Cmd.Gain"), "1");
	AssertEqual(Check::alpha1::STATE_FIELDS.size(), 29u);

	/*
	 * Step 2: Reach fields through their tags, typed, in State and in Inputs alike.
	 */
	AssertEqual(std::string(Check::alpha1::Field::Grid::NAME), "Grid");
	AssertEqual(read<Check::alpha1::Field::Grid>(state)[1][2], 6.0f);
	Assert(read<Check::alpha1::Field::Alpha_Mode>(state) == Check::alpha::Mode::Run);
	AssertEqual(read<Check::alpha1::Field::Cmd_Gain>(in), 1.0f);
}
