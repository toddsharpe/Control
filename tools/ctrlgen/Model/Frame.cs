using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Ctrlgen;

//The sizes of the frames that travel, laid out as Nighthawk's and read by decode.py.
public static class Frame
{
	//The bytes of a header that carry the sender's name.
	public const int NodeSize = 7;

	//The bytes before a telemetry frame's payload.
	public const int HeaderSize = 52;

	//The bytes of a schema's stream each frame carries.
	public const int FragmentSize = 16;

	//The most fragments decode.py believes a schema needs, past which it takes a frame for something else's.
	public const int MaxFragments = 4096;

	//A command frame's length: a 24-byte header and an 8-byte value.
	public const int CommandSize = 32;

	//A console frame's length whatever its text: Nighthawk's, a 36-byte header and one chunk of text zero-padded to its end.
	public const int ConsoleSize = 1423;
}

//A message's schema: the text decode.py reads, its MD5 and the DEFLATE'd stream each frame carries a fragment of; and the CRC-32 a command frame names its channel by.
public static class Schema
{
	//Spells the types the devices name first, each after any it names, then type:name per device, as e:[A|B]:Fc.Mode;Fc.Mode:Flight.Mode;f32[3]:Imu.Accel.
	public static string Text(IReadOnlyList<Device> devices)
	{
		List<string> declarations = new();
		void Declare(DataType type)
		{
			string declaration;
			if (type.Alias != null)
			{
				Declare(type.Alias.Target);
				declaration = $"t:{type.Alias.Target.Schema}:{type.Alias.Name}";
			}
			else if (type.Struct != null)
			{
				foreach (StructMember member in type.Struct.Members)
					Declare(member.Type);
				declaration = $"s:[{string.Join(",", type.Struct.Members.Select(i => $"{i.Type.Schema}:{i.Name}"))}]:{type.Struct.Name}";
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

		foreach (Device device in devices)
			Declare(device.Type);
		return string.Join(";", declarations.Concat(devices.Select(i => $"{i.Type.Schema}:{i.Name}")));
	}

	public static byte[] Hash(string text) => MD5.HashData(Encoding.ASCII.GetBytes(text));

	//Compresses the text as raw DEFLATE and pads it with zeros to whole fragments, past where a decoder stops.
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
