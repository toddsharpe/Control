#include "boards/Gnc.h"
#include "platform/linux/boards/falcon/SimLink.h"

bool falcon::GncBoard::Read(Inputs& in)
{
	return Control::Linux::SimLink::Receive(in);
}

bool falcon::GncBoard::Write(const Outputs& out)
{
	return Control::Linux::SimLink::Send(out);
}
