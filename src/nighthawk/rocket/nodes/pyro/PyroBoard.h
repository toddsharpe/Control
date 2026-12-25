#pragma once

namespace nighthawk
{
	struct pyro_inputs_t
	{
		bool continuity;
	};

	struct pyro_outputs_t
	{
		bool arm;
		bool fire;
	};

	bool pyro_init();

	bool pyro_read(pyro_inputs_t& in);

	bool pyro_write(const pyro_outputs_t& out);
}
