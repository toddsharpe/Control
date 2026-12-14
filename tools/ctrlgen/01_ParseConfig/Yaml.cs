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
		public static YamlMap Load(string text, string file)
		{
			YamlStream stream = new();
			Parser parser = new(new StringReader(text));
			try
			{
				stream.Load(parser);
			}
			catch (YamlException e)
			{
				string line = text.Split('\n').ElementAtOrDefault((int)e.Start.Line - 1) ?? "";
				if (System.Text.RegularExpressions.Regex.IsMatch(line, @":\s*\*\s*([,}\]]|$)"))
					throw new YamlError(new Source(file, (int)e.Start.Line), "not YAML: a bare * begins a YAML alias, so quote it, as time: \"*\"");
				throw new YamlError(new Source(file, (int)e.Start.Line), $"not YAML: {Plain(e.Message)}");
			}
			catch (InvalidOperationException)
			{
				throw new YamlError(new Source(file, (int)(parser.Current?.End.Line ?? 1)), "not YAML: it cannot be read past here; a quote, a bracket or a brace left open is the likely cause");
			}

			if (stream.Documents.Count == 0)
				throw new YamlError(new Source(file, 1), "the file is empty; a model file is one mapping of named properties");
			if (stream.Documents.Count > 1)
				throw new YamlError(new Source(file, (int)stream.Documents[1].RootNode.Start.Line), "a model file is one YAML document, so it has no '---' between two");
			if (Convert(stream.Documents[0].RootNode, file, []) is not YamlMap root)
				throw new YamlError(new Source(file, (int)stream.Documents[0].RootNode.Start.Line), "a model file is one mapping of named properties");
			return root;
		}

		private static object Convert(YamlNode node, string file, HashSet<YamlNode> open)
		{
			Source at = new(file, (int)node.Start.Line);
			if (node is YamlScalarNode scalar)
				return new Text(scalar.Value ?? "", at);
			if (!open.Add(node))
				throw new YamlError(at, "an alias may not refer to what holds it");

			object result;
			if (node is YamlSequenceNode sequence)
			{
				result = new YamlList(at, sequence.Children.Select(i => Convert(i, file, open)).ToList());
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
					entries.Add((new Text(name.Value ?? "", where), Convert(value, file, open)));
				}
				result = new YamlMap(at, entries);
			}
			open.Remove(node);
			return result;
		}

		private static string Plain(string message)
		{
			int at = message.IndexOf("): ", StringComparison.Ordinal);
			return at < 0 ? message : message[(at + 3)..];
		}
	}
}
