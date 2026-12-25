#include "nighthawk/rocket/nodes/pyro/blocks/PyroBoard_block.h"
#include "nodes/pyro/PyroBoard.h"
#include <cstdio>

bool nighthawk::PyroBoard::Init(const Inputs&, const Outputs&)
{
	return nighthawk::pyro_init();
}

void nighthawk::PyroBoard::Run(const Inputs& in, const Outputs& out)
{
	nighthawk::pyro_write({ in.Arm, in.Fire });

	nighthawk::pyro_inputs_t read = { out.igniter.continuity };
	nighthawk::pyro_read(read);

	if (in.Arm && in.Fire && out.igniter.continuity && !read.continuity && !out.igniter.fired)
	{
		out.igniter.fired = true;
		printf("igniter fired\n");
	}
	out.igniter.continuity = read.continuity;
}
