using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace PopcapPatches.Core
{
  enum ScreenChoice { Keep, Windowed, FullScreen }

  /// <summary>
  /// Which cursor the game shows. Older DirectDraw games draw their own cursor
  /// from a separate thread straight onto the screen, which flickers on modern
  /// Windows, so the Windows cursor is better there. Direct3D 9 games draw
  /// their own cursor reliably, and some (Zuma's Revenge) hide the Windows one
  /// in full screen, so their own cursor is better there.
  /// </summary>
  enum CursorChoice { Recommended, Windows, Game }

  sealed class FixOptions
  {
    public bool Enable3D = true;
    public bool RemoveCardWarning = true;
    public CursorChoice Cursor = CursorChoice.Recommended;
    /// <summary>Ask for 32-bit colour in full screen instead of the emulated 16-bit (older games only).</summary>
    public bool FullScreen32Bit = true;
    /// <summary>Stop the older framework's cursor thread painting on the screen, so the game's own cursor is drawn with each frame.</summary>
    public bool SmoothGameCursor = true;
    /// <summary>Stretch the 4:3 picture to fill a widescreen display in full screen (older games; off by default because it looks wider).</summary>
    public bool StretchToFill;
    public bool HiRes = true;
    public ScreenChoice Screen = ScreenChoice.Keep;
  }

  enum GameState
  {
    Unreadable,
    /// <summary>None of the checks could be located in this version.</summary>
    Unrecognised,
    /// <summary>The game has recorded a 3D failure and is not patched.</summary>
    Blocked,
    /// <summary>It was fixed before, but the original file is back (Steam update or verify).</summary>
    Reverted,
    /// <summary>Not patched, and the game is not reporting a problem.</summary>
    Optional,
    Fixed,
    /// <summary>Patched, yet the game still records a 3D failure.</summary>
    FixedButFailing,
  }

  /// <summary>Everything the tool knows about one game right now. Read-only: analysing never changes anything.</summary>
  sealed class GameAnalysis
  {
    public GameInstall Game;
    public string Error;
    public GameFile File;
    public CheckScan Scan = new CheckScan();
    public string Sha256;
    public GameRegistry Registry = new GameRegistry();
    public string FailureReason;
    public string Warning;
    public int? Is3D, ScreenMode, CustomCursors, HiRes;
    public bool HasCompat, CompatModified, CompatControlsHiRes;
    public bool HasBackup, HasOriginalBackup;
    public bool UsesSteamApi;
    public bool UsesDirect3D9;
    /// <summary>The full-screen colour setting, or null when the game has none the tool can change.</summary>
    public FullScreenDepth Depth;
    /// <summary>The cursor-thread decision, or null when the game has none the tool can change.</summary>
    public CursorThreadPatch CursorThread;
    public TabletFlipPatch TabletFlip;
    public StretchPatch Stretch;
    /// <summary>The game's own cursor can be made smooth: both parts of the fix were found (older DirectDraw games only).</summary>
    public bool CanSmoothCursor => CursorThread != null && TabletFlip != null;
    public bool CursorSmoothed => CanSmoothCursor && CursorThread.IsPatched && TabletFlip.IsPatched;
    public bool IsRunning;
    public GameState State;

    public bool SupportsHiRes => CompatControlsHiRes || HiRes != null;
    public bool CanFix => State != GameState.Unreadable;
    /// <summary>The game's own cursor is the better choice when it is drawn reliably: Direct3D 9 games, or older ones once the cursor thread is fixed.</summary>
    public bool RecommendsGameCursor => UsesDirect3D9 || CanSmoothCursor;
  }

  static class GameFixer
  {
    public static string ToolVersion =>
      Assembly.GetExecutingAssembly().GetName().Version.ToString(3);

    public static GameAnalysis Analyze(GameInstall game)
    {
      var a = new GameAnalysis { Game = game };
      try
      {
        byte[] data = System.IO.File.ReadAllBytes(game.ExePath);
        a.Sha256 = BackupStore.Sha256(data);
        a.File = GameFile.Load(data);
        a.Scan = CheckFinder.Scan(a.File);
        a.UsesSteamApi = MentionsSteamApi(a.File);
        a.UsesDirect3D9 = FullScreenDepth.UsesDirect3D9(a.File);
        a.Depth = FullScreenDepth.Find(a.File);
        if (!a.UsesDirect3D9)
        {
          a.CursorThread = CursorThreadPatch.Find(a.File);
          a.TabletFlip = TabletFlipPatch.Find(a.File);
          a.Stretch = StretchPatch.Find(a.File);
        }
      }
      catch (PatchException e) { a.Error = e.Message; }
      catch (IOException e) { a.Error = e.Message; }
      catch (UnauthorizedAccessException e) { a.Error = e.Message; }

      a.Registry = GameRegistry.Find(game.ExeBaseName);
      a.FailureReason = a.Registry.GetTest3D("FailureReason");
      a.Warning = a.Registry.GetTest3D("Warning");
      a.Is3D = a.Registry.GetInt(GameRegistry.Is3D);
      a.ScreenMode = a.Registry.GetInt(GameRegistry.ScreenMode);
      a.CustomCursors = a.Registry.GetInt(GameRegistry.CustomCursors);
      // The retail key is the one the start-up code obeys, so it wins when present.
      a.HiRes = GameRegistry.ReadIntAt(GameRegistry.RetailKey(game.ExeBaseName), GameRegistry.HiRes) ?? a.Registry.GetInt(GameRegistry.HiRes);

      string compat = Path.Combine(game.Folder, CompatConfig.FileName);
      if (System.IO.File.Exists(compat))
      {
        try
        {
          string text = System.IO.File.ReadAllText(compat, CompatConfig.FileEncoding);
          a.HasCompat = true;
          a.CompatModified = CompatConfig.IsModified(text);
          a.CompatControlsHiRes = CompatConfig.ControlsHiRes(text);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
      }

      var store = new BackupStore(game);
      a.HasBackup = store.Exists;
      a.HasOriginalBackup = store.HasOriginalExe;
      a.IsRunning = IsRunning(game);
      a.State = Classify(a);
      return a;
    }

    static GameState Classify(GameAnalysis a)
    {
      if (a.Error != null) return GameState.Unreadable;
      if (a.Scan.Sites.Count == 0) return GameState.Unrecognised;
      bool failing = !string.IsNullOrEmpty(a.FailureReason);
      if (a.Scan.Sites.Any(s => s.Patched)) return failing ? GameState.FixedButFailing : GameState.Fixed;
      if (a.HasBackup) return GameState.Reverted;
      return failing ? GameState.Blocked : GameState.Optional;
    }

    static bool MentionsSteamApi(GameFile file)
    {
      foreach (string name in new[] { "steam_api.dll", "STEAM_API.DLL", "Steam_api.dll" })
        if (ByteSearch.IndexOf(file.Data, Encoding.ASCII.GetBytes(name), file.Game.Start, file.GameEnd) >= 0)
          return true;
      return false;
    }

    public static bool IsRunning(GameInstall game)
    {
      try
      {
        foreach (var process in Process.GetProcessesByName(game.ExeBaseName))
        {
          using (process)
          {
            try
            {
              if (string.Equals(process.MainModule?.FileName, game.ExePath, StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is InvalidOperationException)
            {
              return true; // cannot see its path; a program of that name is running, so be careful
            }
          }
        }
      }
      catch (InvalidOperationException) { }
      return false;
    }

    /// <summary>Applies the chosen fixes to the installed game. Everything it changes is backed up first.</summary>
    public static void Fix(GameInstall game, FixOptions options, Action<string> log)
    {
      if (IsRunning(game)) throw new PatchException("The game is running. Close it, then try again.");

      byte[] original = System.IO.File.ReadAllBytes(game.ExePath);
      var file = GameFile.Load(original);
      var scan = CheckFinder.Scan(file);
      var registry = GameRegistry.Find(game.ExeBaseName);
      string compatPath = Path.Combine(game.Folder, CompatConfig.FileName);
      string compatText = System.IO.File.Exists(compatPath) ? System.IO.File.ReadAllText(compatPath, CompatConfig.FileEncoding) : null;
      string steamApiPath = Path.Combine(game.Folder, "steam_api.dll");
      string steamApiBefore = BackupStore.Sha256OfFile(steamApiPath);

      BackUp(game, original, scan, registry, compatPath, compatText, log);

      // 1. The game file.
      var wanted = new List<PatchSite>();
      if (options.Enable3D)
      {
        if (scan.Found(CheckKind.VideoMemory)) wanted.AddRange(scan.For(CheckKind.VideoMemory));
        else log("The video memory check was not found in this version, so the game file was left as it is.");
      }
      if (options.RemoveCardWarning) wanted.AddRange(scan.For(CheckKind.VideoCard));

      var depth = options.FullScreen32Bit ? FullScreenDepth.Find(file) : null;
      bool changesDepth = depth != null && !depth.Is32Bit;
      // Both parts or neither: without page flipping the frames carry no cursor, so the thread fix alone would hide it.
      bool olderEngine = !FullScreenDepth.UsesDirect3D9(file);
      var cursorThread = options.SmoothGameCursor && olderEngine ? CursorThreadPatch.Find(file) : null;
      var tabletFlip = options.SmoothGameCursor && olderEngine ? TabletFlipPatch.Find(file) : null;
      if (cursorThread == null || tabletFlip == null) { cursorThread = null; tabletFlip = null; }
      bool changesCursor = cursorThread != null && (!cursorThread.IsPatched || !tabletFlip.IsPatched);
      var stretch = olderEngine ? StretchPatch.Find(file) : null;
      bool addsStretch = stretch != null && options.StretchToFill && !stretch.IsPatched;
      bool removesStretch = stretch != null && !options.StretchToFill && stretch.IsPatched;
      bool changesFile = wanted.Any(s => !s.Patched) || changesDepth || changesCursor || addsStretch || removesStretch;
      if (changesFile || scan.Sites.Any(s => s.Patched))
      {
        // A changed file must also pass the game's own "has this file been changed" check.
        wanted.AddRange(scan.For(CheckKind.Signature));
        if (changesFile && !scan.Found(CheckKind.Signature))
          log("Note: this version's file-change check was not found. If the game will not start, press Undo.");
      }

      if (wanted.Any(s => !s.Patched) || changesDepth || changesCursor || addsStretch || removesStretch)
      {
        byte[] patched = Patcher.Apply(original, wanted);
        if (changesDepth) patched = depth.ApplyTo(patched);
        if (changesCursor) patched = tabletFlip.ApplyTo(cursorThread.ApplyTo(patched));
        if (addsStretch) patched = stretch.ApplyTo(patched);
        if (removesStretch)
        {
          var store = new BackupStore(game);
          patched = stretch.RestoreFrom(patched, store.HasOriginalExe ? System.IO.File.ReadAllBytes(store.ExeFile) : null);
        }
        var patchedFile = GameFile.Load(patched);
        var check = CheckFinder.Scan(patchedFile);
        foreach (var kind in wanted.Select(s => s.Check).Distinct())
          if (!check.IsPatched(kind))
            throw new PatchException("The patch did not verify (" + kind + "), so nothing was written.");
        if (changesDepth && FullScreenDepth.Find(patchedFile)?.Is32Bit != true)
          throw new PatchException("The full-screen colour change did not verify, so nothing was written.");
        if (changesCursor && (CursorThreadPatch.Find(patchedFile)?.IsPatched != true || TabletFlipPatch.Find(patchedFile)?.IsPatched != true))
          throw new PatchException("The cursor change did not verify, so nothing was written.");
        if ((addsStretch || removesStretch) && StretchPatch.Find(patchedFile)?.IsPatched != options.StretchToFill)
          throw new PatchException("The stretch change did not verify, so nothing was written.");
        ReplaceFile(game.ExePath, patched);
        var parts = wanted.Where(s => !s.Patched).Select(s => Describe(s.Check)).Distinct().ToList();
        if (changesDepth) parts.Add("32-bit colour in full screen");
        if (changesCursor) parts.Add("smooth game cursor");
        if (addsStretch) parts.Add("stretch to fill the screen");
        if (removesStretch) parts.Add("black bars restored (no stretch)");
        log("Game file patched (" + string.Join(", ", parts) + ").");
      }
      else if (wanted.Count > 0)
      {
        log("Game file is already patched.");
      }

      // 2. Settings the game keeps in the registry.
      if (registry.Exists)
      {
        if (options.Enable3D)
        {
          registry.ClearTest3D();
          registry.SetInt(GameRegistry.Is3D, 1);
          log("3D turned on. The first start afterwards re-tests your graphics card, so give it one full start before judging.");
        }
        // A display change left unconfirmed makes the game undo it on the next start.
        if (registry.GetInt(GameRegistry.NeedsConfirmation) == 1)
          registry.SetInt(GameRegistry.NeedsConfirmation, 0);
        // Left at 1 when the game crashed or froze; the game may then start in a cautious mode.
        // Fix only runs while the game is closed, so clearing it is safe.
        if (registry.GetInt("InProgress") == 1 && registry.SetInt("InProgress", 0))
          log("Cleared the game's \"last run crashed\" flag.");
        bool smoothCursorAvailable = cursorThread != null;
        bool gameCursor = options.Cursor == CursorChoice.Game
          || (options.Cursor == CursorChoice.Recommended && (FullScreenDepth.UsesDirect3D9(file) || smoothCursorAvailable));
        if (registry.SetInt(GameRegistry.CustomCursors, gameCursor ? 1 : 0))
          log(gameCursor ? "The game's own cursor turned on." : "Windows cursor turned on (smooth in full screen).");
        if (options.Screen != ScreenChoice.Keep)
        {
          registry.SetInt(GameRegistry.ScreenMode, options.Screen == ScreenChoice.FullScreen ? 1 : 0);
          log(options.Screen == ScreenChoice.FullScreen ? "Set to start full screen." : "Set to start in a window.");
        }
      }
      else
      {
        log("This game has no saved settings yet. Start it once, close it, then press Fix again to apply the settings.");
      }

      // 3. The compatibility script and high-resolution art.
      bool hiRes = options.HiRes && (registry.GetInt(GameRegistry.HiRes) != null || (compatText != null && CompatConfig.ControlsHiRes(compatText)));
      if (hiRes)
      {
        if (registry.Exists) registry.SetInt(GameRegistry.HiRes, 1);
        // The start-up code reads high resolution from the retail key, whatever the store build.
        string retail = GameRegistry.RetailKey(game.ExeBaseName);
        if (!GameRegistry.KeyExists(retail))
        {
          var store = new BackupStore(game);
          var info = store.Load();
          if (info != null && !info.CreatedKeys.Contains(retail))
          {
            info.CreatedKeys.Add(retail);
            store.Save(info);
          }
        }
        GameRegistry.WriteIntAt(retail, GameRegistry.HiRes, 1);
        log("High-resolution graphics turned on.");
      }
      if (compatText != null && (options.Enable3D || hiRes))
      {
        var changed = new List<string>();
        string rewritten = CompatConfig.Rewrite(compatText, true, hiRes, changed);
        if (rewritten != compatText)
        {
          ReplaceFile(compatPath, CompatConfig.FileEncoding.GetBytes(rewritten));
          log("compat.cfg updated (" + string.Join(", ", changed) + ").");
        }
      }

      // 4. Steam features must be exactly as they were.
      if (steamApiBefore != null)
      {
        if (BackupStore.Sha256OfFile(steamApiPath) == steamApiBefore)
          log("Steam file (steam_api.dll) untouched. Keep starting the game from Steam so achievements keep working.");
        else
          log("Warning: steam_api.dll changed while fixing. The tool does not write to it; check your game files.");
      }
    }

    static void BackUp(GameInstall game, byte[] original, CheckScan scan, GameRegistry registry, string compatPath, string compatText, Action<string> log)
    {
      var store = new BackupStore(game);
      bool pristineExe = !scan.Sites.Any(s => s.Patched);
      bool pristineCompat = compatText != null && !CompatConfig.IsModified(compatText);
      string sha = BackupStore.Sha256(original);
      var info = store.Load();
      bool isNew = info == null;

      if (isNew)
      {
        info = new BackupInfo
        {
          ToolVersion = ToolVersion,
          CreatedUtc = DateTime.UtcNow.ToString("u"),
          ExePath = game.ExePath,
          Registry = registry.Snapshot(),
        };
      }

      Directory.CreateDirectory(store.Folder);
      if (pristineExe && (isNew || info.ExeSha256 != sha || !store.HasOriginalExe))
      {
        // Also taken again after a Steam update, so Undo returns the newest original.
        System.IO.File.WriteAllBytes(store.ExeFile, original);
        info.ExeSha256 = sha;
      }
      else if (isNew)
      {
        log("This game file was already patched by something else, so its original cannot be saved. Undo will restore settings only; use Steam's \"Verify integrity of game files\" to get the original file back.");
      }
      if (pristineCompat)
      {
        System.IO.File.WriteAllBytes(store.CompatFile, CompatConfig.FileEncoding.GetBytes(compatText));
        info.HasCompat = true;
      }
      store.Save(info);
      if (isNew) log("Backup saved.");
    }

    /// <summary>Puts the game back the way it was before the first fix.</summary>
    public static void Undo(GameInstall game, Action<string> log)
    {
      var store = new BackupStore(game);
      var info = store.Load();
      if (info == null) throw new PatchException("There is nothing to undo for this game.");
      if (IsRunning(game)) throw new PatchException("The game is running. Close it, then try again.");

      if (store.HasOriginalExe)
      {
        ReplaceFile(game.ExePath, System.IO.File.ReadAllBytes(store.ExeFile));
        log("Original game file restored.");
      }
      else
      {
        log("The original game file was never saved. Use Steam's \"Verify integrity of game files\" to restore it.");
      }

      string compatPath = Path.Combine(game.Folder, CompatConfig.FileName);
      if (info.HasCompat && System.IO.File.Exists(store.CompatFile))
      {
        ReplaceFile(compatPath, System.IO.File.ReadAllBytes(store.CompatFile));
        log("Original compat.cfg restored.");
      }

      GameRegistry.Restore(info.Registry);
      foreach (string created in info.CreatedKeys ?? new List<string>())
        GameRegistry.DeleteCreatedKey(created);
      log("Settings restored.");
      store.Delete();
    }

    /// <summary>Starts the game the way that keeps Steam features working.</summary>
    public static void Play(GameInstall game)
    {
      var start = game.IsSteam
        ? new ProcessStartInfo("steam://rungameid/" + game.SteamAppId) { UseShellExecute = true }
        : new ProcessStartInfo(game.ExePath) { UseShellExecute = true, WorkingDirectory = game.Folder };
      using (Process.Start(start)) { }
    }

    static void ReplaceFile(string path, byte[] content)
    {
      string temp = path + ".popcappatches.tmp";
      try
      {
        System.IO.File.WriteAllBytes(temp, content);
        if (System.IO.File.Exists(path)) System.IO.File.Replace(temp, path, null, true);
        else System.IO.File.Move(temp, path);
      }
      catch (UnauthorizedAccessException e)
      {
        TryDelete(temp);
        throw new PatchException("Windows would not let the tool change " + Path.GetFileName(path) + ". Close the game and Steam's file check, or run the tool as administrator.", e);
      }
      catch (IOException e)
      {
        TryDelete(temp);
        throw new PatchException("Could not write " + Path.GetFileName(path) + ": " + e.Message, e);
      }
    }

    static void TryDelete(string path)
    {
      try { if (System.IO.File.Exists(path)) System.IO.File.Delete(path); }
      catch (IOException) { }
      catch (UnauthorizedAccessException) { }
    }

    public static string Describe(CheckKind kind)
    {
      switch (kind)
      {
        case CheckKind.Signature: return "file-change check";
        case CheckKind.VideoMemory: return "video memory check";
        default: return "video card warning";
      }
    }
  }
}
