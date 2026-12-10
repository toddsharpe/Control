#include "demo/calc/BoardRead.h"
#include "nodes/pyro/Board.h"

void demo::Calc::BoardRead::Run(const Outputs& out, const Control::cycle_t&)
{
	/*
	 * Step 1: Read the board's hardware into the node's fields.
	 */
	demo::Board::Read(out.board.in);
}
