#include "nighthawk/rocket/blocks/Mux_block.h"

template <typename T>
bool nighthawk::Block::Mux<T>::Init(const Inputs& in, const Outputs& out)
{
	out.Value = in.Select ? in.Value2 : in.Value1;
	return true;
}

template <typename T>
void nighthawk::Block::Mux<T>::Run(const Inputs& in, const Outputs& out)
{
	out.Value = in.Select ? in.Value2 : in.Value1;
}

#include "nighthawk/rocket/blocks/instances/Mux_block.h"
