using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace ctrlgen.ParseConfig
{
	public sealed class YamlMap(Source at, List<(Text Key, object Value)> entries)
	{
		public Source At { get; } = at;

		public List<(Text Key, object Value)> Entries { get; } = entries;

		public bool Has(string key) => Entries.Any(i => i.Key.Value == key);

		public object Get(string key) => Entries.FirstOrDefault(i => i.Key.Value == key).Value;

		public Source Where(string key) => Entries.FirstOrDefault(i => i.Key.Value == key).Key?.At ?? At;
	}

	public sealed class YamlList(Source at, List<object> items)
	{
		public Source At { get; } = at;

		public List<object> Items { get; } = items;
	}

	public sealed class YamlError(Source at, string message) : Exception(message)
	{
		public Source At { get; } = at;
	}

	public static class Yaml
	{
		private const int MaxDepth = 64;

		private const int MaxValues = 100_000;

		public static YamlMap Load(string text, string file)
		{
			YamlStream stream = new();
			Parser parser = new(new StringReader(text));
			try
			{
				stream.Load(new Bounded(parser, file));
			}
			catch (AnchorNotFoundException e)
			{
				string name = System.Text.RegularExpressions.Regex.Match(e.Message, "'([^']*)'").Groups[1].Value;
				int found = Array.FindIndex(Lines(text), i => System.Text.RegularExpressions.Regex.IsMatch(i, $@"\*{System.Text.RegularExpressions.Regex.Escape(name)}(?![A-Za-z0-9_-])"));
				throw new YamlError(new Source(file, found < 0 ? (int)e.Start.Line : found + 1), $"not YAML: *{name} is an alias, and no &{name} anchors a value for it to stand for");
			}
			catch (YamlException e)
			{
				string[] lines = Lines(text);
				int tab = e.Message.Contains("tab") ? Array.FindIndex(lines, Math.Clamp((int)e.Start.Line - 1, 0, lines.Length), i => i[..^i.TrimStart(' ', '\t').Length].Contains('\t')) : -1;
				if (tab >= 0)
					throw new YamlError(new Source(file, tab + 1), "not YAML: a tab indents this line, and YAML indents with spaces");
				int at = (int)(e is SyntaxErrorException && !e.Message.Contains("end of stream") ? e.End.Line : e.Start.Line);
				if (System.Text.RegularExpressions.Regex.IsMatch(lines.ElementAtOrDefault(at - 1) ?? "", @":\s*\*\s*([,}\]]|$)"))
					throw new YamlError(new Source(file, at), "not YAML: a bare * begins a YAML alias, so quote it, as time: \"*\"");
				throw new YamlError(new Source(file, at), $"not YAML: {Plain(e.Message)}");
			}
			catch (InvalidOperationException)
			{
				throw new YamlError(new Source(file, (int)(parser.Current?.End.Line ?? 1)), "not YAML: it cannot be read past here; a quote, a bracket or a brace left open is the likely cause");
			}

			if (stream.Documents.Count == 0)
				throw new YamlError(new Source(file, 1), "the file is empty; a model file is one mapping of named properties");
			if (stream.Documents.Count > 1)
				throw new YamlError(new Source(file, (int)stream.Documents[1].RootNode.Start.Line), "a model file is one YAML document, so it has no '---' between two");
			int values = 0;
			if (Convert(stream.Documents[0].RootNode, file, new HashSet<YamlNode>(ReferenceEqualityComparer.Instance), ref values) is not YamlMap root)
				throw new YamlError(new Source(file, (int)stream.Documents[0].RootNode.Start.Line), "a model file is one mapping of named properties");
			return root;
		}

		private sealed class Bounded(IParser inner, string file) : IParser
		{
			private int _depth;

			public YamlDotNet.Core.Events.ParsingEvent Current => inner.Current;

			public bool MoveNext()
			{
				if (!inner.MoveNext())
					return false;
				if (inner.Current is YamlDotNet.Core.Events.SequenceStart or YamlDotNet.Core.Events.MappingStart && ++_depth > MaxDepth)
					throw new YamlError(new Source(file, (int)inner.Current.Start.Line), $"lists and mappings are nested more than {MaxDepth} deep here; no model file needs that");
				if (inner.Current is YamlDotNet.Core.Events.SequenceEnd or YamlDotNet.Core.Events.MappingEnd)
					_depth--;
				return true;
			}
		}

		private static object Convert(YamlNode node, string file, HashSet<YamlNode> open, ref int values)
		{
			Source at = new(file, (int)node.Start.Line);
			if (++values > MaxValues)
				throw new YamlError(at, $"the file holds more than {MaxValues} values once its aliases are written out; no model file needs that");
			if (node is YamlScalarNode scalar)
				return new Text(scalar.Value ?? "", at);
			if (!open.Add(node))
				throw new YamlError(at, "an alias may not refer to what holds it");

			object result;
			if (node is YamlSequenceNode sequence)
			{
				List<object> items = [];
				foreach (YamlNode item in sequence.Children)
					items.Add(Convert(item, file, open, ref values));
				result = new YamlList(at, items);
			}
			else
			{
				List<(Text Key, object Value)> entries = [];
				foreach ((YamlNode key, YamlNode value) in ((YamlMappingNode)node).Children)
				{
					if (key is not YamlScalarNode name)
						throw new YamlError(new Source(file, (int)key.Start.Line), "a property is named by one plain name");
					Source where = new(file, (int)key.Start.Line);
					if (entries.Any(i => i.Key.Value == name.Value))
						throw new YamlError(where, $"'{name.Value}' is given twice");
					entries.Add((new Text(name.Value ?? "", where), Convert(value, file, open, ref values)));
				}
				result = new YamlMap(at, entries);
			}
			open.Remove(node);
			return result;
		}

		private static string[] Lines(string text) => text.Split(["\r\n", "\n", "\r"], StringSplitOptions.None);

		private static string Plain(string message)
		{
			int at = message.IndexOf("): ", StringComparison.Ordinal);
			return at < 0 ? message : message[(at + 3)..];
		}
	}
}
