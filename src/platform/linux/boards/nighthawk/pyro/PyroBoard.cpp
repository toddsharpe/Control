#include "nodes/pyro/PyroBoard.h"

namespace
{
	bool burnt = false;
}

bool nighthawk::pyro_init()
{
	return true;
}

bool nighthawk::pyro_read(pyro_inputs_t& in)
{
	in.continuity = !burnt;
	return true;
}

bool nighthawk::pyro_write(const pyro_outputs_t& out)
{
	if (out.arm && out.fire)
		burnt = true;
	return true;
}
