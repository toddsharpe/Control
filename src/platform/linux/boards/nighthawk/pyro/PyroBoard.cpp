#include "nodes/pyro/PyroBoard.h"

namespace
{
	bool burnt = false;
}

bool nighthawk::PyroBoard::Init()
{
	return true;
}

bool nighthawk::PyroBoard::Read(Inputs& in)
{
	in.continuity = !burnt;
	return true;
}

bool nighthawk::PyroBoard::Write(const Outputs& out)
{
	if (out.arm && out.fire)
		burnt = true;
	return true;
}
