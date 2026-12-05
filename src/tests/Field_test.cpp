#include "Asserts.h"
#include "check/Model.h"
#include "control/Field.h"
#include <string>

namespace
{
	/**
	 * Formats the field a table names, as a ground tool walking fields would.
	 */
	template <size_t N>
	std::string format(const std::array<control::field_t, N>& fields, const void* const record, const std::string& name)
	{
		for (const control::field_t& field : fields)
		{
			if (name == field.name)
			{
				char text[128];
				control::Format(field, record, text, sizeof(text));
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
	 * Step 1: Format every shape of field from the generated table, by name.
	 */
	const check::alpha::State state{};
	AssertEqual(format(check::alpha::STATE_FIELDS, &state, "All.B"), "true");
	AssertEqual(format(check::alpha::STATE_FIELDS, &state, "All.U64"), "18446744073709551615");
	AssertEqual(format(check::alpha::STATE_FIELDS, &state, "All.I64"), "-9223372036854775808");
	AssertEqual(format(check::alpha::STATE_FIELDS, &state, "All.I32"), "-2147483648");
	AssertEqual(format(check::alpha::STATE_FIELDS, &state, "All.F64"), "-0.25");
	AssertEqual(format(check::alpha::STATE_FIELDS, &state, "All.Mode"), "Run");
	AssertEqual(format(check::alpha::STATE_FIELDS, &state, "Grid"), "[1, 2, 3, 4, 5, 6]");
	AssertEqual(format(check::alpha::STATE_FIELDS, &state, "Modes"), "[Halt, Idle]");
	AssertEqual(format(check::alpha::STATE_FIELDS, &state, "Ramp"), "[9, 9, 9, 9]");

	const check::alpha::Inputs in{};
	AssertEqual(format(check::alpha::INPUT_FIELDS, &in, "Seq.CurrentState"), "Start");
	AssertEqual(format(check::alpha::INPUT_FIELDS, &in, "Cmd.Gain"), "1");
	AssertEqual(check::alpha::STATE_FIELDS.size(), 17u);

	/*
	 * Step 2: Reach fields through their tags, typed, in State and in Inputs alike.
	 */
	AssertEqual(std::string(check::alpha::field::Grid::NAME), "Grid");
	AssertEqual(read<check::alpha::field::Grid>(state)[1][2], 6.0f);
	Assert(read<check::alpha::field::All_Mode>(state) == check::alpha::Mode::Run);
	AssertEqual(read<check::alpha::field::Cmd_Gain>(in), 1.0f);
}
