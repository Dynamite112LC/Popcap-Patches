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
  /// Game files reported in the original project's issues, which cannot be
  /// stored in this repository. Set POPCAP_EXTRA_GAMES to a folder that holds
  /// them (any layout; files are found by name) to run these tests. Without
  /// it they pass trivially.
  ///   Peggle.exe          Peggle Deluxe, Steam   (upstream issue #1)
  ///   Chuzzle.exe         Chuzzle, Steam         (upstream issues #2, #10)
  ///   BejeweledTwist.exe  Bejeweled Twist, Japan (upstream issue #8)
  /// Files are only read; patching happens on copies.
  /// </summary>
  [Collection("Shared backup folder and registry")]
  public class ExtraGameTests : IDisposable
  {
    const string FakeName = "PopcapPatchesExtraTest";
    const string FakeKey = @"Software\Steam\" + FakeName;
    readonly string temp = Path.Combine(Path.GetTempPath(), "PopcapPatchesExtra-" + Guid.NewGuid().ToString("N").Substring(0, 8));
    readonly string originalRoot = BackupStore.Root;

    public void Dispose()
    {
      BackupStore.Root = originalRoot;
      Registry.CurrentUser.DeleteSubKeyTree(FakeKey, false);
      if (Directory.Exists(temp)) Directory.Delete(temp, true);
    }

    static byte[] Load(string name)
    {
      string folder = Environment.GetEnvironmentVariable("POPCAP_EXTRA_GAMES");
      if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return null;
      string path = Directory.GetFiles(folder, name, SearchOption.AllDirectories).FirstOrDefault();
      return path == null ? null : File.ReadAllBytes(path);
    }

    [Fact]
    public void Peggle_gets_every_check_32_bit_full_screen_and_the_smooth_cursor()
    {
      byte[] data = Load("Peggle.exe");
      if (data == null) return;
      var file = GameFile.Load(data);
      var scan = CheckFinder.Scan(file);
      foreach (CheckKind kind in Enum.GetValues(typeof(CheckKind)))
        Assert.Single(scan.For(kind));
      Assert.Equal(16, FullScreenDepth.Find(file).Bits);
      Assert.NotNull(TabletFlipPatch.Find(file));
      var cursor = CursorThreadPatch.Find(file);
      Assert.NotNull(cursor);
      Assert.Equal(0x501, cursor.DirtyFlag); // not the look-alike store to 0x9C elsewhere in Peggle

      var after = FixCopy("Peggle.exe", data);
      Assert.True(after.Scan.Sites.All(s => s.Patched));
      Assert.True(after.Depth.Is32Bit);
      Assert.True(after.CursorSmoothed);
    }

    [Fact]
    public void Chuzzle_video_memory_check_is_found_despite_the_typo()
    {
      byte[] data = Load("Chuzzle.exe");
      if (data == null) return;
      var scan = CheckFinder.Scan(GameFile.Load(data));
      var site = Assert.Single(scan.For(CheckKind.VideoMemory));
      Assert.Equal(0x73, data[site.Offset]); // jae, a few instructions before the "Not enought video memory" message

      var after = FixCopy("Chuzzle.exe", data);
      Assert.True(after.Scan.IsPatched(CheckKind.VideoMemory));
    }

    [Fact]
    public void Bejeweled_Twist_Japanese_video_checks_are_found()
    {
      byte[] data = Load("BejeweledTwist.exe");
      if (data == null) return;
      var file = GameFile.Load(data);
      Assert.False(file.IsWrapped); // a plain program, no DRM launcher
      var scan = CheckFinder.Scan(file);
      Assert.Single(scan.For(CheckKind.VideoMemory));
      var card = Assert.Single(scan.For(CheckKind.VideoCard)); // guarded by test edx,edx ; jne near
      Assert.Equal(JumpForm.Near, card.Form);

      var after = FixCopy("BejeweledTwist.exe", data);
      Assert.True(after.Scan.IsPatched(CheckKind.VideoMemory));
      Assert.True(after.Scan.IsPatched(CheckKind.VideoCard));
    }

    GameAnalysis FixCopy(string name, byte[] data)
    {
      Directory.CreateDirectory(temp);
      BackupStore.Root = Path.Combine(temp, "backups");
      string exe = Path.Combine(temp, FakeName + ".exe");
      File.WriteAllBytes(exe, data);
      Registry.CurrentUser.CreateSubKey(FakeKey).Dispose();
      var game = new GameInstall { Name = name, ExePath = exe };
      GameFixer.Fix(game, new FixOptions(), _ => { });
      var after = GameFixer.Analyze(game);
      GameFixer.Undo(game, _ => { });
      Assert.Equal(data, File.ReadAllBytes(exe));
      return after;
    }
  }
}
