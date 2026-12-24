using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace ctrlgen.tests
{
	public static class Harness
	{
		public static readonly string Root = Find();

		public static readonly string Includes = $"-I \"{Path.Combine(Root, "tools", "ctrlgen.tests")}\" -I \"{Path.Combine(Root, "src")}\"";

		public static readonly (string Path, string Text)[] Base =
		[
			("v_manifest.yaml", "vehicle: v\nnodes:\n  - node: a\n    name: a1\n  - node: b\n    name: b1\n"),
			("imports/node_id_enum.yaml", "name: node_id\nmembers:\n  - a1\n  - b1\n  - b2\n"),
			("svc/s_svc.yaml", "services:\n  - { name: tm, address: 239.1.1.1, port: 5001 }\n  - { name: cmd_a, address: 239.1.1.2, port: 5002 }\n  - { name: a1_to_b1, address: 239.1.1.3, port: 5003 }\n  - { name: cmd_b, address: 239.1.1.8, port: 5008 }\n"),
			("blocks/Cycle_block.yaml", "name: Cycle\nparams:\n  - { name: Spin, type: bool, default: false }\n  - { name: Period, type: i64 }\noutputs:\n  - { name: cycle.time, type: i64 }\n"),
			("blocks/Mux_block.yaml", "name: Mux\ntypes:\n  - T\ninputs:\n  - { name: Value1, type: T }\n  - { name: Value2, type: T }\n  - { name: Select, type: bool }\noutputs:\n  - { name: Value, type: T }\n"),
			("blocks/W_block.yaml", "name: W\noutputs:\n  - { name: x, type: u8 }\n"),
			("nodes/a/a_node.yaml", "name: a\ncycle: { period: 10_000_000 }\ncommands: a_commands\ndispatch:\n  - block: W\nshare_tx:\n  - { node: b1, share: a_to_b }\ntelemetry:\n  - a_tm\n"),
			("nodes/b/b_node.yaml", "name: b\ncycle: { period: 10_000_000 }\ncommands: b_commands\nshare_rx:\n  - { node: a1, share: a_to_b }\n"),
			("share/a_to_b_share.yaml", "name: a_to_b\nperiod: 10_000_000\ndevices:\n  - { name: x, type: u8 }\n"),
			("telem/a_tm_telem.yaml", "name: a_tm\nimports:\n  - s_svc\nperiod: 20_000_000\nservice: tm\ndevices:\n  - { name: x, type: u8 }\n  - { name: x_ctrl, type: u8 }\n  - { name: x_operator, type: u8 }\n  - { name: x_override, type: bool }\n"),
			("commands/a_commands.yaml", "name: a_commands\nimports:\n  - s_svc\nservice: cmd_a\ncommands:\n  - { name: cmd.go, type: bool }\n"),
			("commands/b_commands.yaml", "name: b_commands\nimports:\n  - s_svc\nservice: cmd_b\n")
		];

		public static Result Run(params (string Path, string Text)[] changes) => Rides("v_manifest.yaml", null, changes);

		public static Result Alone(string root, params (string Path, string Text)[] changes) => Rides(root, null, changes);

		public static Result Rides(string root, string service, params (string Path, string Text)[] changes) => Render(root, service, null, changes);

		public static Result Rides(string root, string service, Side side, params (string Path, string Text)[] changes) => Render(root, service, side, changes);

		private static Result Render(string root, string service, Side? side, (string Path, string Text)[] changes)
		{
			string top = Path.Combine(Path.GetTempPath(), "ctrlgen-" + Guid.NewGuid().ToString("N"));
			string folder = Path.Combine(top, "model");
			Dictionary<string, string> files = Base.ToDictionary(i => i.Path, i => i.Text);
			foreach ((string path, string text) in changes)
			{
				if (text == null)
					files.Remove(path);
				else
					files[path] = text;
			}
			try
			{
				foreach ((string path, string text) in files)
				{
					Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, path)));
					File.WriteAllText(Path.Combine(folder, path), text);
				}
				return Pipeline.Run(Path.Combine(folder, root), "v", service, side, null);
			}
			finally
			{
				Directory.Delete(top, true);
			}
		}

		public static Result Clean(params (string Path, string Text)[] changes)
		{
			Result result = Run(changes);
			Assert.AreEqual(0, result.Problems.Count, string.Join("\n", result.Problems));
			return result;
		}

		public static void Fails(string phase, string message, params (string Path, string Text)[] changes)
		{
			Result result = Run(changes);
			string all = string.Join("\n", result.Problems);
			Assert.AreEqual(phase, result.Failed, all);
			StringAssert.Contains(all, message);
		}

		public static string Replace(string path, string from, string to)
		{
			string text = Base.First(i => i.Path == path).Text;
			Assert.IsTrue(text.Contains(from), $"{path} has no '{from}'");
			return text.Replace(from, to);
		}

		public static (int Exit, string Output) Shell(string program, string arguments, string folder)
		{
			ProcessStartInfo start = new(program, arguments) { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true };
			using Process process = Process.Start(start);
			string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
			process.WaitForExit();
			return (process.ExitCode, output);
		}

		public static bool Has(string program)
		{
			try
			{
				return Shell(program, "--version", Root).Exit == 0;
			}
			catch (Exception)
			{
				return false;
			}
		}

		private static string Find()
		{
			string folder = AppContext.BaseDirectory;
			while (folder != null && !Directory.Exists(Path.Combine(folder, "tools", "ctrlgen.tests", "target")))
				folder = Path.GetDirectoryName(folder);
			return folder ?? throw new InvalidOperationException("the repository root, which holds tools/ctrlgen.tests/target, was not found");
		}
	}
}
