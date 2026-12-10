using System;
using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen;

//Dotted names as the tree their dots spell, which a language nests as structs or modules: a group holding what is named under it, or with Item set one named thing. Children keep the order they were first named in, a group taking the place of its first member.
public sealed class NameTree<T> where T : class
{
	//The last part of the name: a group's own, or an item's leaf.
	public string Name { get; private init; }

	//The thing a leaf names, or null for a group.
	public T Item { get; private init; }

	public bool IsGroup => Item == null;

	public List<NameTree<T>> Children { get; } = new();

	//Builds the tree of some things by their dotted names, in their order.
	public static NameTree<T> Of(IEnumerable<T> items, Func<T, string> name)
	{
		NameTree<T> root = new();
		foreach (T item in items)
		{
			string[] parts = name(item).Split('.');
			NameTree<T> group = root;
			foreach (string part in parts[..^1])
				group = group.Group(part);
			group.Children.Add(new NameTree<T> { Name = parts[^1], Item = item });
		}
		return root;
	}

	//The group of a name directly under this one, made when it is first named.
	private NameTree<T> Group(string name)
	{
		NameTree<T> group = Find(name);
		if (group == null)
		{
			group = new NameTree<T> { Name = name };
			Children.Add(group);
		}
		return group;
	}

	//The group of a name directly under this one, or null: where an item of the same name is, the item is also a group, as a struct field holding fields beside its members.
	public NameTree<T> Find(string name) => Children.FirstOrDefault(i => i.IsGroup && i.Name == name);

	//Whether an item directly under this one has a name, so the group of that name is written with it.
	public bool Holds(string name) => Children.Any(i => !i.IsGroup && i.Name == name);
}
