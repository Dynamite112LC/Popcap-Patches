using System.Collections.Generic;

namespace PopcapPatches.Core
{
  /// <summary>
  /// The older PopCap framework turns full-screen page flipping off when
  /// Windows reports a Tablet PC (GetSystemMetrics(SM_TABLETPC)), so a pen
  /// cursor could be seen in 2003. Every laptop with a touchscreen reports a
  /// Tablet PC today. Without page flipping the game copies frames straight to
  /// the screen and never draws its cursor into them; the cursor then exists
  /// only as the cursor thread's direct painting, which flickers.
  ///
  /// Shape, in the framework constructor:
  ///   push 56h ; call [GetSystemMetrics] ; test eax,eax ; ... ; je
  ///   mov byte [this+tablet], 1 ; mov byte [this+pageFlip], reg8(=0)
  /// The second store is replaced with no-ops, keeping page flipping on.
  /// </summary>
  sealed class TabletFlipPatch
  {
    static readonly MaskedPattern Store = MaskedPattern.Parse("C6 8? ?? ?? 00 00 01 88 ?? ?? ?? 00 00");
    static readonly MaskedPattern Noped = MaskedPattern.Parse("C6 8? ?? ?? 00 00 01 90 90 90 90 90 90");
    static readonly MaskedPattern TabletQuery = MaskedPattern.Parse("6A 56");
    static readonly MaskedPattern TestEax = MaskedPattern.Parse("FF 15 ?? ?? ?? ?? 85 C0");

    /// <summary>Absolute offset of the 6-byte page-flip store.</summary>
    public int Offset { get; private set; }
    public bool IsPatched { get; private set; }

    public static TabletFlipPatch Find(GameFile file)
    {
      var found = new List<TabletFlipPatch>();
      foreach (var range in file.Game.CodeRanges(file.Data.Length))
      {
        foreach (var pattern in new[] { Store, Noped })
        {
          foreach (int at in pattern.FindAll(file.Data, range.Key, range.Value, int.MaxValue))
          {
            if (pattern == Store && (file.Data[at + 8] & 0xC0) != 0x80) continue; // mov [reg+disp32], reg8
            if (TestEax.FindAll(file.Data, at - 30, at, 1).Count == 0) continue;
            if (TabletQuery.FindAll(file.Data, at - 45, at - 8, 1).Count == 0) continue;
            found.Add(new TabletFlipPatch { Offset = at + 7, IsPatched = pattern == Noped });
          }
        }
      }
      return found.Count == 1 ? found[0] : null;
    }

    public byte[] ApplyTo(byte[] data)
    {
      var output = (byte[])data.Clone();
      if (output[Offset] != 0x88 && output[Offset] != 0x90)
        throw new PatchException("Unexpected Tablet PC code at 0x" + Offset.ToString("X") + ".");
      for (int i = 0; i < 6; i++) output[Offset + i] = 0x90;
      return output;
    }
  }
}
