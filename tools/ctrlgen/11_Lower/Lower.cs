using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ctrlgen.Lower;
using B = ctrlgen.BuildModel;
using C = ctrlgen.CreateBlocks;
using D = ctrlgen.FindDeps;
using E = ctrlgen.EvalExpressions;
using G = ctrlgen.GatherTypes;

namespace ctrlgen.Phases
{
	public static class Lower
	{
		public static readonly string[] Alone = ["svc", "const", "type", "enum", "telem", "share", FindDeps.Block];

		public static Code Run(B.Vehicle vehicle, D.Files files, string ns) => new Lowerer(vehicle, files, ns).Run();

		public static string Refusal(D.File file, string service) => file.Kind switch
		{
			"share" when service == null => $"{file.Name} rides a service named for its two ends, which says whether it goes by socket or through shared memory; name one with --service, as --service <sender>_to_<receiver>",
			_ when service != null && file.Kind != "share" => $"--service names the service a share file rides when it renders alone, and this is not a share",
			_ when file.Kind == FindDeps.Manifest || Alone.Contains(file.Kind) => null,
			"devices" => "a device list renders nothing of its own; the telemetry or share that includes it renders its devices",
			"node" or "task" => $"a {file.Kind} renders as part of its vehicle; give ctrlgen the manifest",
			"sm" => $"machine {file.Name} reads fields whose types its node gives and counts its times in its node's cycles, so for now it renders as part of its vehicle; give ctrlgen the manifest",
			"alarms" => $"{file.Name} compares fields whose types its node gives, so for now it renders as part of its vehicle; give ctrlgen the manifest",
			_ => "a command set renders nothing of its own; one block of the runtime takes every node's commands, and each node that lists the set puts its commands in its own table"
		};

		public static string Header(D.File file, string ns) => $"{ns}/{file.Within[..^".yaml".Length]}.h";

		public static string Instances(D.File file, string ns)
		{
			string header = Header(file, ns);
			int name = header.LastIndexOf('/');
			return $"{header[..name]}/instances{header[name..]}";
		}
	}

	internal sealed partial class Lowerer
	{
		private readonly List<Unit> _units = [];

		public Code Run()
		{
			foreach (D.File file in files.ByPath.Values)
			{
				switch (file.Kind)
				{
					case "svc":
						Services(file);
						break;
					case "const":
						Constants(file);
						break;
					case "type":
						Typedefs(file);
						break;
					case "enum":
						Enum(file);
						break;
				}
			}
			foreach (IGrouping<(string File, string Owner), G.EnumType> owned in vehicle.Enums.Where(i => i.Owner != null).GroupBy(i => (i.File, i.Owner)))
				_units.Add(new Unit(Header(files.ByPath[owned.Key.File]), true, [], ["cstdint"], [new Braces($"namespace {ns}::{owned.Key.Owner}", Enums(owned))]));
			foreach (E.BlockDefinition definition in vehicle.Definitions)
				Definition(definition);
			foreach (C.Message message in vehicle.Messages)
				Message(message);
			foreach (B.Node node in vehicle.Nodes)
			{
				Node(node, null);
				foreach (B.Node task in node.Tasks)
					Node(task, node);
			}
			return new Code(_units);
		}

		private string Header(D.File file) => Lower.Header(file, ns);

		private string Space(D.File file) => file.Owner == null ? ns : $"{ns}::{file.Owner}";

		private static List<Item> Enums(IEnumerable<G.EnumType> enums)
		{
			List<Item> items = [];
			foreach (G.EnumType type in enums)
			{
				if (items.Count > 0)
					items.Add(Gap);
				items.Add(new Braces($"enum class {type.Name} : uint32_t", type.Members.Select((m, i) => (Item)L(i + 1 < type.Members.Count ? $"{m}," : m)).ToList(), ";"));
			}
			return items;
		}

		private void Services(D.File file)
		{
			List<E.Service> services = vehicle.Services.Where(i => i.At.File == file.Path).ToList();
			List<Item> body = services.Select(i => (Item)L(i.Shared
				? $"inline constexpr char {i.Name}[] = \"{ns}.{i.Name}\";"
				: $"inline constexpr Net::endpoint_t {i.Name} = {Endpoint(i)};")).ToList();
			_units.Add(new Unit(Header(file), true, services.Any(i => !i.Shared) ? ["runtime/Net.h"] : [], [], [new Braces($"namespace {ns}::Service", body)]));
		}

		private void Constants(D.File file)
		{
			List<Item> body = [];
			foreach (E.Constant constant in vehicle.Constants.Where(i => i.File == file.Path))
			{
				E.DataType type = constant.Value switch
				{
					bool => E.DataType.Bool,
					double => E.DataType.Of(E.Primitive.F64),
					BigInteger whole when whole >= long.MinValue && whole <= long.MaxValue => E.DataType.I64,
					BigInteger whole when whole >= 0 && whole <= ulong.MaxValue => E.DataType.Of(E.Primitive.U64),
					_ => null
				};
				if (type != null)
					body.Add(L($"inline constexpr {Type(type)} {constant.Name} = {Literal(constant.Value, type)};"));
			}
			_units.Add(new Unit(Header(file), true, [], ["cstdint"], [new Braces($"namespace {ns}::Constant", body)]));
		}

