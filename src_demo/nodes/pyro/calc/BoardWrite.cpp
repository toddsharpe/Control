#include "demo/calc/BoardWrite.h"
#include "nodes/pyro/Board.h"

void Demo::Calc::BoardWrite::Init(const Inputs&)
{
	/*
	 * Step 1: Drive the board safe before the first cycle, the relay open and the igniter off, whatever it powered up in.
	 */
	Demo::Board::Write({ false, false });
}

void Demo::Calc::BoardWrite::Run(const Inputs& in, const Control::cycle_t&)
{
	/*
	 * Step 1: Drive the board's hardware with what the node decided.
	 */
	Demo::Board::Write({ in.Arm, in.Fire });
}
