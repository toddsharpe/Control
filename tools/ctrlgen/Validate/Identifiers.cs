using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen;

//Whether a name can be spelled in generated code, in every language the model is written in.
public sealed class Identifiers
{
	private readonly Diagnostics _d;

	//The languages the model is written in, whose keywords no name the generated code spells may be.
	private readonly IReadOnlyList<ILanguage> _languages;

	public Identifiers(IReadOnlyList<ILanguage> languages, Diagnostics diagnostics)
	{
		_languages = languages;
		_d = diagnostics;
	}

	//Checks each part of a dotted name can be an identifier the generated code spells.
	public bool Path(string name, Location location, string what)
	{
		foreach (string segment in name.Split('.'))
		{
			if (!Check(segment, location, what))
				return false;
		}
		return true;
	}

	//Checks a name is spelled as an identifier is, for a name no generated code uses, as a trigger's.
	public bool Name(string name, Location location, string what)
	{
		if (name.Length == 0 || !char.IsAsciiLetter(name[0]) || !name.All(i => char.IsAsciiLetterOrDigit(i) || i == '_'))
		{
			_d.Error(location, $"{what} '{name}' is not an identifier: a letter, then letters, digits and underscores");
			return false;
		}
		return true;
	}

	//Checks a name can be an identifier the generated code uses as written, in every language the model is written in.
	public bool Check(string name, Location location, string what)
	{
		if (!Name(name, location, what))
			return false;
		ILanguage reserving = _languages.FirstOrDefault(i => i.Keywords.Contains(name));
		if (reserving != null)
		{
			_d.Error(location, $"{what} '{name}' is a {reserving.Called} keyword");
			return false;
		}
		if (name.EndsWith("_t"))
		{
			_d.Error(location, $"{what} '{name}' ends in _t, which the generated code keeps for its struct names");
			return false;
		}
		return true;
	}
}
