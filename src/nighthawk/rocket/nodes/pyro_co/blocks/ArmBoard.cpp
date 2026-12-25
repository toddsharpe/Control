#include "nighthawk/rocket/nodes/pyro_co/blocks/ArmBoard_block.h"
#include "nodes/pyro_co/ArmBoard.h"

bool nighthawk::ArmBoard::Init(const Inputs&, const Outputs&)
{
	return nighthawk::arm_init();
}

void nighthawk::ArmBoard::Run(const Inputs& in, const Outputs&)
{
	nighthawk::arm_write(in.Arm);
}
