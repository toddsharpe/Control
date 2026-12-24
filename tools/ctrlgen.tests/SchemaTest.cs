using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Reader = ctrlgen.Phases.ParseConfig.Reader;
using Yaml = ctrlgen.ParseConfig.Yaml;

namespace ctrlgen.tests
{
	[TestClass]
	public class SchemaTest
	{
		private const string Enums = "enums:\n  - name: E\n    zz: 1\n";
		private const string Dispatch = "share_rx:\n  - { node: b1, share: s, zz: 1 }\ndispatch:\n  - block: W\n    zz: 1\n";
		private const string Devices = "devices:\n  - { name: x, type: u8, zz: 1 }\n  - { include: d, zz: 1 }\n";

		private static readonly (string Kind, string File, Func<Reader, object> Read, string Text)[] Probes =
		[
			("manifest", "v_manifest.yaml", r => r.Vehicle(), "vehicle: v\nzz: 1\nnodes:\n  - node: a\n    name: a1\n    zz: 1\n    share_rx:\n      - { node: b1, share: s, zz: 1 }\n    dispatch:\n      - block: W\n        zz: 1\n"),
			("node", "a_node.yaml", r => r.Node(), "name: a\ncycle:\n  period: 1\n  zz: 1\ncommands: a_commands\nzz: 1\n" + Enums + Dispatch),
			("task", "t_task.yaml", r => r.Task(), "name: t\nperiod: 1\nzz: 1\n" + Enums + Dispatch),
			("block", "W_block.yaml", r => r.Block(), "name: W\nzz: 1\nparams:\n  - { name: p, type: u8, zz: 1 }\ninputs:\n  - { name: i, type: u8, zz: 1 }\noutputs:\n  - { name: o, type: u8, zz: 1 }\nstate:\n  - { name: s, type: u8, zz: 1 }\n"),
			("sm", "m_sm.yaml", r => r.Machine(), "name: m\nzz: 1\ninputs:\n  - { name: x, type: u8, zz: 1 }\noutputs:\n  - { name: o, type: u8, zz: 1 }\ntriggers:\n  - { name: t, command: GO, when_all: [x == 1], zz: 1 }\nstates:\n  - name: A\n    zz: 1\n    sequence:\n      - { time: 0, timeout: GO, zz: 1 }\n"),
			("alarms", "a_alarms.yaml", r => r.Alarms(), "name: a_alarms\nzz: 1\nalarms:\n  - name: hot\n    zz: 1\n    when_all:\n      - { value1: x, op: gt, value2: 1, persistence: 1, zz: 1 }\n"),
			("telem", "t_telem.yaml", r => r.Telemetry(), "name: t\nperiod: 1\nservice: s\nzz: 1\n" + Devices),
			("share", "s_share.yaml", r => r.Share(), "name: s\nperiod: 1\nzz: 1\n" + Devices),
			("devices", "d_devices.yaml", r => r.Devices(), "name: d\nzz: 1\n" + Devices),
			("commands", "a_commands.yaml", r => r.Commands(), "name: a_commands\nservice: s\nzz: 1\ncommands:\n  - { name: cmd.go, type: bool, zz: 1 }\n"),
			("svc", "s_svc.yaml", r => r.Services(), "zz: 1\nservices:\n  - { name: s, zz: 1 }\n"),
			("const", "c_const.yaml", r => r.Constants(), "zz: 1\nconstants:\n  A: 1\n"),
			("type", "t_type.yaml", r => r.Types(), "zz: 1\ntypes:\n  T: f32\n"),
			("enum", "e_enum.yaml", r => r.Enum(), "name: e\nzz: 1\n")
		];

		private static readonly Dictionary<(string Kind, string What), string[]> Refused = new()
		{
			[("manifest", "a dispatch's block")] = ["machine"],
			[("block", "an input")] = ["default"],
			[("block", "an output")] = ["default"],
			[("block", "a state")] = ["default"],
			[("sm", "an input")] = ["default"],
			[("sm", "an output")] = ["default"],
			[("sm", "a trigger")] = ["when"],
			[("commands", "a command")] = ["default"]
		};

		private static readonly string Folder = Path.Combine(Harness.Root, "tools", "schemas");

		private static Dictionary<string, string[]> Taken(string kind, string file, Func<Reader, object> read, string text)
		{
			Errors errors = new();
			read(new Reader(Yaml.Load(text, file), file, errors));
			Dictionary<string, string[]> taken = [];
			foreach (Match match in errors.List.Select(i => Regex.Match(i.Message, "^'zz' is not one of (.+)'s properties: (.+)$")).Where(i => i.Success))
			{
				string what = match.Groups[1].Value;
				taken[what] = match.Groups[2].Value.Split(", ").Except(Refused.GetValueOrDefault((kind, what), [])).ToArray();
			}
			return taken;
		}

		private static IEnumerable<(string What, string[] Keys)> Mappings(JsonElement at)
		{
			if (at.ValueKind == JsonValueKind.Object && at.TryGetProperty("properties", out JsonElement properties))
				yield return (at.TryGetProperty("title", out JsonElement title) ? title.GetString() : "a mapping with no title", properties.EnumerateObject().Select(i => i.Name).ToArray());
			IEnumerable<JsonElement> inner = at.ValueKind switch
			{
				JsonValueKind.Object => at.EnumerateObject().Select(i => i.Value),
				JsonValueKind.Array => at.EnumerateArray(),
				_ => []
			};
			foreach ((string, string[]) found in inner.SelectMany(Mappings))
				yield return found;
		}

		[TestMethod]
		public void EveryKindOfFileCtrlgenReadsHasASchemaAndNoSchemaIsForAnyOtherKind()
		{
			Assert.AreEqual(typeof(Reader).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Length, Probes.Length);
			foreach ((string kind, string file, Func<Reader, object> _, string _) in Probes)
				Assert.AreEqual(kind, Phases.FindDeps.KindOf(file));
			string[] held = Directory.GetFiles(Folder).Select(Path.GetFileName).OrderBy(i => i, StringComparer.Ordinal).ToArray();
			CollectionAssert.AreEquivalent(Probes.Select(i => $"{i.Kind}.schema.json").ToArray(), held, $"tools/schemas holds {string.Join(", ", held)}");
		}

		[TestMethod]
		public void ASchemasMappingsTakeTheKeysCtrlgenTakesButForThoseItNamesOnlyToRefuse()
		{
			foreach ((string kind, string file, Func<Reader, object> read, string text) in Probes)
			{
				Dictionary<string, string[]> taken = Taken(kind, file, read, text);
				using JsonDocument schema = JsonDocument.Parse(File.ReadAllText(Path.Combine(Folder, $"{kind}.schema.json")));
				List<(string What, string[] Keys)> mappings = Mappings(schema.RootElement).ToList();
				CollectionAssert.AreEquivalent(taken.Keys.ToArray(), mappings.Select(i => i.What).Distinct().ToArray(), $"{kind}.schema.json's mappings are titled {string.Join(", ", mappings.Select(i => i.What))}, and ctrlgen reads {string.Join(", ", taken.Keys)}");
				foreach ((string what, string[] keys) in mappings)
					CollectionAssert.AreEquivalent(taken[what], keys, $"{kind}.schema.json gives {what} {string.Join(", ", keys)}, and ctrlgen takes {string.Join(", ", taken[what])}");
			}
		}
	}
}
