#include "demo/nodes/pyro/blocks/BoardWrite_block.h"
#include "nodes/pyro/Board.h"

bool demo::Block::BoardWrite::Init(const Inputs&, const Outputs&)
{
	/*
	 * Step 1: Drive the board safe before the first cycle, the relay open and the igniter off, whatever it powered up in.
	 */
	demo::Board::Write({ false, false });
	return true;
}

void demo::Block::BoardWrite::Run(const Inputs& in, const Outputs&)
{
	/*
	 * Step 1: Drive the board's hardware with what the node decided.
	 */
	demo::Board::Write({ in.Arm, in.Fire });
}
