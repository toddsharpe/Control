#include "Asserts.h"
#include "check/RoundTrip.h"
#include "demo/RoundTrip.h"

void RoundTripTests()
{
	/*
	 * Step 1: Pack every message and command of both models from values unlike their defaults, and receive each one intact.
	 */
	AssertEqual(check::RoundTrips::Run(), 0);
	AssertEqual(demo::RoundTrips::Run(), 0);
}
