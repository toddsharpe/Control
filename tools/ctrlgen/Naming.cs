using System.Text;

namespace ctrlgen
{
	public static class Naming
	{
		public static string Snake(string name)
		{
			StringBuilder snake = new(name.Length + 4);
			for (int i = 0; i < name.Length; i++)
			{
				char c = name[i];
				if (!char.IsUpper(c))
				{
					snake.Append(c);
					continue;
				}
				bool afterWord = i > 0 && (char.IsLower(name[i - 1]) || char.IsDigit(name[i - 1]));
				bool endsAcronym = i > 0 && char.IsUpper(name[i - 1]) && i + 1 < name.Length && char.IsLower(name[i + 1]);
				if (afterWord || endsAcronym)
					snake.Append('_');
				snake.Append(char.ToLowerInvariant(c));
			}
			return snake.ToString();
		}
	}
}
