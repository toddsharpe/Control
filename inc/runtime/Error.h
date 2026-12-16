#pragma once

#include "runtime/Print.h"

#define RET_IF_NOT(cond, val) \
	do \
	{ \
		if (!(cond)) \
		{ \
			::Control::Print("Error: %s:%d: %s\n", __FILE__, __LINE__, #cond); \
			return (val); \
		} \
	} while (0)
