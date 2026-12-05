using System.Text;

namespace Ctrlgen;

//Builds C++ text a line at a time, indenting with tabs as Nighthawk does.
public sealed class CodeWriter
{
	private readonly StringBuilder _sb = new();
	private int _depth;

	public void Line(string text = "")
	{
		if (text.Length == 0)
			_sb.Append('\n');
		else
			_sb.Append('\t', _depth).Append(text).Append('\n');
	}

	public void Open(string text = null)
	{
		if (text != null)
			Line(text);
		Line("{");
		_depth++;
	}

	public void Close(string suffix = "")
	{
		_depth--;
		Line("}" + suffix);
	}

	public void Indent()
	{
		_depth++;
	}

	public void Outdent()
	{
		_depth--;
	}

	//Writes a Doxygen block: the one-sentence description, then any @param, @tparam and @return lines.
	public void Dox(string description, params string[] tags)
	{
		Line("/**");
		Line($" * {description}");
		if (tags.Length > 0)
		{
			Line(" *");
			foreach (string tag in tags)
				Line(tag.Length == 0 ? " *" : $" * {tag}");
		}
		Line(" */");
	}

	public override string ToString() => _sb.ToString();
}
