#include "falcon/blocks/Mux_block.h"

template <typename T>
bool falcon::Block::Mux<T>::Init(const Inputs& in, const Outputs& out)
{
	out.Value = in.Select ? in.Value2 : in.Value1;
	return true;
}

template <typename T>
void falcon::Block::Mux<T>::Run(const Inputs& in, const Outputs& out)
{
	out.Value = in.Select ? in.Value2 : in.Value1;
}

#include "falcon/blocks/instances/Mux_block.h"
