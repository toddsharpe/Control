#pragma once

#include <cstdio>

#define RET_IF_NOT(cond, val) \
	do \
	{ \
		if (!(cond)) \
		{ \
			printf("Error: %s:%d: %s\n", __FILE__, __LINE__, #cond); \
			return (val); \
		} \
	} while (0)
