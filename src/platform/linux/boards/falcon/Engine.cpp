#include "boards/Engine.h"
#include "platform/linux/boards/falcon/SimLink.h"

bool falcon::EngineBoard::Read(Inputs& in)
{
	return Control::Linux::SimLink::Receive(in);
}

bool falcon::EngineBoard::Write(const Outputs& out)
{
	return Control::Linux::SimLink::Send(out);
}
