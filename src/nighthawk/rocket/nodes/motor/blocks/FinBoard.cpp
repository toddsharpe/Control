#include "nighthawk/rocket/nodes/motor/blocks/FinBoard_block.h"
#include "nodes/motor/FinBoard.h"
#include <algorithm>

template <nighthawk::Block::FinBoard::Params>
bool nighthawk::Block::FinBoard::Init(const Inputs&, const Outputs&)
{
	return nighthawk::FinBoard::Init();
}

template <nighthawk::Block::FinBoard::Params param>
void nighthawk::Block::FinBoard::Run(const Inputs& in, const Outputs& out)
{
	// The two fins face each other: one axis turns them opposite ways, roll turns both the same way.
	const bool powered = in.Test || in.Hold || in.Track;
	float a = out.fin.a.position;
	float b = out.fin.b.position;
	if (in.Test)
	{
		a = in.Sweep;
		b = in.Sweep;
	}
	else if (in.Track)
	{
		a = in.Axis + in.Roll;
		b = -in.Axis + in.Roll;
	}
	else if (in.Hold)
	{
		a = 0.0f;
		b = 0.0f;
	}
	a = std::clamp(a, -param.Limit, param.Limit);
	b = std::clamp(b, -param.Limit, param.Limit);
	out.fin.a.target = a;
	out.fin.b.target = b;
	nighthawk::FinBoard::Write({ powered, { a, b } });

	nighthawk::FinBoard::Inputs read = { { out.fin.a.position, out.fin.b.position }, { out.fin.a.current, out.fin.b.current } };
	nighthawk::FinBoard::Read(read);
	out.fin.a.position = read.position[0];
	out.fin.b.position = read.position[1];
	out.fin.a.current = read.current[0];
	out.fin.b.current = read.current[1];
	out.fin.a.error = powered ? a - read.position[0] : 0.0f;
	out.fin.b.error = powered ? b - read.position[1] : 0.0f;
}

#include "nighthawk/rocket/nodes/motor/blocks/instances/FinBoard_block.h"
