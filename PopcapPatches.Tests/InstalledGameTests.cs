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

    static byte[] ReadIfInstalled(string relative) => Originals.Get(Path.Combine(Common, relative));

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
  /// The unpatched bytes of an installed game: the installed file when it is
  /// untouched, otherwise the original this tool backed up, otherwise null.
  /// </summary>
  static class Originals
  {
    public static byte[] Get(string path)
    {
      if (!File.Exists(path)) return null;
      byte[] data = File.ReadAllBytes(path);
      if (!CheckFinder.Scan(GameFile.Load(data)).Sites.Any(s => s.Patched)) return data;

      string backups = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PopcapPatches", "Backups");
      if (!Directory.Exists(backups)) return null;
      foreach (string folder in Directory.GetDirectories(backups, Path.GetFileNameWithoutExtension(path) + "-*"))
      {
        string original = Path.Combine(folder, "original.exe");
        if (File.Exists(original)) return File.ReadAllBytes(original);
      }
      return null;
    }

    /// <summary>The game's original compat.cfg text, from the game folder or this tool's backup.</summary>
    public static string GetCompat(string exePath)
    {
      string path = Path.Combine(Path.GetDirectoryName(exePath), CompatConfig.FileName);
      if (!File.Exists(path)) return null;
      string text = File.ReadAllText(path, CompatConfig.FileEncoding);
      if (!CompatConfig.IsModified(text)) return text;
      string backups = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PopcapPatches", "Backups");
      if (!Directory.Exists(backups)) return null;
      foreach (string folder in Directory.GetDirectories(backups, Path.GetFileNameWithoutExtension(exePath) + "-*"))
      {
        string original = Path.Combine(folder, CompatConfig.FileName);
        if (File.Exists(original)) return File.ReadAllText(original, CompatConfig.FileEncoding);
      }
      return null;
    }
  }

  /// <summary>
  /// Fix followed by Undo on a copy of Zuma's Revenge, with its settings in a
  /// throwaway registry key and backups in a temporary folder. The real game
  /// and its settings are never touched.
  /// </summary>
  [Collection("Shared backup folder and registry")]
  public class FixUndoRoundTripTests : IDisposable
  {
    const string FakeName = "PopcapPatchesSelfTest";
    const string FakeKey = @"Software\SteamPopCap\" + FakeName;
    const string FakeRetailKey = @"Software\PopCap\" + FakeName;
    readonly string temp = Path.Combine(Path.GetTempPath(), "PopcapPatchesTest-" + Guid.NewGuid().ToString("N").Substring(0, 8));
    readonly string originalRoot = BackupStore.Root;

    public void Dispose()
    {
      BackupStore.Root = originalRoot;
      Registry.CurrentUser.DeleteSubKeyTree(FakeKey, false);
      Registry.CurrentUser.DeleteSubKeyTree(FakeRetailKey, false);
      if (Directory.Exists(temp)) Directory.Delete(temp, true);
    }

    [Fact]
    public void Fix_then_undo_restores_everything_and_keeps_player_settings()
    {
      string source = @"C:\Program Files (x86)\Steam\steamapps\common\Zuma's Revenge";
      byte[] originalExe = Originals.Get(Path.Combine(source, "ZumasRevenge.exe"));
      string originalCompat = Originals.GetCompat(Path.Combine(source, "ZumasRevenge.exe"));
      if (originalExe == null || originalCompat == null) return;

      string gameFolder = Path.Combine(temp, "game");
      Directory.CreateDirectory(gameFolder);
      BackupStore.Root = Path.Combine(temp, "backups");
      string exe = Path.Combine(gameFolder, FakeName + ".exe");
      File.WriteAllBytes(exe, originalExe);
      File.WriteAllText(Path.Combine(gameFolder, "compat.cfg"), originalCompat, CompatConfig.FileEncoding);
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
        key.SetValue("NeedsConfirmation", 1, RegistryValueKind.DWord);
        key.SetValue("InProgress", 1, RegistryValueKind.DWord);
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
        Assert.Equal(0, key.GetValue("NeedsConfirmation"));
        Assert.Equal(0, key.GetValue("InProgress"));
        Assert.DoesNotContain("Test3D", key.GetSubKeyNames());
        // The start-up code reads hi-res from the retail key, so it must be set there too.
        using (var retail = Registry.CurrentUser.OpenSubKey(FakeRetailKey))
          Assert.Equal(1, retail.GetValue("HiRes"));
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
        Assert.Equal(1, key.GetValue("NeedsConfirmation"));
        Assert.Equal(40, key.GetValue("MusicVolume")); // the player's later change survives Undo
        Assert.Equal("Player", key.GetValue("LastUser"));
        using (var test = key.OpenSubKey("Test3D"))
          Assert.Equal("Not enough video memory.", test.GetValue("FailureReason"));
      }
      Assert.Null(Registry.CurrentUser.OpenSubKey(FakeRetailKey)); // the key the fix created is gone
      Assert.False(new BackupStore(game).Exists);
      Assert.Equal(GameState.Blocked, GameFixer.Analyze(game).State);
    }

    [Fact]
    public void Steam_restoring_the_original_file_is_detected_and_refixable()
    {
      string source = @"C:\Program Files (x86)\Steam\steamapps\common\Zuma's Revenge\ZumasRevenge.exe";
      byte[] original = Originals.Get(source);
      if (original == null) return;

      Directory.CreateDirectory(temp);
      BackupStore.Root = Path.Combine(temp, "backups");
      string exe = Path.Combine(temp, FakeName + ".exe");
      File.WriteAllBytes(exe, original);
      Registry.CurrentUser.CreateSubKey(FakeKey).Dispose();
      var game = new GameInstall { Name = "Self test", ExePath = exe };

      GameFixer.Fix(game, new FixOptions(), _ => { });
      File.WriteAllBytes(exe, original); // what "Verify integrity of game files" does
      Assert.Equal(GameState.Reverted, GameFixer.Analyze(game).State);

      GameFixer.Fix(game, new FixOptions(), _ => { });
      Assert.Equal(GameState.Fixed, GameFixer.Analyze(game).State);
      GameFixer.Undo(game, _ => { });
      Assert.Equal(original, File.ReadAllBytes(exe));
    }
  }
}

