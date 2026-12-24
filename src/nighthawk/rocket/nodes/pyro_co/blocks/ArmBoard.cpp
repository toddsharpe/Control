#include "nighthawk/rocket/nodes/pyro_co/blocks/ArmBoard_block.h"
#include "nodes/pyro_co/ArmBoard.h"

bool nighthawk::Block::ArmBoard::Init(const Inputs&, const Outputs&)
{
	return nighthawk::ArmBoard::Init();
}

void nighthawk::Block::ArmBoard::Run(const Inputs& in, const Outputs&)
{
	nighthawk::ArmBoard::Write(in.Arm);
}
