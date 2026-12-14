#include "demo/nodes/pyro/blocks/BoardRead_block.h"
#include "nodes/pyro/Board.h"

namespace
{
	constexpr float BUS = 7.4f;
}

bool demo::Block::BoardRead::Init(const Inputs&, const Outputs& out)
{
	/*
	 * Step 1: Start the bus at its volts at rest, the first cycle reading the board before any block after it runs.
	 */
	out.board.in.bus = BUS;
	return true;
}

void demo::Block::BoardRead::Run(const Inputs&, const Outputs& out)
{
	/*
	 * Step 1: Read the board's hardware into the node's fields.
	 */
	demo::board_inputs read = { out.board.in.bus, out.board.in.continuity };
	demo::Board::Read(read);
	out.board.in.bus = read.bus;
	out.board.in.continuity = read.continuity;
}
