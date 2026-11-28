using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using PopcapPatches.Core;

namespace PopcapPatches
{
  public partial class App : Application
  {
    protected override void OnStartup(StartupEventArgs e)
    {
      base.OnStartup(e);
      if (e.Args.Length > 0)
      {
        Shutdown(RunCommandLine(e.Args));
        return;
      }
      new MainWindow().Show();
    }

    /// <summary>
    /// Headless use, for scripts and for checking a build without touching an
    /// installed game:
    ///   PopcapPatches.exe --report out.txt [extra.exe ...]
    ///   PopcapPatches.exe --patch-copy game.exe patched.exe
    /// Returns 0 on success, 1 when nothing could be patched, 2 on bad usage or errors.
    /// </summary>
    static int RunCommandLine(string[] args)
    {
      try
      {
        if (args[0] == "--report" && args.Length >= 2)
        {
          var games = new List<GameInstall>(SteamLibrary.FindPopcapGames());
          foreach (string extra in args.Skip(2))
            games.Add(new GameInstall { Name = Path.GetFileNameWithoutExtension(extra), ExePath = Path.GetFullPath(extra) });
          File.WriteAllText(args[1], Report.Build(games));
          return 0;
        }
        if (args[0] == "--patch-copy" && args.Length == 3)
        {
          byte[] data = File.ReadAllBytes(args[1]);
          var scan = CheckFinder.Scan(GameFile.Load(data));
          if (scan.Sites.Count == 0) return 1;
          File.WriteAllBytes(args[2], Patcher.Apply(data, scan.Sites));
          return 0;
        }
      }
      catch (Exception ex) when (ex is PatchException || ex is IOException || ex is UnauthorizedAccessException)
      {
        try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "PopcapPatches-error.txt"), ex.ToString()); }
        catch (IOException) { }
      }
      return 2;
    }
  }
}
