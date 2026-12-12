using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using static Ctrlgen.Lookup;

namespace Ctrlgen;

//What every phase asks of a node's fields: the field a path reaches, what writes one and where in its node's cycle.
public static class Lookup
{
	//The field a path names, or the field holding the struct member it names, with the member's path below the field and its type; null when it names neither.
	public static Field Reach(Node node, string path, out string member, out DataType type)
	{
		member = null;
		type = null;
		Field field = node.Find(path);
		if (field != null)
		{
			type = field.Type;
			return field;
		}

		string[] parts = path.Split('.');
		for (int k = parts.Length - 1; k > 0; k--)
		{
			field = node.Find(string.Join('.', parts[..k]));
			if (field == null)
				continue;

			DataType at = field.Type;
			foreach (string part in parts[k..])
			{
				StructMember inner = at.IsArray ? null : at.Struct?.Members.FirstOrDefault(i => i.Name == part);
				if (inner == null)
					return null;
				at = inner.Type;
			}
			member = string.Join('.', parts[k..]);
			type = at;
			return field;
		}
		return null;
	}

	//The nearest field of a node to a name that is none, as an error's last words.
	public static string Suggest(string name, Node node) => Spelling.Suggest(name, node.Fields.Select(i => i.Name));

	//Why a field of the type given cannot also be the group holding another, or null when it can: a single struct holds fields beside its members, so long as none takes a member's name.
	public static string Beside(string outer, DataType type, string inner)
	{
		StructType holder = type.IsArray ? null : type.Struct;
		if (holder == null)
			return ", which only a struct field may be";
		string next = inner[(outer.Length + 1)..].Split('.')[0];
		return holder.Members.Any(i => i.Name == next) ? $", whose struct {holder.Name} has a member '{next}' already" : null;
	}

	//Where in a node's cycle a field of its is written, and by what: a calc instance, a machine or the step taking a message; null for a field written before the dispatch runs, a command, the count of what nothing in the model sends, or a cycle figure.
	public static (int Order, string What)? WrittenAt(Node node, Field field) => field.Kind switch
	{
		FieldKind.Own => (field.Calc.Order, $"calc {field.Calc}"),
		FieldKind.Machine => (field.Machine.Order, $"machine {field.Machine.Name}"),
		FieldKind.Mirror or FieldKind.Receipt when field.Writer != null => (node.TakeOrder(field.Writer), $"the share_rx step taking {field.Writer}"),
		FieldKind.Override => WrittenAt(node, field.Ctrl),
		_ => null
	};

	//What a node's entries call another: its file's name between a node and its task, else its physical node's name.
	public static string NameFrom(Node node, Node other) => other.Host == node || node.Host == other ? other.Definition.Name : other.Name;

	//What writes a field that is no copy, as an error names it.
	public static string Writer(Field field) => field.Kind switch
	{
		FieldKind.Own => $"calc {field.Calc}",
		FieldKind.Machine => $"machine {field.Machine.Name}",
		FieldKind.Cycle => "the runtime",
		FieldKind.Override => Writer(field.Ctrl),
		_ => "the operator's commands"
	};
}
