using System.Collections.Generic;
using System.Globalization;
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
		public static readonly string[] Alone = ["svc", "const", "type", "enum", "telem", "share", FindDeps.Block, "alarms", "sm", "commands"];

		public static Code Run(B.Vehicle vehicle, D.Files files, string ns, Side? side) => new Lowerer(vehicle, files, ns, side).Run();

		public static string Refusal(D.File file, string service, Side? side) => file.Kind switch
		{
			"share" when service == null => $"{file.Name} rides a service named for its two ends, which says whether it goes by socket or through shared memory; name one with --service, as --service <sender>_to_<receiver>",
			_ when service != null && file.Kind != "share" => $"--service names the service a share file rides when it renders alone, and this is not a share",
			_ when side != null && file.Kind != "share" => $"--side names the end of a share file it renders alone, and this is not a share",
			_ when file.Kind == FindDeps.Manifest || Alone.Contains(file.Kind) => null,
			"devices" => "a device list renders nothing of its own; the telemetry or share that includes it renders its devices",
			_ => $"a {file.Kind} renders as part of its vehicle; give ctrlgen the manifest"
		};

		public const string IsValid = "is_valid";

		public const string ToStr = "to_str";

		public const string Noop = "NOOP";

		public const string Service = "SERVICE";

		public const string Hash = "Hash";

		public const string Frame = "Frame";


		public static readonly string[] Declared = ["Node", "PERIOD", "State", "Views", "tasks_t"];

		public static readonly string[] Members = ["state", "views", "Init", "Dispatch"];

		public static string Last(string name) => $"last_{name}";

		public static string Typed(string name) => $"{name}_t";

		public static string Root(D.Files files, string ns) => files.Folder == null ? ns : $"{ns}/{files.Folder}";

		public static string Place(string path, string root) => path.StartsWith(root + "/", System.StringComparison.Ordinal) ? path : $"{root}/{path}";

		public static string Header(D.File file, string ns) => $"{ns}/{file.Within[..^".yaml".Length]}.h";

		public static string Header(D.File file, string ns, Side? side) => side == null ? Header(file, ns) : $"{ns}/{file.Within[..^".yaml".Length]}_{side.Value.ToString().ToLowerInvariant()}.h";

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
			foreach (IGrouping<(string File, string Owner), G.EnumType> owned in vehicle.Enums.Where(i => i.Owner != null && files.ByPath[i.File].Kind != "sm").GroupBy(i => (i.File, i.Owner)))
				_units.Add(new Unit(Header(files.ByPath[owned.Key.File]), true, [], ["cstdint", "string_view"], [new Namespace(N(ns), Enums(owned))]));
			foreach (E.BlockDefinition definition in vehicle.Definitions)
				Definition(definition);
			foreach (IGrouping<string, C.Message> messages in vehicle.Messages.GroupBy(i => i.File))
				Message(messages.ToList());
			foreach (E.AlarmSet set in vehicle.Alarms)
				Alarms(set);
			foreach (E.Machine machine in vehicle.Machines)
				Machine(machine);
			if (files.Manifest == null)
			{
				foreach (E.CommandSet set in vehicle.CommandSets)
					CommandSet(set);
			}
			foreach (B.Node node in vehicle.Nodes)
			{
				Node(node, null);
				foreach (B.Node task in node.Tasks)
					Node(task, node);
			}
			return new Code(_units, ns);
		}

		private string Root => Lower.Root(files, ns);

		private string Header(D.File file) => Lower.Header(file, ns);

		private static List<Item> Enums(IEnumerable<G.EnumType> enums)
		{
			List<Item> items = [];
			foreach (G.EnumType type in enums)
			{
				if (items.Count > 0)
					items.Add(Gap);
				Name name = N(Lower.Typed(type.Name));
				Ident value = Id("value");
				Type number = new Primitive(E.Primitive.U32);
				List<Param> given = [new Param(new Const(Of(name)), "value")];
				items.Add(new Enum(Lower.Typed(type.Name), number, [.. type.Members, Lower.Last(type.Name)]));
				items.Add(Gap);
				items.Add(new Function(Spec.Inline | Spec.Constexpr, new Primitive(E.Primitive.Bool), N(Lower.IsValid), given,
					[new Return(new Binary(Op.Less, new Cast(number, value), new Cast(number, Id(Then(name, Lower.Last(type.Name))))))]));
				items.Add(Gap);
				items.Add(new Function(Spec.Inline | Spec.Constexpr, Of("std", "string_view"), N(Lower.ToStr), given,
					[new Switch(value, [.. type.Members.Select(i => new Case(Id(Then(name, i)), [new Return(new Text(i))])), new Case(null, [new Return(new Text(""))])])]));
			}
			return items;
		}

		private void Services(D.File file)
		{
			List<E.Service> services = vehicle.Services.Where(i => i.At.File == file.Path).ToList();
			List<Item> body = services.Select(i => (Item)(i.Local
				? new Variable(Spec.Inline | Spec.Constexpr, new Array(Of("char"), []), N(i.Name), new Text($"{ns}.{i.Name}"))
				: new Variable(Spec.Inline | Spec.Constexpr, Of("Net", "endpoint_t"), N(i.Name), Endpoint(i)))).ToList();
			_units.Add(new Unit(Header(file), true, services.Any(i => !i.Local) ? [CtrlRt.Header("Net.h")] : [], [], [new Namespace(N(ns), body)]));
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
					body.Add(new Variable(Spec.Inline | Spec.Constexpr, TypeOf(type), N(constant.Name), Literal(constant.Value, type)));
			}
			_units.Add(new Unit(Header(file), true, [], ["cstdint"], [new Namespace(N(ns, file.Name), body)]));
		}

		private void Typedefs(D.File file)
		{
			List<E.Typedef> typedefs = vehicle.Typedefs.Where(i => i.File == file.Path).ToList();
			List<Item> body = typedefs.Select(i => (Item)new Alias(i.Name, TypeOf(i.Target))).ToList();
			_units.Add(new Unit(Header(file), true, Sorted(TypeIncludes(typedefs.Select(i => i.Target)).Where(i => i != Header(file))), ["cstdint"], [new Namespace(N(ns), body)]));
		}

		private void Enum(D.File file) =>
			_units.Add(new Unit(Header(file), true, [], ["cstdint", "string_view"], [new Namespace(N(ns), Enums(vehicle.Enums.Where(i => i.Owner == null && i.File == file.Path)))]));

		private static List<Item> Signatures(List<string> types, Param param)
		{
			List<Arg> own = types?.Select(i => (Arg)Of(i)).ToList();
			Param View(string part, string name) => new(new Ref(new Const(Of(new Name([new Part(part, own)])))), name);
			List<Param> template = [.. (types ?? []).Select(i => new Param(null, i)), .. param == null ? [] : (Param[])[param]];
			return
			[
				new Function(Spec.None, new Primitive(E.Primitive.Bool), N("Init"), [View("Inputs", "in"), View("Outputs", "out")], null, template.Count > 0 ? template : null),
				Gap,
				new Function(Spec.None, Of("void"), N("Run"), [View("Inputs", "in"), View("Outputs", "out")], null, template.Count > 0 ? template : null)
			];
		}

		private List<Item> Views(IEnumerable<(string Local, E.DataType Type)> inputs, IEnumerable<(string Local, E.DataType Type)> outputs, List<string> types = null)
		{
			Tree<Item> read = new();
			foreach ((string local, E.DataType type) in inputs)
				read.Add(local, Reference(type, local.Split('.')[^1], true));
			Tree<Item> written = new();
			foreach ((string local, E.DataType type) in outputs)
				written.Add(local, Reference(type, local.Split('.')[^1], false));
			return [.. Listing(inputs.Select(i => (i.Local, i.Type.ToString()))), new Struct("Inputs", Members(read.Sorted()), types), Gap, .. Listing(outputs.Select(i => (i.Local, i.Type.ToString()))), new Struct("Outputs", Members(written.Sorted()), types), Gap];
		}

		private static IEnumerable<(string Local, E.DataType Type)> Ports(IEnumerable<B.Binding> bindings) => bindings.Select(i => (i.Local, i.Type));

		private List<Arg> Given(IEnumerable<E.DataType> types) => types.Select(i => (Arg)TypeOf(i)).ToList() is { Count: > 0 } given ? given : null;

		private Init Params(E.BlockInstance instance) =>
			new(Of(Ns(instance.Resolved.Name, "Params")), [.. instance.Resolved.Params.Select((p, i) => (p, i)).OrderBy(i => i.p.Name, Alphabetical).Select(i => Literal(instance.Params[i.i], i.p.Type))]);

		private static string Key(E.BlockInstance instance) =>
			string.Join("|", instance.Params.Select(i => string.Join(",", i.Elements.Select(j => j is E.Service service ? service.Name : System.Convert.ToString(j, CultureInfo.InvariantCulture)))));

		private void Definition(E.BlockDefinition definition)
		{
			string name = definition.Name;
			List<string> types = definition.Types.Count > 0 ? definition.Types : null;
			List<Item> body = Views(definition.Inputs.Select(i => (i.Name, i.Type)), definition.Outputs.Concat(definition.State).Select(i => (i.Name, i.Type)), types);
			Param param = null;
			if (definition.Params.Count > 0)
			{
				body.Add(new Struct("Params", definition.Params.OrderBy(i => i.Name, Alphabetical).Select(i => (Item)Field(i.Type, i.Name)).ToList()));
				body.Add(Gap);
				param = new Param(Of("Params"), "param");
			}
			body.AddRange(Signatures(types, param));
			List<E.DataType> all = definition.Params.Select(i => i.Type).Concat(definition.Inputs.Select(i => i.Type)).Concat(definition.Outputs.Select(i => i.Type)).Concat(definition.State.Select(i => i.Type)).ToList();
			List<string> includes = TypeIncludes(all).ToList();
			if (definition.Inputs.Any(i => i.Type.IsList))
				includes.Add(CtrlRt.Header("List.h"));
			D.File file = files.ByPath[definition.File];
			_units.Add(new Unit(Header(file), true, Sorted(includes), ["cstdint"], [Space(name, body)]));

			if (types == null && param == null)
				return;
			List<(List<E.DataType> Types, Init Params, string Key)> uses = vehicle.Nodes.SelectMany(i => i.Tasks.Prepend(i)).SelectMany(i => i.Blocks).Select(i => i.Source switch
			{
				C.MuxBlock m when m.Definition == definition => ([m.Type with { Alias = null }], null, $"{m.Type with { Alias = null }}|"),
				C.DefinedBlock c when c.Instance.Definition == definition => (c.Instance.Arguments.Select(j => j with { Alias = null }).ToList(), param == null ? null : Params(c.Instance),
					string.Join(", ", c.Instance.Arguments.Select(j => (j with { Alias = null }).ToString())) + "|" + Key(c.Instance)),
				_ => (null, null, null)
			}).Where(i => i.Item3 != null).DistinctBy(i => i.Item3).ToList();
			Name scope = Ns(name);
			List<Item> instances = [];
			foreach ((List<E.DataType> given, Init set, string _) in uses)
			{
				List<Arg> arguments = Given(given);
				List<Param> views = [new Param(new Ref(new Const(Of(Then(scope, new Part("Inputs", arguments)))))), new Param(new Ref(new Const(Of(Then(scope, new Part("Outputs", arguments))))))];
				List<Arg> template = Joined(arguments, set == null ? null : [set]);
				instances.Add(new FunctionInstance(new Function(Spec.None, new Primitive(E.Primitive.Bool), Then(scope, new Part("Init", template)), views)));
				instances.Add(new FunctionInstance(new Function(Spec.None, Of("void"), Then(scope, new Part("Run", template)), views)));
			}
			_units.Add(new Unit(Lower.Instances(file, ns), true, Sorted([Header(file), .. TypeIncludes(uses.SelectMany(i => i.Types))]), [], [new Namespace(N(ns), instances)]));
		}
	}
}
