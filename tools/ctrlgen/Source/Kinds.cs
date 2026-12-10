using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen;

//One kind of model file: the suffix its files' names end in, as calc in Pid_calc.yaml, which also names its folder, what an error calls it, whether a file may import it, and the properties its mapping takes.
public sealed record FileKind(string Suffix, string Called, bool Importable, Shape Shape)
{
	//The name of a file of the kind that defines a name, as Pid_calc.yaml.
	public string FileOf(string name) => $"{name}_{Suffix}.yaml";

	public override string ToString() => Suffix;
}

//Every kind of model file there is, in the one table the loader, the reader, the schemas and the command line all go by.
public static class Kinds
{
	public static readonly FileKind Services = new("svc", "services", true, Shapes.ServicesFile);
	public static readonly FileKind Manifest = new("manifest", "manifest", false, Shapes.Manifest);
	public static readonly FileKind Constants = new("const", "constants", true, Shapes.ConstantsFile);
	public static readonly FileKind Types = new("type", "types", true, Shapes.TypesFile);
	public static readonly FileKind Enum = new("enum", "enum", true, Shapes.Enum);
	public static readonly FileKind Struct = new("struct", "struct", true, Shapes.Struct);
	public static readonly FileKind Node = new("node", "node", true, Shapes.Node);
	public static readonly FileKind Task = new("task", "task", true, Shapes.Task);
	public static readonly FileKind Telemetry = new("telem", "telemetry", false, Shapes.Message);
	public static readonly FileKind Share = new("share", "share", false, Shapes.Message);
	public static readonly FileKind Devices = new("devices", "device list", false, Shapes.DeviceList);
	public static readonly FileKind Commands = new("cmd", "commands", false, Shapes.Commands);
	public static readonly FileKind Machine = new("sm", "machine", false, Shapes.Machine);
	public static readonly FileKind Calc = new("calc", "calc", false, Shapes.Calc);

	//Every kind, in the order an error lists them and the schemas are written.
	public static readonly IReadOnlyList<FileKind> All = new[] { Services, Manifest, Constants, Types, Enum, Struct, Node, Task, Telemetry, Share, Devices, Commands, Machine, Calc };

	//The kinds a file may import, which declare the services, constants, types and node and task enums it names.
	public static readonly IReadOnlyList<FileKind> Importable = All.Where(i => i.Importable).ToList();

	//The kinds whose files stand alone, each rendering to a header of its own, and the switch that says a file must be one.
	public static readonly IReadOnlyList<FileKind> Standalone = new[] { Telemetry, Share, Commands, Calc };

	//The kind a suffix names, or null for none.
	public static FileKind Find(string suffix) => All.FirstOrDefault(i => i.Suffix == suffix);

	//The kind a file's name says it holds, <name>_<kind>.yaml, or null for none.
	public static FileKind Of(string fileName)
	{
		if (!fileName.EndsWith(".yaml"))
			return null;
		string stem = fileName[..^5];
		int at = stem.LastIndexOf('_');
		return at < 1 ? null : Find(stem[(at + 1)..]);
	}

	//What a file of a kind defines, the name before its kind, as Pid for Pid_calc.yaml.
	public static string StemOf(string fileName, FileKind kind) => fileName[..^(kind.Suffix.Length + 6)];

	//What a kind is called where an error names one, a file of no kind a model file.
	public static string Describe(FileKind kind) => kind?.Called ?? "model";
}
