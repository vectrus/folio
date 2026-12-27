using System.IO;
using System.Text;

namespace Folio.App.Voice;

/// <summary>Reads and joins plain PCM or float WAV data, without an audio library.</summary>
public static class WavFile
{
    public const string AiVoiceNote = "AI-generated voice, made with Folio";

    private sealed record Parts(byte[] Format, byte[] Data)
    {
        public int BytesPerSecond => BitConverter.ToInt32(Format, 8);
        public int BlockAlign => Math.Max((int)BitConverter.ToInt16(Format, 12), 1);
        public int BitsPerSample => BitConverter.ToInt16(Format, 14);
    }

    public static TimeSpan Length(string path)
    {
        Parts parts = Read(File.ReadAllBytes(path));
        return TimeSpan.FromSeconds(parts.Data.Length / (double)Math.Max(1, parts.BytesPerSecond));
    }

    /// <summary>The samples of a 16-bit recording. With more channels, only the first one.</summary>
    internal static (short[] Samples, int Rate) Samples(byte[] wav)
    {
        Parts parts = Read(wav);
        if (parts.BitsPerSample != 16)
        {
            throw new InvalidDataException("Folio expects a 16-bit recording.");
        }

        var samples = new short[parts.Data.Length / parts.BlockAlign];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = BitConverter.ToInt16(parts.Data, i * parts.BlockAlign);
        }

        return (samples, BitConverter.ToInt32(parts.Format, 4));
    }

    /// <summary>A plain WAV file of one channel with 16 bits.</summary>
    internal static byte[] Write(short[] samples, int rate)
    {
        int size = samples.Length * 2;
        using var stream = new MemoryStream(44 + size);
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(36 + size);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(rate);
        writer.Write(rate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(size);
        writer.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(samples.AsSpan()));
        writer.Flush();
        return stream.ToArray();
    }

    /// <summary>
    /// Puts the pieces behind each other with a short silence between them. The file says in its own
    /// information block that the voice is made by AI.
    /// </summary>
    public static byte[] Join(IReadOnlyList<byte[]> pieces, TimeSpan pause)
    {
        if (pieces.Count == 0)
        {
            throw new InvalidDataException("There is no audio to join.");
        }

        var parts = pieces.Select(Read).ToList();
        Parts first = parts[0];
        if (parts.Any(p => !p.Format.AsSpan(0, 16).SequenceEqual(first.Format.AsSpan(0, 16))))
        {
            throw new InvalidDataException("The speech server changed its audio format halfway. Try again.");
        }

        int silence = (int)(first.BytesPerSecond * pause.TotalSeconds);
        silence -= silence % first.BlockAlign;
        byte[] gap = new byte[silence];
        if (first.BitsPerSample == 8)
        {
            Array.Fill(gap, (byte)128);
        }

        byte[] note = Encoding.ASCII.GetBytes(AiVoiceNote + "\0");
        if (note.Length % 2 == 1)
        {
            note = [.. note, 0];
        }

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        writer.Write("RIFF"u8);
        writer.Write(0);
        writer.Write("WAVE"u8);
        writer.Write("fmt "u8);
        writer.Write(first.Format.Length);
        writer.Write(first.Format);
        writer.Write("LIST"u8);
        writer.Write(4 + 8 + note.Length);
        writer.Write("INFOICMT"u8);
        writer.Write(note.Length);
        writer.Write(note);
        writer.Write("data"u8);
        long total = parts.Sum(p => (long)p.Data.Length) + (long)gap.Length * (parts.Count - 1);
        if (total > int.MaxValue - 1_000)
        {
            throw new InvalidDataException("This audio is too long for one WAV file. Read a shorter part.");
        }

        writer.Write((int)total);
        for (int i = 0; i < parts.Count; i++)
        {
            if (i > 0)
            {
                writer.Write(gap);
            }

            writer.Write(parts[i].Data);
        }

        if (total % 2 == 1)
        {
            writer.Write((byte)0);
        }

        writer.Flush();
        stream.Position = 4;
        writer.Write((int)(stream.Length - 8));
        writer.Flush();
        return stream.ToArray();
    }

    private static Parts Read(byte[] wav)
    {
        if (wav.Length < 44 || !wav.AsSpan(0, 4).SequenceEqual("RIFF"u8) || !wav.AsSpan(8, 4).SequenceEqual("WAVE"u8))
        {
            throw new InvalidDataException("This is not a WAV file.");
        }

        byte[]? format = null;
        int position = 12;
        while (position + 8 <= wav.Length)
        {
            var id = wav.AsSpan(position, 4);
            long declared = BitConverter.ToUInt32(wav, position + 4);
            position += 8;

            // Some servers stream and write a placeholder length; then the rest of the file is the chunk.
            int size = (int)Math.Min(declared, wav.Length - position);
            if (id.SequenceEqual("fmt "u8) && size >= 16)
            {
                format = wav.AsSpan(position, size).ToArray();
            }
            else if (id.SequenceEqual("data"u8) && format is not null)
            {
                return new Parts(format, wav.AsSpan(position, size).ToArray());
            }

            position += size + (size % 2);
        }

        throw new InvalidDataException("This WAV file holds no audio.");
    }
}
