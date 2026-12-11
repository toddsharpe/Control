#include "runtime/Board.h"
#include "nodes/pyro/Board.h"

bool demo::Board::Read(board_inputs&)
{
	return false;
}

bool demo::Board::Write(const board_outputs&)
{
	return false;
}

void Control::Board::PreCycle()
{
}

void Control::Board::PostCycle()
{
}
