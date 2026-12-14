#include "boards/UpperMech.h"
#include "platform/linux/boards/falcon/SimLink.h"

bool falcon::UpperMechBoard::Read(Inputs& in)
{
	return Control::Linux::SimLink::Receive(in);
}

bool falcon::UpperMechBoard::Write(const Outputs& out)
{
	return Control::Linux::SimLink::Send(out);
}
