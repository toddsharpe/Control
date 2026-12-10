#include "demo/calc/BoardRead.h"
#include "nodes/pyro/Board.h"

void Demo::Calc::BoardRead::Run(const Outputs& out, const Control::cycle_t&)
{
	/*
	 * Step 1: Read the board's hardware into the node's fields.
	 */
	Demo::Board::Read(out.Board.In);
}
