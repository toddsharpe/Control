#include "boards/Fin.h"
#include "platform/linux/boards/falcon/SimLink.h"

bool falcon::FinBoard::Read(Inputs& in)
{
	return Control::Linux::SimLink::Receive(in);
}

bool falcon::FinBoard::Write(const Outputs& out)
{
	return Control::Linux::SimLink::Send(out);
}
