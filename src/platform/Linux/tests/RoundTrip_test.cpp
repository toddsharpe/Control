#include "Asserts.h"
#include "check/RoundTrip.h"
#include "demo/RoundTrip.h"

void RoundTripTests()
{
	/*
	 * Step 1: Pack every message and command of both models from values unlike their defaults, and receive each one intact.
	 */
	AssertEqual(Check::RoundTrip(), 0);
	AssertEqual(Demo::RoundTrip(), 0);
}
