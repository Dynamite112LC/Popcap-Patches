using System;
using System.Collections.Generic;

namespace PopcapPatches.Core
{
  /// <summary>Turns the conditional jumps found by <see cref="CheckFinder"/> into unconditional ones.</summary>
  static class Patcher
  {
    /// <summary>
    /// Returns a patched copy of <paramref name="data"/>. Sites that are
    /// already patched are left alone, so applying twice is harmless.
    /// </summary>
    public static byte[] Apply(byte[] data, IEnumerable<PatchSite> sites)
    {
      var output = (byte[])data.Clone();
      foreach (var site in sites)
      {
        if (site.Patched) continue;
        if (site.Offset < 0 || (long)site.Offset + site.Length > output.Length)
          throw new PatchException("A patch location lies outside the file.");

        if (site.Form == JumpForm.Short)
        {
          // 7x rel8  ->  EB rel8
          if (output[site.Offset] < 0x70 || output[site.Offset] > 0x7F)
            throw new PatchException("Expected a short conditional jump at 0x" + site.Offset.ToString("X") + ".");
          output[site.Offset] = 0xEB;
        }
        else
        {
          // 0F 8x rel32  ->  E9 (rel32 + 1), 90
          // The new jump is one byte shorter, so the distance grows by one.
          if (output[site.Offset] != 0x0F || output[site.Offset + 1] < 0x80 || output[site.Offset + 1] > 0x8F)
            throw new PatchException("Expected a near conditional jump at 0x" + site.Offset.ToString("X") + ".");
          int distance = BitConverter.ToInt32(output, site.Offset + 2);
          if (distance == int.MaxValue)
            throw new PatchException("The jump at 0x" + site.Offset.ToString("X") + " cannot be rewritten.");
          output[site.Offset] = 0xE9;
          BitConverter.GetBytes(distance + 1).CopyTo(output, site.Offset + 1);
          output[site.Offset + 5] = 0x90;
        }
      }
      return output;
    }
  }
}
