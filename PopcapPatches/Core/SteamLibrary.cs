using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PopcapPatches.Core
{
  /// <summary>A game the tool can work on.</summary>
  sealed class GameInstall
  {
    public string Name;
    public string ExePath;
    /// <summary>Steam app id, or null when the file was added by hand.</summary>
    public string SteamAppId;

    public string Folder => Path.GetDirectoryName(ExePath);
    public string ExeBaseName => Path.GetFileNameWithoutExtension(ExePath);
    public bool IsSteam => !string.IsNullOrEmpty(SteamAppId);
  }

  sealed class SteamApp
  {
    public string AppId;
    public string Name;
    public string InstallDir;
  }

  /// <summary>Finds PopCap games in the user's Steam libraries.</summary>
  static class SteamLibrary
  {
    static readonly Regex LibraryPath = new Regex("\"path\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static string FindSteamPath()
    {
      string[][] places =
      {
        new[] { @"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath" },
        new[] { @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath" },
        new[] { @"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam", "InstallPath" },
      };
      foreach (var place in places)
      {
        try
        {
          if (Registry.GetValue(place[0], place[1], null) is string path && Directory.Exists(path))
            return Path.GetFullPath(path);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException) { }
      }
      return null;
    }

    /// <summary>Library folders listed in Steam's libraryfolders.vdf.</summary>
    public static List<string> ParseLibraryPaths(string vdfText)
    {
      var paths = new List<string>();
      foreach (Match m in LibraryPath.Matches(vdfText ?? ""))
        paths.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
      return paths;
    }

    /// <summary>Reads the three fields we need from an appmanifest_*.acf file.</summary>
    public static SteamApp ParseManifest(string acfText)
    {
      string Field(string name)
      {
        var m = Regex.Match(acfText ?? "", "\"" + name + "\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value.Replace(@"\\", @"\") : null;
      }
      var app = new SteamApp { AppId = Field("appid"), Name = Field("name"), InstallDir = Field("installdir") };
      return app.AppId != null && app.InstallDir != null ? app : null;
    }

    public static List<string> LibraryFolders()
    {
      var folders = new List<string>();
      string steam = FindSteamPath();
      if (steam == null) return folders;
      folders.Add(steam);
      foreach (string name in new[] { @"steamapps\libraryfolders.vdf", @"config\libraryfolders.vdf" })
      {
        string vdf = Path.Combine(steam, name);
        if (!File.Exists(vdf)) continue;
        try
        {
          foreach (string path in ParseLibraryPaths(File.ReadAllText(vdf)))
            if (Directory.Exists(path)) folders.Add(Path.GetFullPath(path));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
      }
      return folders.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Every installed Steam game whose main folder holds a PopCap launcher.</summary>
    public static List<GameInstall> FindPopcapGames()
    {
      var games = new List<GameInstall>();
      foreach (string library in LibraryFolders())
      {
        string steamapps = Path.Combine(library, "steamapps");
        if (!Directory.Exists(steamapps)) continue;
        string[] manifests;
        try { manifests = Directory.GetFiles(steamapps, "appmanifest_*.acf"); }
        catch (IOException) { continue; }
        catch (UnauthorizedAccessException) { continue; }

        foreach (string manifest in manifests)
        {
          SteamApp app;
          try { app = ParseManifest(File.ReadAllText(manifest)); }
          catch (IOException) { continue; }
          catch (UnauthorizedAccessException) { continue; }
          if (app == null) continue;

          string folder = Path.Combine(steamapps, "common", app.InstallDir);
          if (!Directory.Exists(folder)) continue;
          string[] programs;
          try { programs = Directory.GetFiles(folder, "*.exe"); }
          catch (IOException) { continue; }
          catch (UnauthorizedAccessException) { continue; }

          foreach (string exe in programs)
          {
            if (!GameFile.LooksLikePopcapLauncher(exe)) continue;
            if (games.Any(g => string.Equals(g.ExePath, exe, StringComparison.OrdinalIgnoreCase))) continue;
            games.Add(new GameInstall { Name = app.Name ?? Path.GetFileNameWithoutExtension(exe), ExePath = exe, SteamAppId = app.AppId });
          }
        }
      }
      return games.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
  }
}