namespace PopcapPatches.Tests
{
  [Collection("Shared backup folder and registry")]
  public class FullScreenDepthTests : IDisposable
  {
    static readonly string Common = @"C:\Program Files (x86)\Steam\steamapps\common";
    const string FakeName = "PopcapPatchesDepthTest";
    const string FakeKey = @"Software\Steam\" + FakeName;
    readonly string temp = Path.Combine(Path.GetTempPath(), "PopcapPatchesDepth-" + Guid.NewGuid().ToString("N").Substring(0, 8));
    readonly string originalRoot = BackupStore.Root;

    public void Dispose()
    {
      BackupStore.Root = originalRoot;
      Registry.CurrentUser.DeleteSubKeyTree(FakeKey, false);
      if (Directory.Exists(temp)) Directory.Delete(temp, true);
    }

    [Fact]
    public void Zuma_Deluxe_asks_for_16_bit_and_newer_games_are_left_alone()
    {
      byte[] deluxe = Originals.Get(Path.Combine(Common, @"Zuma Deluxe\Zuma.exe"));
      if (deluxe != null)
      {
        var depth = FullScreenDepth.Find(GameFile.Load(deluxe));
        Assert.NotNull(depth);
        Assert.Equal(16, depth.Bits);
        var patched = FullScreenDepth.Find(GameFile.Load(depth.ApplyTo(deluxe)));
        Assert.True(patched.Is32Bit);
      }
      byte[] revenge = Originals.Get(Path.Combine(Common, @"Zuma's Revenge\ZumasRevenge.exe"));
      if (revenge != null)
        Assert.Null(FullScreenDepth.Find(GameFile.Load(revenge))); // Direct3D 9 engine picks its own mode
      byte[] pvz = Originals.Get(Path.Combine(Common, @"Plants Vs Zombies\PlantsVsZombies.exe"));
      if (pvz != null)
        Assert.Null(FullScreenDepth.Find(GameFile.Load(pvz)));
    }

    [Fact]
    public void Fixing_Zuma_Deluxe_sets_32_bit_full_screen_and_a_smooth_game_cursor_then_undo_restores()
    {
      byte[] original = Originals.Get(Path.Combine(Common, @"Zuma Deluxe\Zuma.exe"));
      if (original == null) return;

      Directory.CreateDirectory(temp);
      BackupStore.Root = Path.Combine(temp, "backups");
      string exe = Path.Combine(temp, FakeName + ".exe");
      File.WriteAllBytes(exe, original);
      using (var key = Registry.CurrentUser.CreateSubKey(FakeKey))
      {
        key.SetValue("ScreenMode", 0, RegistryValueKind.DWord);
        key.SetValue("CustomCursors", 1, RegistryValueKind.DWord);
        key.SetValue("Is3D", 1, RegistryValueKind.DWord);
      }
      var game = new GameInstall { Name = "Depth test", ExePath = exe };

      var before = GameFixer.Analyze(game);
      Assert.False(before.UsesDirect3D9);
      Assert.False(before.Depth.Is32Bit);

      var log = new List<string>();
      GameFixer.Fix(game, new FixOptions(), log.Add);

      var after = GameFixer.Analyze(game);
      Assert.True(after.Depth.Is32Bit);
      Assert.True(after.Scan.Sites.All(s => s.Patched));
      Assert.Contains(log, l => l.Contains("32-bit colour in full screen"));
      Assert.True(after.CursorThread.IsPatched);
      Assert.True(after.TabletFlip.IsPatched);
      Assert.True(after.CursorSmoothed);
      Assert.Contains(log, l => l.Contains("smooth game cursor"));
      using (var key = Registry.CurrentUser.OpenSubKey(FakeKey))
        Assert.Equal(1, key.GetValue("CustomCursors")); // the game's own cursor, now drawn with each frame

      // Only the expected bytes differ: three jumps (8 bytes), the colour depth and the cursor jump.
      byte[] patched = File.ReadAllBytes(exe);
      Assert.Equal(original.Length, patched.Length);
      // Jumps (8), colour depth (1), Tablet PC no-ops (6) and the rewritten idle branch of the cursor thread (up to 23).
      Assert.InRange(original.Zip(patched, (x, y) => x != y ? 1 : 0).Sum(), 15, 40);
      // The idle branch now reads: mov byte [esi+0x501], 1 ; jmp short to the store branch.
      Assert.Equal(0x501, after.CursorThread.DirtyFlag);
      int branch = after.CursorThread.Offset + 2;
      Assert.Equal(new byte[] { 0xC6, 0x86, 0x01, 0x05, 0x00, 0x00, 0x01, 0xEB }, patched.Skip(branch).Take(8).ToArray());
      Assert.Equal(0x76, patched[after.CursorThread.Offset]); // the idle test itself is kept

      GameFixer.Undo(game, log.Add);
      Assert.Equal(original, File.ReadAllBytes(exe));
      using (var key = Registry.CurrentUser.OpenSubKey(FakeKey))
        Assert.Equal(1, key.GetValue("CustomCursors"));
    }

