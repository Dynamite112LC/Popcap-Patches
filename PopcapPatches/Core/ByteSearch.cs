using System;
using System.Collections.Generic;
using System.Globalization;

namespace PopcapPatches.Core
{
  static class ByteSearch
  {
    public static bool StartsWith(byte[] data, int offset, byte[] value)
    {
      if (offset < 0 || (long)offset + value.Length > data.Length) return false;
      for (int i = 0; i < value.Length; i++)
        if (data[offset + i] != value[i]) return false;
      return true;
    }

    /// <summary>First position of <paramref name="needle"/> fully inside [from, to), or -1.</summary>
    public static int IndexOf(byte[] data, byte[] needle, int from, int to)
    {
      int last = Math.Min(to, data.Length) - needle.Length;
      byte first = needle[0];
      for (int i = Math.Max(0, from); i <= last; i++)
      {
        if (data[i] != first) continue;
        int j = 1;
        while (j < needle.Length && data[i + j] == needle[j]) j++;
        if (j == needle.Length) return i;
      }
      return -1;
    }
  }

  /// <summary>
  /// A byte pattern with wildcards, matched on whole bytes only. Tokens are
  /// separated by spaces: "8B" is a literal, "??" matches any byte and "C?"
  /// or "?5" match on one half of the byte.
  /// </summary>
  sealed class MaskedPattern
  {
    readonly byte[] values;
    readonly byte[] masks;

    public int Length => values.Length;

    MaskedPattern(byte[] values, byte[] masks)
    {
      this.values = values;
      this.masks = masks;
    }

    public static MaskedPattern Parse(string text)
    {
      var tokens = text.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
      if (tokens.Length == 0) throw new FormatException("The pattern is empty.");
      var values = new byte[tokens.Length];
      var masks = new byte[tokens.Length];
      for (int i = 0; i < tokens.Length; i++)
      {
        string token = tokens[i] == "*" ? "??" : tokens[i];
        if (token.Length != 2) throw new FormatException("Bad pattern token '" + tokens[i] + "'.");
        int value = 0, mask = 0;
        for (int n = 0; n < 2; n++)
        {
          value <<= 4;
          mask <<= 4;
          if (token[n] == '?') continue;
          if (!int.TryParse(token[n].ToString(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int nibble))
            throw new FormatException("Bad pattern token '" + tokens[i] + "'.");
          value |= nibble;
          mask |= 0xF;
        }
        values[i] = (byte)value;
        masks[i] = (byte)mask;
      }
      return new MaskedPattern(values, masks);
    }

    public bool IsMatch(byte[] data, int offset)
    {
      if (offset < 0 || (long)offset + values.Length > data.Length) return false;
      for (int i = 0; i < values.Length; i++)
        if ((data[offset + i] & masks[i]) != values[i]) return false;
      return true;
    }

    /// <summary>All match positions fully inside [from, to), stopping after <paramref name="max"/>.</summary>
    public List<int> FindAll(byte[] data, int from, int to, int max)
    {
      var found = new List<int>();
      int last = Math.Min(to, data.Length) - values.Length;
      for (int i = Math.Max(0, from); i <= last && found.Count < max; i++)
        if (IsMatch(data, i)) found.Add(i);
      return found;
    }
  }
}
