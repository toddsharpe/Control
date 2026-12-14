#include "falcon/blocks/engine/EngineRead_block.h"
#include "boards/Engine.h"

bool falcon::Block::EngineRead::Init(const Inputs&, const Outputs&)
{
	return true;
}

void falcon::Block::EngineRead::Run(const Inputs&, const Outputs& out)
{
	falcon::EngineBoard::Inputs read;
	if (!falcon::EngineBoard::Read(read))
		return;

	out.chamber.pressure = read.pressure;
	out.gimbal.position = read.gimbal;
}