    [Fact]
    public void Without_the_cursor_fix_the_windows_cursor_is_recommended()
    {
      byte[] original = Originals.Get(Path.Combine(Common, @"Zuma Deluxe\Zuma.exe"));
      if (original == null) return;
      Directory.CreateDirectory(temp);
      BackupStore.Root = Path.Combine(temp, "backups");
      string exe = Path.Combine(temp, FakeName + ".exe");
      File.WriteAllBytes(exe, original);
      using (var key = Registry.CurrentUser.CreateSubKey(FakeKey)) key.SetValue("CustomCursors", 1, RegistryValueKind.DWord);
      var game = new GameInstall { Name = "Depth test", ExePath = exe };

      GameFixer.Fix(game, new FixOptions { SmoothGameCursor = false }, _ => { });
      using (var key = Registry.CurrentUser.OpenSubKey(FakeKey))
        Assert.Equal(0, key.GetValue("CustomCursors"));
      Assert.False(GameFixer.Analyze(game).CursorThread.IsPatched);
      Assert.False(GameFixer.Analyze(game).TabletFlip.IsPatched);
    }

    [Fact]
    public void Stretch_to_fill_is_optional_and_can_be_turned_off_again()
    {
      byte[] original = Originals.Get(Path.Combine(Common, @"Zuma Deluxe\Zuma.exe"));
      if (original == null) return;
      Directory.CreateDirectory(temp);
      BackupStore.Root = Path.Combine(temp, "backups");
      string exe = Path.Combine(temp, FakeName + ".exe");
      File.WriteAllBytes(exe, original);
      Registry.CurrentUser.CreateSubKey(FakeKey).Dispose();
      var game = new GameInstall { Name = "Depth test", ExePath = exe };

      GameFixer.Fix(game, new FixOptions(), _ => { });
      Assert.False(GameFixer.Analyze(game).Stretch.IsPatched); // off by default

      GameFixer.Fix(game, new FixOptions { StretchToFill = true }, _ => { });
      var stretched = GameFixer.Analyze(game);
      Assert.True(stretched.Stretch.IsPatched);
      byte[] bytes = File.ReadAllBytes(exe);
      // mov [edi+0xA8], ebx ; mov [edi+0xA4], 0 ; xor eax, eax
      Assert.Equal(new byte[] { 0x89, 0x9F, 0xA8, 0x00, 0x00, 0x00, 0xC7, 0x87, 0xA4, 0x00, 0x00, 0x00, 0, 0, 0, 0, 0x33, 0xC0 },
        bytes.Skip(stretched.Stretch.Offset).Take(18).ToArray());

      GameFixer.Fix(game, new FixOptions { StretchToFill = false }, _ => { });
      var unstretched = GameFixer.Analyze(game);
      Assert.False(unstretched.Stretch.IsPatched);
      Assert.Equal(original.Skip(unstretched.Stretch.Offset).Take(39), File.ReadAllBytes(exe).Skip(unstretched.Stretch.Offset).Take(39));

      GameFixer.Undo(game, _ => { });
      Assert.Equal(original, File.ReadAllBytes(exe));
    }

    [Fact]
    public void The_game_cursor_can_be_chosen_explicitly()
    {
      byte[] original = Originals.Get(Path.Combine(Common, @"Zuma Deluxe\Zuma.exe"));
      if (original == null) return;
      Directory.CreateDirectory(temp);
      BackupStore.Root = Path.Combine(temp, "backups");
      string exe = Path.Combine(temp, FakeName + ".exe");
      File.WriteAllBytes(exe, original);
      Registry.CurrentUser.CreateSubKey(FakeKey).Dispose();
      var game = new GameInstall { Name = "Depth test", ExePath = exe };

      GameFixer.Fix(game, new FixOptions { Cursor = CursorChoice.Game, FullScreen32Bit = false }, _ => { });
      using (var key = Registry.CurrentUser.OpenSubKey(FakeKey))
        Assert.Equal(1, key.GetValue("CustomCursors"));
      Assert.False(GameFixer.Analyze(game).Depth.Is32Bit);
    }
  }
}
