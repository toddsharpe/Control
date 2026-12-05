#include "Asserts.h"
#include <cstdio>

void WireTests();
void FrameTests();
void CommandTests();
void FieldTests();
void MachineTests();
void NodeTests();
void RoundTripTests();

int main()
{
	WireTests();
	FrameTests();
	CommandTests();
	FieldTests();
	MachineTests();
	NodeTests();
	RoundTripTests();

	printf("tests: %d checks, %d failed\n", tests::checks, tests::failures);
	return tests::failures == 0 ? 0 : 1;
}
