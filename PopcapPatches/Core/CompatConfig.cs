using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PopcapPatches.Core
{
  /// <summary>
  /// Newer PopCap games ship a compat.cfg script that decides, per graphics
  /// card, whether 3D and high-resolution art are allowed. Its rules date from
  /// 2009 and reject current hardware, so we replace the relevant functions
  /// with ones that simply say yes.
  /// </summary>
  static class CompatConfig
  {
    public const string FileName = "compat.cfg";
    public const string ModifiedMarker = "// Modified by PopcapPatches";

    static readonly Regex FunctionHeader = new Regex(@"\bfunction\s*(?:\(\s*(\w+)\s*\))?\s+(\w+)\s*\{", RegexOptions.Compiled);
    static readonly Regex CapabilityName = new Regex(@"^Is\w*(Supported|Recommended)$", RegexOptions.Compiled);
    static readonly Regex DefaultResName = new Regex(@"^GetAppDefault\w*Res$", RegexOptions.Compiled);
    static readonly Regex ReturnNumber = new Regex(@"\breturn\s+(\d+)\s*;", RegexOptions.Compiled);

    public static readonly Encoding FileEncoding = Encoding.GetEncoding(28591);

    public static bool IsModified(string text) => text.IndexOf(ModifiedMarker, StringComparison.Ordinal) >= 0;

    /// <summary>True when the script has a say over high-resolution art.</summary>
    public static bool ControlsHiRes(string text)
    {
      foreach (Match m in FunctionHeader.Matches(text))
      {
        string name = m.Groups[2].Value;
        if (DefaultResName.IsMatch(name) || name.IndexOf("HiRes", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("HighRes", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("UltraRes", StringComparison.OrdinalIgnoreCase) >= 0)
          return true;
      }
      return false;
    }

    /// <summary>
    /// Rewrites the script. <paramref name="relaxChecks"/> makes every
    /// Is…Supported / Is…Recommended function return true;
    /// <paramref name="preferHiRes"/> makes the default-resolution function
    /// return the highest resolution it mentions.
    /// </summary>
    public static string Rewrite(string text, bool relaxChecks, bool preferHiRes, List<string> changed)
    {
      string newline = text.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
      var output = new StringBuilder(text.Length + 128);
      int copiedTo = 0;

      foreach (Match m in FunctionHeader.Matches(text))
      {
        if (m.Index < copiedTo) continue; // inside a body we already replaced
        if (IsInsideComment(text, m.Index)) continue;

        int open = m.Index + m.Length - 1;
        int close = FindClosingBrace(text, open);
        if (close < 0) continue;

        string type = m.Groups[1].Value;
        string name = m.Groups[2].Value;
        string body = text.Substring(open + 1, close - open - 1);
        string replacement = null;

        if (relaxChecks && type == "bool" && CapabilityName.IsMatch(name))
        {
          replacement = newline + "\treturn true;" + newline;
        }
        else if (preferHiRes && type == "int" && DefaultResName.IsMatch(name))
        {
          int best = -1;
          foreach (Match r in ReturnNumber.Matches(body))
            best = Math.Max(best, int.Parse(r.Groups[1].Value, CultureInfo.InvariantCulture));
          if (best > 0)
            replacement = newline + "\treturn " + best.ToString(CultureInfo.InvariantCulture) + ";" + newline;
        }

        if (replacement == null || replacement == body) continue;

        output.Append(text, copiedTo, open + 1 - copiedTo);
        output.Append(replacement);
        copiedTo = close;
        changed?.Add(name);
      }

      output.Append(text, copiedTo, text.Length - copiedTo);
      string result = output.ToString();
      if (result != text && !IsModified(result))
        result = ModifiedMarker + " (the original is kept in the tool's backup)." + newline + result;
      return result;
    }

    /// <summary>Index of the brace that closes the one at <paramref name="open"/>, skipping comments and strings.</summary>
    static int FindClosingBrace(string text, int open)
    {
      int depth = 0;
      for (int i = open; i < text.Length; i++)
      {
        char c = text[i];
        char next = i + 1 < text.Length ? text[i + 1] : '\0';
        if (c == '/' && next == '/')
        {
          i = text.IndexOf('\n', i);
          if (i < 0) return -1;
        }
        else if (c == '/' && next == '*')
        {
          i = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
          if (i < 0) return -1;
          i++;
        }
        else if (c == '"')
        {
          i++;
          while (i < text.Length && text[i] != '"')
          {
            if (text[i] == '\\') i++;
            i++;
          }
        }
        else if (c == '{')
        {
          depth++;
        }
        else if (c == '}')
        {
          if (--depth == 0) return i;
        }
      }
      return -1;
    }

    static bool IsInsideComment(string text, int index)
    {
      int lineStart = text.LastIndexOf('\n', Math.Max(0, index - 1)) + 1;
      int lineComment = text.IndexOf("//", lineStart, index - lineStart, StringComparison.Ordinal);
      if (lineComment >= 0) return true;
      int blockOpen = text.LastIndexOf("/*", index, StringComparison.Ordinal);
      if (blockOpen < 0) return false;
      int blockClose = text.IndexOf("*/", blockOpen, StringComparison.Ordinal);
      return blockClose < 0 || blockClose > index;
    }
  }
}
