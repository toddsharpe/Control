#include "boards/BoostMech.h"
#include "platform/linux/boards/falcon/SimLink.h"

bool falcon::BoostMechBoard::Read(Inputs& in)
{
	return Control::Linux::SimLink::Receive(in);
}

bool falcon::BoostMechBoard::Write(const Outputs& out)
{
	return Control::Linux::SimLink::Send(out);
}
