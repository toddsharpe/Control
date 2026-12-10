using System.Text;

namespace Ctrlgen;

//Builds source text a line at a time, indenting with tabs as Nighthawk does; any language with braces and block comments lays its code out with it.
public sealed class CodeWriter
{
	private readonly StringBuilder _text = new();
	private int _depth;

	public void Line(string text = "")
	{
		if (text.Length == 0)
			_text.Append('\n');
		else
			_text.Append('\t', _depth).Append(text).Append('\n');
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

	public void Indent() => _depth++;

	public void Outdent() => _depth--;

	public override string ToString() => _text.ToString();
}
