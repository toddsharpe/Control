#include "falcon/blocks/engine/EngineWrite_block.h"
#include "boards/Engine.h"

bool falcon::Block::EngineWrite::Init(const Inputs&, const Outputs&)
{
	falcon::EngineBoard::Write({});
	return true;
}

void falcon::Block::EngineWrite::Run(const Inputs& in, const Outputs&)
{
	falcon::EngineBoard::Write({ in.Valve, in.Igniter, in.Throttle, in.Gimbal });
}