		private void Typedefs(D.File file)
		{
			List<E.Typedef> typedefs = vehicle.Typedefs.Where(i => i.File == file.Path).ToList();
			List<Item> body = typedefs.Select(i => (Item)L($"using {i.Name} = {Type(i.Target)};")).ToList();
			_units.Add(new Unit(Header(file), true, Sorted(TypeIncludes(typedefs.Select(i => i.Target)).Where(i => i != Header(file))), ["cstdint"], [new Braces($"namespace {ns}", body)]));
		}

		private void Enum(D.File file) =>
			_units.Add(new Unit(Header(file), true, [], ["cstdint"], [new Braces($"namespace {ns}", Enums(vehicle.Enums.Where(i => i.Owner == null && i.File == file.Path)))]));

		private List<Item> Signatures(string template)
		{
			List<Item> items = [];
			if (template != null)
				items.Add(L(template));
			items.Add(L("static bool Init(const Inputs& in, const Outputs& out);"));
			items.Add(Gap);
			if (template != null)
				items.Add(L(template));
			items.Add(L("static void Run(const Inputs& in, const Outputs& out);"));
			return items;
		}

		private List<Item> Views(IEnumerable<(string Local, E.DataType Type)> inputs, IEnumerable<(string Local, E.DataType Type)> outputs)
		{
			Tree read = new();
			foreach ((string local, E.DataType type) in inputs)
				read.Add(local, Reference(type, local.Split('.')[^1], true));
			Tree written = new();
			foreach ((string local, E.DataType type) in outputs)
				written.Add(local, Reference(type, local.Split('.')[^1], false));
			return [new Braces("struct Inputs", Struct(read), ";"), Gap, new Braces("struct Outputs", Struct(written), ";"), Gap];
		}

		private static IEnumerable<(string Local, E.DataType Type)> Ports(IEnumerable<B.Binding> bindings) => bindings.Select(i => (i.Local, i.Type));

		private string Params(E.BlockInstance instance) =>
			$"::{ns}::Block::{instance.Resolved.Name}::Params{{ {string.Join(", ", instance.Resolved.Params.Select((p, i) => Literal(instance.Params[i], p.Type)))} }}";

		private void Definition(E.BlockDefinition definition)
		{
			string name = definition.Name;
			List<Item> body = Views(definition.Inputs.Select(i => (i.Name, i.Type)), definition.Outputs.Concat(definition.State).Select(i => (i.Name, i.Type)));
			if (definition.Params.Count > 0)
			{
				body.Add(new Braces("struct Params", definition.Params.Select(i => (Item)L(Member(i.Type, i.Name))).ToList(), ";"));
				body.Add(Gap);
			}
			body.AddRange(Signatures(definition.Params.Count > 0 ? "template <Params param>" : null));
			List<E.DataType> types = definition.Params.Select(i => i.Type).Concat(definition.Inputs.Select(i => i.Type)).Concat(definition.Outputs.Select(i => i.Type)).Concat(definition.State.Select(i => i.Type)).ToList();
			List<string> includes = TypeIncludes(types).ToList();
			if (definition.Inputs.Any(i => i.Type.IsList))
				includes.Add("runtime/List.h");
			List<Item> declared = definition.Types.Count == 0 ? [] : [L($"template <{string.Join(", ", definition.Types.Select(i => $"typename {i}"))}>")];
			declared.Add(new Braces($"struct {name}", body, ";"));
			D.File file = files.ByPath[definition.File];
			_units.Add(new Unit(Header(file), true, Sorted(includes), ["cstdint"], [new Braces($"namespace {ns}::Block", declared)]));

			if (definition.Types.Count > 0)
			{
				List<List<E.DataType>> given = vehicle.Nodes.SelectMany(i => i.Tasks.Prepend(i)).SelectMany(i => i.Blocks).Select(i => i.Source switch
				{
					C.MuxBlock m when m.Definition == definition => [m.Type],
					C.DefinedBlock c when c.Instance.Definition == definition => c.Instance.Arguments,
					_ => null
				}).Where(i => i != null).ToList();
				List<Item> each = given.Select(i => string.Join(", ", i.Select(j => Type(j with { Alias = null })))).Distinct().Select(i => (Item)L($"template struct ::{ns}::Block::{name}<{i}>;")).ToList();
				_units.Add(new Unit(Lower.Instances(file, ns), true, Sorted([Header(file), .. TypeIncludes(given.SelectMany(i => i))]), [], [new Braces($"namespace {ns}::Block", each)]));
				return;
			}
			if (definition.Params.Count == 0)
				return;
			string scope = $"::{ns}::Block::{name}";
			List<string> sets = vehicle.Nodes.SelectMany(i => i.Tasks.Prepend(i)).SelectMany(i => i.Blocks)
				.Select(i => i.Source is C.DefinedBlock c && c.Instance.Definition == definition ? Params(c.Instance) : null).Where(i => i != null).Distinct().ToList();
			List<Item> instances = [];
			foreach (string set in sets)
			{
				instances.Add(L($"template bool {scope}::Init<{set}>(const {scope}::Inputs&, const {scope}::Outputs&);"));
				instances.Add(L($"template void {scope}::Run<{set}>(const {scope}::Inputs&, const {scope}::Outputs&);"));
			}
			_units.Add(new Unit(Lower.Instances(file, ns), true, [Header(file)], [], [new Braces($"namespace {ns}::Block", instances)]));
		}
	}
}
