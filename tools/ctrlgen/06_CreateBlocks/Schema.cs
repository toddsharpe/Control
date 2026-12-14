using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using E = ctrlgen.EvalExpressions;

namespace ctrlgen.CreateBlocks
{
	public static class Schema
	{
		public static string Text(IReadOnlyList<E.Field> devices, bool packBools)
		{
			List<string> declarations = [];
			void Declare(E.DataType type)
			{
				string declaration;
				if (type.Alias != null)
				{
					Declare(type.Alias.Target);
					declaration = $"t:{type.Alias.Target.Schema}:{type.Alias.Name}";
				}
				else if (type.Enum != null)
				{
					declaration = $"e:[{string.Join("|", type.Enum.Members)}]:{type.Enum.SchemaName}";
				}
				else
				{
					return;
				}
				if (!declarations.Contains(declaration))
					declarations.Add(declaration);
			}

			foreach (E.Field device in devices.Where(i => !i.Type.IsBool))
				Declare(device.Type);
			return string.Join(";", declarations.Concat(devices.Select(i => $"{(packBools && i.Type.IsBool ? "b" : i.Type.Schema)}:{i.Name}")));
		}

		public static byte[] Stream(string text)
		{
			using MemoryStream memory = new();
			using (DeflateStream deflate = new(memory, CompressionLevel.SmallestSize, true))
				deflate.Write(Encoding.ASCII.GetBytes(text));
			int length = (int)memory.Length;
			byte[] stream = new byte[(length + Frame.FragmentSize - 1) / Frame.FragmentSize * Frame.FragmentSize];
			memory.ToArray().CopyTo(stream, 0);
			return stream;
		}

		public static uint Crc32(string text)
		{
			uint crc = 0xFFFFFFFF;
			foreach (byte b in Encoding.ASCII.GetBytes(text))
			{
				crc ^= b;
				for (int i = 0; i < 8; i++)
					crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
			}
			return ~crc;
		}

		public static int FrameSize(IReadOnlyList<E.Field> devices, bool packBools) => Frame.HeaderSize + devices.Where(i => !packBools || !i.Type.IsBool).Sum(i => i.Type.Size) + (packBools ? (devices.Count(i => i.Type.IsBool) + 7) / 8 : 0);
	}
}
