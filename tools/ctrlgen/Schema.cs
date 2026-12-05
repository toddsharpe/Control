using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Ctrlgen;

//The frame every message and telemetry frame shares, laid out as Nighthawk's telemetry and read by decode.py.
public static class Frame
{
	public const int NodeSize = 7;

	public const int HeaderSize = 52;

	public const int FragmentSize = 16;

	//The most fragments decode.py believes a schema needs, past which it takes a frame for something else's.
	public const int MaxFragments = 4096;

	//A command frame's length: a 24-byte header and an 8-byte value.
	public const int CommandSize = 32;
}

//A message's schema: the text decode.py reads, its MD5 and the DEFLATE'd stream each frame carries a fragment of.
public static class Schema
{
	//Spells the fields' enums first, then type:name per field, as e:[A|B]:fc.Mode;fc.Mode:Flight.Mode;f32[3]:Imu.Accel.
	public static string Text(IReadOnlyList<Field> fields)
	{
		List<EnumType> enums = new();
		foreach (Field field in fields)
		{
			if (field.Type.Enum != null && !enums.Contains(field.Type.Enum))
				enums.Add(field.Type.Enum);
		}

		IEnumerable<string> declarations = enums.Select(i => $"e:[{string.Join("|", i.Members)}]:{i.SchemaName}");
		IEnumerable<string> devices = fields.Select(i => $"{i.Type.Schema}:{i.Name}");
		return string.Join(";", declarations.Concat(devices));
	}

	public static byte[] Hash(string text) => MD5.HashData(Encoding.ASCII.GetBytes(text));

	//Compresses the text as raw DEFLATE and pads it with zeros to whole fragments, past where a decoder stops.
	public static byte[] Stream(string text)
	{
		using MemoryStream memory = new();
		using (DeflateStream deflate = new(memory, CompressionLevel.SmallestSize, true))
			deflate.Write(Encoding.ASCII.GetBytes(text));

		int length = (int)memory.Length;
		int padded = (length + Frame.FragmentSize - 1) / Frame.FragmentSize * Frame.FragmentSize;
		byte[] stream = new byte[padded];
		memory.ToArray().CopyTo(stream, 0);
		return stream;
	}

	//The CRC-32 a command frame names its channel by: ISO-HDLC, zlib's and Nighthawk's.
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
}
