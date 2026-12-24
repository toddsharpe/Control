#include "nighthawk/rocket/nodes/pyro/blocks/PyroBoard_block.h"
#include "nodes/pyro/PyroBoard.h"
#include <cstdio>

bool nighthawk::Block::PyroBoard::Init(const Inputs&, const Outputs&)
{
	return nighthawk::PyroBoard::Init();
}

void nighthawk::Block::PyroBoard::Run(const Inputs& in, const Outputs& out)
{
	nighthawk::PyroBoard::Write({ in.Arm, in.Fire });

	nighthawk::PyroBoard::Inputs read = { out.igniter.continuity };
	nighthawk::PyroBoard::Read(read);

	if (in.Arm && in.Fire && out.igniter.continuity && !read.continuity && !out.igniter.fired)
	{
		out.igniter.fired = true;
		printf("igniter fired\n");
	}
	out.igniter.continuity = read.continuity;
}
