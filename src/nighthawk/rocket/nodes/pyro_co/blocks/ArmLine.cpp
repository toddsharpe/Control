#include "nighthawk/nodes/pyro_co/blocks/ArmLine_block.h"
#include "nodes/pyro_co/ArmBoard.h"

bool nighthawk::Block::ArmLine::Init(const Inputs&, const Outputs&)
{
	return nighthawk::ArmBoard::Init();
}

void nighthawk::Block::ArmLine::Run(const Inputs& in, const Outputs&)
{
	nighthawk::ArmBoard::Write(in.Arm);
}
