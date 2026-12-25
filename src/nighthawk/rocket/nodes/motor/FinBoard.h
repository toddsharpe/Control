#pragma once

namespace nighthawk
{
	struct fin_inputs_t
	{
		float position[2];
		float current[2];
	};

	struct fin_outputs_t
	{
		bool powered;
		float target[2];
	};

	bool fin_init();

	bool fin_read(fin_inputs_t& in);

	bool fin_write(const fin_outputs_t& out);
}
