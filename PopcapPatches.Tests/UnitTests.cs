using System;
using System.Collections.Generic;
using System.Linq;
using PopcapPatches.Core;
using Xunit;

namespace PopcapPatches.Tests
{
  public class MaskedPatternTests
  {
    [Fact]
    public void Wildcards_and_half_bytes_match_whole_bytes_only()
    {
      var pattern = MaskedPattern.Parse("C? FF ?? 84");
      byte[] data = { 0x0C, 0xFF, 0xD2, 0x84, 0xCF, 0xFF, 0x00, 0x84 };
      Assert.Equal(new List<int> { 4 }, pattern.FindAll(data, 0, data.Length, 10));
    }

    [Fact]
    public void Old_star_wildcard_still_parses()
    {
      Assert.True(MaskedPattern.Parse("8B * 50").IsMatch(new byte[] { 0x8B, 0x12, 0x50 }, 0));
    }

    [Theory]
    [InlineData("")]
    [InlineData("8B 5")]
    [InlineData("ZZ")]
    public void Bad_patterns_are_rejected(string text)
    {
      Assert.Throws<FormatException>(() => MaskedPattern.Parse(text));
    }
  }

  public class PatcherTests
  {
    [Fact]
    public void Short_conditional_jump_becomes_unconditional()
    {
      byte[] data = { 0x90, 0x73, 0x46, 0x90 };
      var result = Patcher.Apply(data, new[] { new PatchSite { Offset = 1, Form = JumpForm.Short } });
      Assert.Equal(new byte[] { 0x90, 0xEB, 0x46, 0x90 }, result);
      Assert.Equal(0x73, data[1]); // input left alone
    }

    [Fact]
    public void Near_jump_distance_grows_by_one_with_carry()
    {
      // The original tool added 1 to a single byte, so 0xFF overflowed to 0x00 and broke the jump.
      byte[] data = { 0x0F, 0x85, 0xFF, 0x01, 0x00, 0x00, 0x68 };
      var result = Patcher.Apply(data, new[] { new PatchSite { Offset = 0, Form = JumpForm.Near } });
      Assert.Equal(new byte[] { 0xE9, 0x00, 0x02, 0x00, 0x00, 0x90, 0x68 }, result);
    }

    [Fact]
    public void Near_jump_matches_original_tool_output_for_Zuma()
    {
      byte[] data = { 0x0F, 0x85, 0xA4, 0x01, 0x00, 0x00 };
      var result = Patcher.Apply(data, new[] { new PatchSite { Offset = 0, Form = JumpForm.Near } });
      Assert.Equal(new byte[] { 0xE9, 0xA5, 0x01, 0x00, 0x00, 0x90 }, result);
    }

    [Fact]
    public void Refuses_to_patch_unexpected_bytes()
    {
      byte[] data = { 0x90, 0x90 };
      Assert.Throws<PatchException>(() => Patcher.Apply(data, new[] { new PatchSite { Offset = 0, Form = JumpForm.Short } }));
    }

    [Fact]
    public void Already_patched_sites_are_skipped()
    {
      byte[] data = { 0xEB, 0x10 };
      var result = Patcher.Apply(data, new[] { new PatchSite { Offset = 0, Form = JumpForm.Short, Patched = true } });
      Assert.Equal(data, result);
    }
  }

  public class CompatConfigTests
  {
    const string Sample =
      "var int VENDOR_SIS = 0x1039;\r\n" +
      "function(int) GetAppDefaultRes\r\n{\r\n\tif (x && (y >= 768))\r\n\t{\r\n\t\treturn 1200;\r\n\t}\r\n\telse\r\n\t{\r\n\t\treturn 600;\r\n\t}\r\n}\r\n" +
      "function(bool) IsHiResSupported\r\n{\r\n\tif (compat_AppVidMemory < 92)\r\n\t\treturn false;\r\n\treturn true;\r\n}\r\n" +
      "// function(bool) IsCommentedSupported { return false; }\r\n" +
      "function(bool) Is3DSupported\r\n{\r\n\tif (a)\r\n\t{\r\n\t\tlog(\"Returning } false\");\r\n\t\treturn false;\r\n\t}\r\n\treturn true;\r\n}\r\n" +
      "function(bool) NeedMatchDepthBufferBits\r\n{\r\n\treturn false;\r\n}\r\n" +
      "function DDInterfaceReady\r\n{\r\n}\r\n";

    [Fact]
    public void Relaxes_capability_checks_and_prefers_high_resolution()
    {
      var changed = new List<string>();
      string result = CompatConfig.Rewrite(Sample, true, true, changed);

      Assert.Equal(new[] { "GetAppDefaultRes", "IsHiResSupported", "Is3DSupported" }, changed);
      Assert.Contains("function(int) GetAppDefaultRes\r\n{\r\n\treturn 1200;\r\n}", result);
      Assert.Contains("function(bool) IsHiResSupported\r\n{\r\n\treturn true;\r\n}", result);
      Assert.Contains("function(bool) Is3DSupported\r\n{\r\n\treturn true;\r\n}", result);
      // Functions that are not about capability are untouched.
      Assert.Contains("function(bool) NeedMatchDepthBufferBits\r\n{\r\n\treturn false;\r\n}", result);
      Assert.Contains("// function(bool) IsCommentedSupported { return false; }", result);
      Assert.True(CompatConfig.IsModified(result));
    }

    [Fact]
    public void Rewriting_twice_changes_nothing_more()
    {
      string once = CompatConfig.Rewrite(Sample, true, true, null);
      Assert.Equal(once, CompatConfig.Rewrite(once, true, true, null));
    }

    [Fact]
    public void Without_hi_res_the_default_resolution_is_left_alone()
    {
      string result = CompatConfig.Rewrite(Sample, true, false, null);
      Assert.Contains("return 600;", result);
    }

    [Fact]
    public void Detects_hi_res_control()
    {
      Assert.True(CompatConfig.ControlsHiRes(Sample));
      Assert.False(CompatConfig.ControlsHiRes("function(bool) Is3DSupported\n{\n\treturn true;\n}\n"));
    }
  }

  public class SteamLibraryTests
  {
    [Fact]
    public void Reads_library_folders()
    {
      string vdf = "\"libraryfolders\"\n{\n\t\"0\"\n\t{\n\t\t\"path\"\t\t\"C:\\\\Program Files (x86)\\\\Steam\"\n\t}\n\t\"1\"\n\t{\n\t\t\"path\"\t\t\"D:\\\\Games\\\\SteamLibrary\"\n\t}\n}";
      Assert.Equal(new[] { @"C:\Program Files (x86)\Steam", @"D:\Games\SteamLibrary" }, SteamLibrary.ParseLibraryPaths(vdf));
    }

    [Fact]
    public void Reads_app_manifest()
    {
      string acf = "\"AppState\"\n{\n\t\"appid\"\t\t\"3620\"\n\t\"name\"\t\t\"Zuma's Revenge\"\n\t\"installdir\"\t\t\"Zuma's Revenge\"\n}";
      var app = SteamLibrary.ParseManifest(acf);
      Assert.Equal("3620", app.AppId);
      Assert.Equal("Zuma's Revenge", app.Name);
      Assert.Equal("Zuma's Revenge", app.InstallDir);
    }
  }
}
