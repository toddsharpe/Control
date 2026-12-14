#include "boards/Pad.h"
#include "platform/linux/boards/falcon/SimLink.h"

bool falcon::PadBoard::Read(Inputs& in)
{
	return Control::Linux::SimLink::Receive(in);
}

bool falcon::PadBoard::Write(const Outputs& out)
{
	return Control::Linux::SimLink::Send(out);
}
