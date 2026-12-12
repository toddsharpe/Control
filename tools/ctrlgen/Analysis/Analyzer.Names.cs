using System;
using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen;

//Checks across the whole model, once every part of it exists: names that would collide in generated code.
public sealed partial class Analyzer
{
	//Checks every node's names stay apart in generated code: field names, their flattened tags, groups against fields, the names its code declares and the views it binds.
	private void Names()
	{
		foreach (Node node in _model.Runners)
		{
			FieldNames(node);
			CodeNames(node);
			ViewNames(node);
		}

		foreach (ConstantDecl c in _evaluator.Constants)
		{
			EnumType holder = _model.AllEnums.FirstOrDefault(i => i.Members.Contains(c.Name));
			if (holder != null)
				_d.Error(c.Location, $"constant '{c.Name}' has the name of {holder.SchemaName}'s member {c.Name}, so a value naming it could mean either");
		}

		foreach (NodeDefinition definition in _model.Definitions)
		{
			HashSet<string> scope = new() { "to_str" };
			foreach (EnumType e in definition.Enums)
			{
				if (!scope.Add(e.Name))
					_d.Error(e.Location, $"enum {e.Name} needs a name in node {definition.Name}'s namespace that another already has");
			}
		}
	}

	//No two of a node's fields share a name, or spell one name once dots become underscores, and no field is also a group but a struct field holding none of its members' names.
	private void FieldNames(Node node)
	{
		Dictionary<string, Field> names = new();
		Dictionary<string, Field> flats = new();
		foreach (Field field in node.Fields)
		{
			if (names.TryGetValue(field.Name, out Field other))
			{
				_d.Error(field.Location, $"{node.Name} has two fields named '{field.Name}', the other at {other.Location}");
				continue;
			}
			names[field.Name] = field;

			if (flats.TryGetValue(field.Flat, out other))
				_d.Error(field.Location, $"'{field.Name}' and '{other.Name}' both flatten to {field.Flat}, which names a field's tag");
			flats[field.Flat] = field;
		}

		foreach (Field field in node.Fields)
		{
			string prefix = field.Name + ".";
			foreach (Field inner in node.Fields.Where(i => Held(i) == Held(field) && i.Name.StartsWith(prefix, StringComparison.Ordinal)).OrderBy(i => i.Overridden != null))
			{
				string why = Beside(field.Name, field.Type, inner.Name);
				if (why == null)
					continue;
				_d.Error(field.Location, $"'{field.Name}' is a field and also the group holding '{inner.Name}'{why}");
				break;
			}
		}
	}

	//Whether a field is one of the node's inputs, a field the operator may override as its writer's value is, so it is named as its writer wrote it.
	private static bool Held(Field field) => field.Kind == FieldKind.Override ? field.Ctrl.InInputs : field.InInputs;

	//No message, machine, task or calc instance needs a name the node's generated code already holds.
	private void CodeNames(Node node)
	{
		Dictionary<string, string> scope = NodeReserved.ToDictionary(i => i, i => "a name every node's code holds");
		void Claim(string name, string what, Location location)
		{
			if (scope.TryGetValue(name, out string by))
				_d.Error(location, $"{what} needs the name {name} in {node.Name}'s namespace, which is {by}");
			else
				scope[name] = what;
		}

		foreach (Message m in node.Sends)
		{
			Claim(m.Name, $"message {m.Name}", m.Location);
			Claim($"Pack{m.Name}", $"message {m.Name}", m.Location);
			Claim($"Send{m.Name}", $"message {m.Name}", m.Location);
		}
		foreach (MessageDefinition m in node.Receives.Select(i => i.Definition).Distinct())
			Claim($"Unpack{m.Name}", $"message {m.Name}", m.Location);
		foreach (Message m in node.Receives.Concat(node.Takes))
			Claim($"Take{m.From}_{m.Name}", $"message {m}", m.Location);
		foreach (Message m in node.Publishes)
		{
			Claim(m.Name, $"share {m.Name}", m.Location);
			Claim($"Publish{m.Name}", $"share {m.Name}", m.Location);
		}
		foreach (Machine m in node.Machines)
			Claim(m.Name, $"machine {m.Name}", m.Location);
		foreach (Node task in node.Tasks)
			Claim(task.Definition.Name, $"task {task.Definition.Name}", task.Location);
		if (node.Tasks.Count > 0)
			Claim("Links", "the triple buffers its tasks share with it through", node.Location);
		foreach (CalcUse c in node.Calcs)
		{
			Claim($"Run{c.Name}", $"calc instance {c.Name}", c.Location);
			Claim($"Init{c.Name}", $"calc instance {c.Name}", c.Location);
		}
		foreach (IGrouping<IStep, Field> step in node.Overridden)
			Claim($"Override{step.Key.Name}", $"the overrides of {step.Key.Name}", step.First().Location);
	}

	//Each calc instance's views, each machine's, each message's, a sender's reading as a calc's inputs do and a receiver's writing as its outputs do, its commands' and its receiver's are members of one set, so no two take one name.
	private void ViewNames(Node node)
	{
		Dictionary<string, string> views = new();
		void Claim(string name, string what, Location location)
		{
			if (views.TryGetValue(name, out string by))
				_d.Error(location, $"{what} needs the view {name} in {node.Name}'s Views, which is {by}'s");
			else
				views[name] = what;
		}

		foreach (CalcUse c in node.Calcs)
		{
			if (c.Calc.Inputs.Count > 0)
				Claim($"{c.Name}_in", $"calc instance {c.Name}", c.Location);
			if (c.Calc.Outputs.Count > 0)
				Claim($"{c.Name}_out", $"calc instance {c.Name}", c.Location);
		}
		foreach (Message m in node.Sends.Concat(node.Publishes))
			Claim(m.SendView, $"message {m.Name}", m.Location);
		foreach (Message m in node.Receives.Concat(node.Takes))
			Claim(m.TakeView, $"{m.From}'s {m.Name}", m.Location);
		foreach (Machine m in node.Machines)
		{
			Claim(m.ReadView, $"machine {m.Name}", m.Location);
			Claim(m.WriteView, $"machine {m.Name}", m.Location);
		}
		if (node.Commands.Count > 0)
			Claim(node.CommandBlock.TakeView, $"commands {node.CommandBlock.Name}", node.CommandBlock.Location);
		foreach (IGrouping<IStep, Field> step in node.Overridden)
			Claim(Node.OverrideView(step.Key), $"the overrides of {step.Key.Name}", step.First().Location);
		if (node.Host == null)
		{
			Claim(Node.ReceiverView, "its Receive", node.Location);
			Claim(Node.CycleView, "its cycle figures", node.Location);
		}
	}
}
