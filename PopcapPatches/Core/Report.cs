using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using Microsoft.Win32;

namespace PopcapPatches.Core
{
  /// <summary>
  /// A plain-text description of the games and what was found in them, for
  /// pasting into a bug report. It carries short byte excerpts around the
  /// checks instead of the game file, and leaves out player names.
  /// </summary>
  static class Report
  {
    public static string Build(IEnumerable<GameInstall> games)
    {
      var text = new StringBuilder();
      text.AppendLine("Popcap Patches " + GameFixer.ToolVersion + " report");
      text.AppendLine("Windows: " + Environment.OSVersion.VersionString + (Environment.Is64BitOperatingSystem ? " (64-bit)" : " (32-bit)"));
      foreach (string card in GraphicsCards()) text.AppendLine("Graphics: " + card);
      foreach (var game in games)
      {
        text.AppendLine();
        Describe(text, GameFixer.Analyze(game));
      }
      return text.ToString();
    }

    static IEnumerable<string> GraphicsCards()
    {
      var cards = new List<string>();
      try
      {
        using (var searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))
        using (var results = searcher.Get())
          foreach (ManagementBaseObject card in results)
            cards.Add(Convert.ToString(card["Name"]));
      }
      catch (Exception e) when (e is ManagementException || e is System.Runtime.InteropServices.COMException || e is UnauthorizedAccessException) { }
      return cards;
    }

    public static void Describe(StringBuilder text, GameAnalysis a)
    {
      text.AppendLine("== " + a.Game.Name + (a.Game.IsSteam ? " (Steam app " + a.Game.SteamAppId + ")" : ""));
      text.AppendLine("File: " + Path.GetFileName(a.Game.ExePath) + "  SHA-256: " + (a.Sha256 ?? "unreadable"));
      text.AppendLine("State: " + a.State + (a.IsRunning ? " (running)" : ""));
      if (a.Error != null)
      {
        text.AppendLine("Error: " + a.Error);
        return;
      }

      var file = a.File;
      text.AppendLine("Size: " + file.Data.Length + " bytes. " + (file.IsWrapped
        ? "PopCap launcher; game embedded at 0x" + file.Game.Start.ToString("X")
        : "Plain game program"));
      text.AppendLine("Game built: " + file.Game.BuildDateUtc.ToString("yyyy-MM-dd") + ", image base 0x" + file.Game.ImageBase.ToString("X"));

      foreach (CheckKind kind in Enum.GetValues(typeof(CheckKind)))
      {
        var sites = a.Scan.For(kind).ToList();
        if (sites.Count == 0) text.AppendLine(kind + ": NOT FOUND");
        foreach (var site in sites)
          text.AppendLine(kind + ": " + (site.Patched ? "patched" : "original") + ", " + site.Form + " jump at 0x" + site.Offset.ToString("X")
            + " (found by " + site.Method + "): " + Hex(file.Data, site.Offset - 8, 8) + "| " + Hex(file.Data, site.Offset, site.Length + 6));
        foreach (string line in MessageReferences(file, kind)) text.AppendLine("  " + line);
      }
      foreach (string note in a.Scan.Notes) text.AppendLine("Note: " + note);
      text.AppendLine("Graphics: " + (a.UsesDirect3D9 ? "Direct3D 9" : "DirectDraw / Direct3D 7")
        + "; full-screen colour: " + (a.Depth == null ? "not found" : a.Depth.Bits + "-bit at 0x" + a.Depth.Offset.ToString("X"))
        + "; cursor thread: " + (a.CursorThread == null ? "not found" : (a.CursorThread.IsPatched ? "fixed" : "original") + " at 0x" + a.CursorThread.Offset.ToString("X"))
        + "; Tablet PC page flip: " + (a.TabletFlip == null ? "not found" : (a.TabletFlip.IsPatched ? "kept on" : "original") + " at 0x" + a.TabletFlip.Offset.ToString("X"))
        + "; widescreen: " + (a.Stretch == null ? "not found" : (a.Stretch.IsPatched ? "stretched" : "black bars") + " at 0x" + a.Stretch.Offset.ToString("X")));

      text.AppendLine("compat.cfg: " + (a.HasCompat ? (a.CompatModified ? "modified by this tool" : "original") : "none"));
      text.AppendLine("Steam API used by game: " + (a.UsesSteamApi ? "yes" : "no")
        + "; steam_api.dll present: " + (File.Exists(Path.Combine(a.Game.Folder, "steam_api.dll")) ? "yes" : "no"));
      text.AppendLine("Backup: " + (a.HasBackup ? (a.HasOriginalBackup ? "yes" : "settings only") : "none"));

      if (!a.Registry.Exists) text.AppendLine("Registry: no settings key found (game never started?)");
      foreach (string path in a.Registry.KeyPaths)
      {
        foreach (string full in new[] { path, path + @"\" + GameRegistry.Test3DKey })
        {
          try
          {
            using (var key = Registry.CurrentUser.OpenSubKey(full))
            {
              if (key == null) continue;
              text.AppendLine(@"HKCU\" + full);
              foreach (string name in key.GetValueNames().OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
              {
                if (GameRegistry.PrivateValues.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
                object value = key.GetValue(name);
                string shown = value is int number ? unchecked((uint)number).ToString()
                  : value is byte[] bytes ? GameRegistry.ToHex(bytes)
                  : Convert.ToString(value);
                text.AppendLine("  " + name + " = " + shown);
              }
            }
          }
          catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException) { }
        }
      }
    }

    /// <summary>Where the game uses each error message, with the bytes just before, so unknown builds can be supported.</summary>
    static IEnumerable<string> MessageReferences(GameFile file, CheckKind kind)
    {
      var lines = new List<string>();
      int strings = 0;
      foreach (string text in CheckFinder.Messages[kind])
      {
      byte[] message = Encoding.ASCII.GetBytes(text);
      int at = file.Game.Start;
      while ((at = ByteSearch.IndexOf(file.Data, message, at, file.GameEnd)) >= 0 && lines.Count < 6)
      {
        strings++;
        if (file.Game.TryFileOffsetToVa(at, out uint address))
        {
          var push = new byte[5];
          push[0] = 0x68;
          BitConverter.GetBytes(address).CopyTo(push, 1);
          foreach (var range in file.Game.CodeRanges(file.Data.Length))
          {
            int p = range.Key;
            while ((p = ByteSearch.IndexOf(file.Data, push, p, range.Value)) >= 0 && lines.Count < 6)
            {
              lines.Add("message used at 0x" + p.ToString("X") + ", preceded by: " + Hex(file.Data, p - 28, 28));
              p++;
            }
          }
        }
        at++;
      }
      }
      if (strings == 0) lines.Add("message text not present in this game");
      return lines;
    }

    static string Hex(byte[] data, int offset, int count)
    {
      var text = new StringBuilder();
      for (int i = Math.Max(0, offset); i < offset + count && i < data.Length; i++)
        text.Append(data[i].ToString("X2")).Append(' ');
      return text.ToString();
    }
  }
}
