# What the flight computer and the pyro board tell each other.
message Status fc -> pyro 50Hz
	Flight.CurrentState
	Baro.Altitude

message Status pyro -> fc 10Hz
	Seq.CurrentState
	Channel0.Fired
	Channel1.Fired
