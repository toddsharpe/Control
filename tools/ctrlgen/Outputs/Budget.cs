using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Ctrlgen;

//The link budget of each service naming a limit: each frame per second as its datagram, IPv4 and UDP headers counted, against a bit/s limit; every sender from a manifest, else each frame once.
public static class Budget
{
	//The bytes of IPv4 and UDP headers each frame's datagram carries beside it, which shared memory carries none of.
	public const int DatagramHeaders = 28;

	//One frame a service carries: what sends it, every how many nanoseconds, its bytes, and the gates it goes only while, or null for none.
	private sealed record Load(string Name, long Period, int Bytes, string Gates)
	{
		public double PerSecond => 1e9 / Period;
	}

	//A limited service's budget: the frames it carries, and what goes on it that the budget lists but does not count.
	private sealed record Block(Service Service, List<Load> Loads, List<(string Name, string Why)> Uncounted);

	//Writes each limited service's budget, every row's columns lined up across the services and any gates last, and adds a line to over for each service past its limit.
	public static string Report(Model model, bool vehicle, List<string> over)
	{
		List<Service> limited = model.Services.Where(i => i.Limit != null).ToList();
		if (limited.Count == 0)
			return "no service names a limit, so there is no link budget to work out; give a service's entry limit: show, or the bits per second it carries at most\n";

		List<Block> blocks = new();
		foreach (Service service in limited)
		{
			Block block = vehicle ? Sent(model, service) : Defined(model, service);
			if (vehicle || block.Loads.Count > 0 || block.Uncounted.Count > 0)
				blocks.Add(block);
		}

		StringBuilder text = new();
		text.Append(vehicle ? "link budget of every frame each physical node sends" : "link budget of each frame once, as one sender sends it; a manifest's counts every sender");
		text.Append($", each as a datagram with its {DatagramHeaders} bytes of IPv4 and UDP headers, a link's own framing not counted, and as if its gates hold\n");
		int width = blocks.SelectMany(i => i.Loads.Select(j => j.Name).Concat(i.Uncounted.Select(j => j.Name))).Append("total").Max(i => i.Length);
		foreach (Block block in blocks)
		{
			Service service = block.Service;
			int headers = service.Shared ? 0 : DatagramHeaders;
			double frames = block.Loads.Sum(i => i.PerSecond);
			double bits = block.Loads.Sum(i => i.PerSecond * (i.Bytes + headers) * 8);
			string limit = service.Limit == 0 ? "show" : $"{service.Limit} bit/s";
			text.Append($"{service.Name}, {service.Endpoint}, limit {limit}\n");

			foreach (Load load in block.Loads)
				text.Append($"  {load.Name.PadRight(width)}  every {Time(load.Period),-7}  {load.Bytes,5} B  {Rate(load.PerSecond),7}  {Bits(load.PerSecond * (load.Bytes + headers) * 8),12}{(load.Gates == null ? "" : $"  while {load.Gates}")}\n");
			foreach ((string name, string why) in block.Uncounted)
				text.Append($"  {name.PadRight(width)}  {why}, not counted\n");

			string share = "";
			if (service.Limit > 0)
			{
				double used = bits / service.Limit.Value;
				share = $"  {used.ToString("P0", CultureInfo.InvariantCulture).Replace(" ", "")} of its limit{(used > 1 ? ", past it" : "")}";
				if (used > 1)
					over.Add($"{service.Name} carries {bits.ToString("F0", CultureInfo.InvariantCulture)} bit/s, past its limit of {service.Limit}");
			}
			text.Append($"  {"total".PadRight(width)}  {"",-13}  {"",7}  {Rate(frames),7}  {Bits(bits),12}{share}\n");
		}

		if (!vehicle)
		{
			List<string> unplaced = model.MessageDefinitions.Where(i => i.Service == null).Select(i => i.Name).ToList();
			if (unplaced.Count > 0)
				text.Append($"not budgeted here, naming no service in their files: {string.Join(", ", unplaced)}\n");
		}
		return text.ToString();
	}

	//What a vehicle's physical nodes put on a service: every frame each sends there, and each console and commands block that goes there.
	private static Block Sent(Model model, Service service)
	{
		List<Load> loads = model.Messages.Where(i => i.Service == service).Select(i => new Load(i.FullName, i.Period, i.FrameSize, Gates(i.Gates.Select(j => j.Path)))).ToList();
		List<(string, string)> uncounted = model.Nodes.Where(i => i.ConsoleService == service).Select(i => ($"{i.Name}'s console", $"a frame of up to {Frame.ConsoleSize} B each cycle it prints"))
			.Concat(model.Nodes.Where(i => i.CommandService == service && i.Commands.Count > 0).Select(i => ($"{i.Name}'s commands", "a frame each time the operator sends one"))).ToList();
		return new Block(service, loads, uncounted);
	}

	//What the files read name a service for, with no manifest in view: each telemetry and share once, and each commands block.
	private static Block Defined(Model model, Service service)
	{
		List<Load> loads = model.MessageDefinitions.Where(i => i.Service == service.Name).Select(i => new Load(i.Name, i.Period, i.FrameSize, Gates(i.Gates))).ToList();
		List<(string, string)> uncounted = model.CommandBlocks.Where(i => i.Service == service.Name).Select(i => ($"commands {i.Name}", "a frame each time the operator sends one")).ToList();
		return new Block(service, loads, uncounted);
	}

	//The gates a frame goes only while, as a row ends with them, or null for none.
	private static string Gates(IEnumerable<string> gates)
	{
		List<string> all = gates.ToList();
		return all.Count == 0 ? null : string.Join(" and ", all);
	}

	//A period in its largest whole unit, as 100 ms.
	private static string Time(long nanoseconds) =>
		nanoseconds % 1_000_000_000 == 0 ? $"{nanoseconds / 1_000_000_000} s"
		: nanoseconds % 1_000_000 == 0 ? $"{nanoseconds / 1_000_000} ms"
		: nanoseconds % 1_000 == 0 ? $"{nanoseconds / 1_000} us"
		: $"{nanoseconds} ns";

	//Frames per second, to a tenth where it is not whole.
	private static string Rate(double perSecond) => (perSecond == System.Math.Floor(perSecond) ? perSecond.ToString("F0", CultureInfo.InvariantCulture) : perSecond.ToString("F1", CultureInfo.InvariantCulture)) + "/s";

	//Bits per second in the unit that keeps them readable.
	private static string Bits(double perSecond) =>
		perSecond >= 1e6 ? $"{(perSecond / 1e6).ToString("F2", CultureInfo.InvariantCulture)} Mbit/s"
		: perSecond >= 1e3 ? $"{(perSecond / 1e3).ToString("F1", CultureInfo.InvariantCulture)} kbit/s"
		: $"{perSecond.ToString("F0", CultureInfo.InvariantCulture)} bit/s";
}
