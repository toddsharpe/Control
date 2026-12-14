#include "falcon/blocks/Pick_block.h"

template <typename T>
bool falcon::Block::Pick<T>::Init(const Inputs& in, const Outputs& out)
{
	out.Out = in.In;
	return true;
}

template <typename T>
void falcon::Block::Pick<T>::Run(const Inputs& in, const Outputs& out)
{
	out.Out = in.In;
}

#include "falcon/blocks/instances/Pick_block.h"
