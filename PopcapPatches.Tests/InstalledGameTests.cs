using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using PopcapPatches.Core;
using Xunit;

namespace PopcapPatches.Tests
{
  /// <summary>
  /// Runs against real game files when they are installed, and passes
  /// trivially when they are not. Installed games are only ever read; all
  /// writing happens on copies in a temporary folder.
  /// </summary>
  public class InstalledGameTests
  {
    static readonly string Common = @"C:\Program Files (x86)\Steam\steamapps\common";

    public static IEnumerable<object[]> Games() => new[]
    {
      new object[] { @"Zuma Deluxe\Zuma.exe" },
      new object[] { @"Zuma's Revenge\ZumasRevenge.exe" },
      new object[] { @"Plants Vs Zombies\PlantsVsZombies.exe" },
    };

    static byte[] ReadIfInstalled(string relative)
    {
      string path = Path.Combine(Common, relative);
      return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    [Theory]
    [MemberData(nameof(Games))]
    public void All_checks_are_found_once_and_patch_verifies(string relative)
    {
      byte[] data = ReadIfInstalled(relative);
      if (data == null) return;

      var file = GameFile.Load(data);
      Assert.True(file.IsWrapped);
      var scan = CheckFinder.Scan(file);
      foreach (CheckKind kind in Enum.GetValues(typeof(CheckKind)))
      {
        Assert.Single(scan.For(kind));
        Assert.False(scan.IsPatched(kind));
      }

      byte[] patched = Patcher.Apply(data, scan.Sites);
      int changedBytes = data.Zip(patched, (a, b) => a != b ? 1 : 0).Sum();
      Assert.InRange(changedBytes, 3, 7);
      // Only bytes inside the embedded game change; the launcher and its signature block are untouched.
      for (int i = 0; i < file.Game.Start; i++) Assert.Equal(data[i], patched[i]);

      var rescan = CheckFinder.Scan(GameFile.Load(patched));
      foreach (CheckKind kind in Enum.GetValues(typeof(CheckKind)))
        Assert.True(rescan.IsPatched(kind), kind + " should read as patched");
      Assert.Equal(patched, Patcher.Apply(patched, rescan.Sites));
    }

    [Theory]
    [MemberData(nameof(Games))]
    public void Matches_original_tool_where_original_patterns_worked(string relative)
    {
      byte[] data = ReadIfInstalled(relative);
      if (data == null) return;
      var scan = CheckFinder.Scan(GameFile.Load(data));
      byte[] ours = Patcher.Apply(data, scan.Sites);
      byte[] theirs = OriginalTool(data);
      if (theirs == null) return; // the original tool could not patch this game at all
      Assert.Equal(theirs, ours);
    }

    /// <summary>A faithful port of the 2020 tool's three patches, used as a reference.</summary>
    static byte[] OriginalTool(byte[] input)
    {
      string hex = BitConverter.ToString(input).Replace("-", "");
      int Find(string regex)
      {
        var matches = System.Text.RegularExpressions.Regex.Matches(hex, regex);
        return matches.Count == 1 ? matches[0].Index / 2 : -1;
      }
      int sig = Find("C.{1}FFD284C00F.{2}.{2}.{2}000068");
      int vmem = Find("FFC1E814.{24}73");
      int vcard = Find("8B.{2}50EB038D.{12}FFFF84C075");
      if (sig < 0 || vmem < 0 || vcard < 0) return null;

      var output = (byte[])input.Clone();
      int s = sig + 5;
      output[s] = 0xE9;
      output[s + 1] = (byte)(output[s + 2] + 1);
      output[s + 2] = output[s + 3];
      output[s + 3] = 0;
      output[s + 5] = 0x90;
      output[vmem + 16] = 0xEB;
      output[vcard + 16] = 0xEB;
      return output;
    }
  }

  /// <summary>
  /// Fix followed by Undo on a copy of Zuma's Revenge, with its settings in a
  /// throwaway registry key and backups in a temporary folder. The real game
  /// and its settings are never touched.
  /// </summary>
  public class FixUndoRoundTripTests : IDisposable
  {
    const string FakeName = "PopcapPatchesSelfTest";
    const string FakeKey = @"Software\SteamPopCap\" + FakeName;
    readonly string temp = Path.Combine(Path.GetTempPath(), "PopcapPatchesTest-" + Guid.NewGuid().ToString("N").Substring(0, 8));
    readonly string originalRoot = BackupStore.Root;

    public void Dispose()
    {
      BackupStore.Root = originalRoot;
      Registry.CurrentUser.DeleteSubKeyTree(FakeKey, false);
      if (Directory.Exists(temp)) Directory.Delete(temp, true);
    }

