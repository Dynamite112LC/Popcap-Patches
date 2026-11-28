using System;
using System.Collections.Generic;
using System.Text;

namespace PopcapPatches.Core
{
  sealed class PatchException : Exception
  {
    public PatchException(string message) : base(message) { }
    public PatchException(string message, Exception inner) : base(message, inner) { }
  }

  sealed class PeSection
  {
    public string Name;
    public uint VirtualAddress;
    public uint VirtualSize;
    public uint RawPointer;
    public uint RawSize;
    public uint Characteristics;
    public bool IsCode => (Characteristics & 0x20000000) != 0;
  }

  /// <summary>
  /// A 32-bit Windows program image located somewhere inside a byte array.
  /// <see cref="Start"/> is where its "MZ" header sits, so the same class
  /// describes both a launcher (Start = 0) and a game embedded inside one.
  /// </summary>
  sealed class PeImage
  {
    public int Start { get; private set; }
    public uint ImageBase { get; private set; }
    public uint TimeDateStamp { get; private set; }
    public List<PeSection> Sections { get; } = new List<PeSection>();

    /// <summary>Absolute offset just past the last section's data. May exceed the buffer when only headers were read.</summary>
    public long RawEnd { get; private set; }

    public DateTime BuildDateUtc => new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(TimeDateStamp);

    public static bool TryParse(byte[] d, int start, out PeImage image)
    {
      image = null;
      if (d == null || start < 0 || (long)start + 0x40 > d.Length) return false;
      if (d[start] != (byte)'M' || d[start + 1] != (byte)'Z') return false;

      int lfanew = BitConverter.ToInt32(d, start + 0x3C);
      if (lfanew < 4 || lfanew > 0x4000) return false;
      long pe = (long)start + lfanew;
      if (pe + 24 > d.Length) return false;
      int p = (int)pe;
      if (d[p] != (byte)'P' || d[p + 1] != (byte)'E' || d[p + 2] != 0 || d[p + 3] != 0) return false;

      ushort machine = BitConverter.ToUInt16(d, p + 4);
      int sectionCount = BitConverter.ToUInt16(d, p + 6);
      uint timestamp = BitConverter.ToUInt32(d, p + 8);
      int optionalSize = BitConverter.ToUInt16(d, p + 20);
      int optional = p + 24;
      if (machine != 0x14C || optionalSize < 96 || (long)optional + optionalSize > d.Length) return false;
      if (BitConverter.ToUInt16(d, optional) != 0x10B) return false; // PE32 only

      var result = new PeImage
      {
        Start = start,
        TimeDateStamp = timestamp,
        ImageBase = BitConverter.ToUInt32(d, optional + 28),
      };

      int table = optional + optionalSize;
      if ((long)table + 40L * sectionCount > d.Length || sectionCount == 0 || sectionCount > 96) return false;
      long rawEnd = 0;
      for (int i = 0; i < sectionCount; i++)
      {
        int o = table + 40 * i;
        var section = new PeSection
        {
          Name = Encoding.ASCII.GetString(d, o, 8).TrimEnd('\0'),
          VirtualSize = BitConverter.ToUInt32(d, o + 8),
          VirtualAddress = BitConverter.ToUInt32(d, o + 12),
          RawSize = BitConverter.ToUInt32(d, o + 16),
          RawPointer = BitConverter.ToUInt32(d, o + 20),
          Characteristics = BitConverter.ToUInt32(d, o + 36),
        };
        result.Sections.Add(section);
        rawEnd = Math.Max(rawEnd, (long)section.RawPointer + section.RawSize);
      }
      result.RawEnd = start + rawEnd;
      image = result;
      return true;
    }

    /// <summary>Converts an absolute file offset to the address the code uses for it at run time.</summary>
    public bool TryFileOffsetToVa(int fileOffset, out uint va)
    {
      long rel = (long)fileOffset - Start;
      foreach (var s in Sections)
      {
        if (rel >= s.RawPointer && rel < (long)s.RawPointer + s.RawSize)
        {
          va = (uint)(ImageBase + s.VirtualAddress + (rel - s.RawPointer));
          return true;
        }
      }
      va = 0;
      return false;
    }

    public bool TryVaToFileOffset(uint va, out int fileOffset)
    {
      long rva = (long)va - ImageBase;
      foreach (var s in Sections)
      {
        if (rva >= s.VirtualAddress && rva < (long)s.VirtualAddress + s.RawSize)
        {
          fileOffset = (int)(Start + s.RawPointer + (rva - s.VirtualAddress));
          return true;
        }
      }
      fileOffset = 0;
      return false;
    }

    /// <summary>Absolute [start, end) file ranges that hold executable code, clipped to the buffer.</summary>
    public List<KeyValuePair<int, int>> CodeRanges(int bufferLength)
    {
      var ranges = new List<KeyValuePair<int, int>>();
      foreach (var s in Sections)
      {
        if (!s.IsCode || s.RawSize == 0) continue;
        long from = (long)Start + s.RawPointer;
        long to = Math.Min(bufferLength, from + s.RawSize);
        if (from < to) ranges.Add(new KeyValuePair<int, int>((int)from, (int)to));
      }
      if (ranges.Count == 0)
      {
        long to = Math.Min(bufferLength, RawEnd);
        if (Start < to) ranges.Add(new KeyValuePair<int, int>(Start, (int)to));
      }
      return ranges;
    }
  }
}
