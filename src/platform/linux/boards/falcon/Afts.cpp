#include "boards/Afts.h"
#include "platform/linux/boards/falcon/SimLink.h"

bool falcon::AftsBoard::Read(Inputs& in)
{
	return Control::Linux::SimLink::Receive(in);
}

bool falcon::AftsBoard::Write(const Outputs& out)
{
	return Control::Linux::SimLink::Send(out);
}