    [Fact]
    public void Fix_then_undo_restores_everything_and_keeps_player_settings()
    {
      string source = @"C:\Program Files (x86)\Steam\steamapps\common\Zuma's Revenge";
      if (!File.Exists(Path.Combine(source, "ZumasRevenge.exe"))) return;

      string gameFolder = Path.Combine(temp, "game");
      Directory.CreateDirectory(gameFolder);
      BackupStore.Root = Path.Combine(temp, "backups");
      string exe = Path.Combine(gameFolder, FakeName + ".exe");
      File.Copy(Path.Combine(source, "ZumasRevenge.exe"), exe);
      File.Copy(Path.Combine(source, "compat.cfg"), Path.Combine(gameFolder, "compat.cfg"));
      File.WriteAllBytes(Path.Combine(gameFolder, "steam_api.dll"), new byte[] { 1, 2, 3 });
      byte[] exeBefore = File.ReadAllBytes(exe);
      string compatBefore = File.ReadAllText(Path.Combine(gameFolder, "compat.cfg"));

      using (var key = Registry.CurrentUser.CreateSubKey(FakeKey))
      {
        key.SetValue("ScreenMode", 1, RegistryValueKind.DWord);
        key.SetValue("Is3D", 0, RegistryValueKind.DWord);
        key.SetValue("CustomCursors", 0, RegistryValueKind.DWord);
        key.SetValue("MusicVolume", 85, RegistryValueKind.DWord);
        key.SetValue("LastUser", "Player", RegistryValueKind.String);
        using (var test = key.CreateSubKey("Test3D"))
          test.SetValue("FailureReason", "Not enough video memory.", RegistryValueKind.String);
      }

      var game = new GameInstall { Name = "Self test", ExePath = exe };
      Assert.Equal(GameState.Blocked, GameFixer.Analyze(game).State);

      var log = new List<string>();
      GameFixer.Fix(game, new FixOptions { Screen = ScreenChoice.Windowed }, log.Add);

      var fixedState = GameFixer.Analyze(game);
      Assert.Equal(GameState.Fixed, fixedState.State);
      Assert.True(fixedState.Scan.Sites.All(s => s.Patched));
      Assert.True(fixedState.CompatModified);
      using (var key = Registry.CurrentUser.OpenSubKey(FakeKey))
      {
        Assert.Equal(1, key.GetValue("Is3D"));
        Assert.Equal(1, key.GetValue("CustomCursors"));
        Assert.Equal(0, key.GetValue("ScreenMode"));
        Assert.Equal(1, key.GetValue("HiRes")); // compat.cfg controls hi-res in this game
        Assert.DoesNotContain("Test3D", key.GetSubKeyNames());
        // The player changes their volume while the game is fixed.
        Registry.CurrentUser.OpenSubKey(FakeKey, true).SetValue("MusicVolume", 40, RegistryValueKind.DWord);
      }
      Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(Path.Combine(gameFolder, "steam_api.dll")));
      Assert.Contains(log, l => l.Contains("steam_api.dll) untouched"));

      // Fixing again is harmless.
      GameFixer.Fix(game, new FixOptions { Screen = ScreenChoice.Windowed }, log.Add);
      Assert.Equal(GameState.Fixed, GameFixer.Analyze(game).State);

      GameFixer.Undo(game, log.Add);

      Assert.Equal(exeBefore, File.ReadAllBytes(exe));
      Assert.Equal(compatBefore, File.ReadAllText(Path.Combine(gameFolder, "compat.cfg")));
      using (var key = Registry.CurrentUser.OpenSubKey(FakeKey))
      {
        Assert.Equal(0, key.GetValue("Is3D"));
        Assert.Equal(0, key.GetValue("CustomCursors"));
        Assert.Equal(1, key.GetValue("ScreenMode"));
        Assert.Null(key.GetValue("HiRes"));
        Assert.Equal(40, key.GetValue("MusicVolume")); // the player's later change survives Undo
        Assert.Equal("Player", key.GetValue("LastUser"));
        using (var test = key.OpenSubKey("Test3D"))
          Assert.Equal("Not enough video memory.", test.GetValue("FailureReason"));
      }
      Assert.False(new BackupStore(game).Exists);
      Assert.Equal(GameState.Blocked, GameFixer.Analyze(game).State);
    }

    [Fact]
    public void Steam_restoring_the_original_file_is_detected_and_refixable()
    {
      string source = @"C:\Program Files (x86)\Steam\steamapps\common\Zuma's Revenge\ZumasRevenge.exe";
      if (!File.Exists(source)) return;

      Directory.CreateDirectory(temp);
      BackupStore.Root = Path.Combine(temp, "backups");
      string exe = Path.Combine(temp, FakeName + ".exe");
      File.Copy(source, exe);
      Registry.CurrentUser.CreateSubKey(FakeKey).Dispose();
      var game = new GameInstall { Name = "Self test", ExePath = exe };

      GameFixer.Fix(game, new FixOptions(), _ => { });
      File.Copy(source, exe, true); // what "Verify integrity of game files" does
      Assert.Equal(GameState.Reverted, GameFixer.Analyze(game).State);

      GameFixer.Fix(game, new FixOptions(), _ => { });
      Assert.Equal(GameState.Fixed, GameFixer.Analyze(game).State);
      GameFixer.Undo(game, _ => { });
      Assert.Equal(File.ReadAllBytes(source), File.ReadAllBytes(exe));
    }
  }
}
