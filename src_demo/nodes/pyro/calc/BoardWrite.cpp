#include "demo/calc/BoardWrite.h"
#include "nodes/pyro/Board.h"

void demo::Calc::BoardWrite::Init(const Inputs&)
{
	/*
	 * Step 1: Drive the board safe before the first cycle, the relay open and the igniter off, whatever it powered up in.
	 */
	demo::Board::Write({ false, false });
}

void demo::Calc::BoardWrite::Run(const Inputs& in, const Control::cycle_t&)
{
	/*
	 * Step 1: Drive the board's hardware with what the node decided.
	 */
	demo::Board::Write({ in.Arm, in.Fire });
}
