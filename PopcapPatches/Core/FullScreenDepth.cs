using System.Text;

namespace PopcapPatches.Core
{
  /// <summary>
  /// Older PopCap framework games hard-code their full-screen mode as
  /// 640x480 in 16-bit colour, in three consecutive instructions of the
  /// framework constructor:
  ///   mov dword [reg+a], 640 ; mov dword [reg+b], 480 ; mov dword [reg+c], 16
  /// No current display offers 16-bit colour, so Windows emulates it
  /// (DWM8And16BitMitigation), converting every frame. Under that emulation
  /// the cursor flickers and Direct3D 7 struggles. Asking for 32-bit colour,
  /// which the same games already use in windowed mode, avoids it.
  /// </summary>
  sealed class FullScreenDepth
  {
    static readonly MaskedPattern Pattern = MaskedPattern.Parse(
      "C7 8? ?? ?? ?? ?? 80 02 00 00 " +
      "C7 8? ?? ?? ?? ?? E0 01 00 00 " +
      "C7 8? ?? ?? ?? ?? ?? 00 00 00");

    const int DepthByte = 26;

    /// <summary>Absolute offset of the colour-depth byte.</summary>
    public int Offset { get; private set; }

    public int Bits { get; private set; }

    public bool Is32Bit => Bits == 32;

    /// <summary>
    /// Finds the full-screen depth, or returns null when the game does not
    /// use this framework code, or uses Direct3D 9 (newer engines choose
    /// their own mode and are left alone).
    /// </summary>
    public static FullScreenDepth Find(GameFile file)
    {
      if (UsesDirect3D9(file)) return null;
      FullScreenDepth found = null;
      foreach (var range in file.Game.CodeRanges(file.Data.Length))
      {
        foreach (int at in Pattern.FindAll(file.Data, range.Key, range.Value, int.MaxValue))
        {
          int bits = file.Data[at + DepthByte];
          if (bits != 16 && bits != 32) continue;
          if (found != null) return null; // ambiguous: leave the game alone
          found = new FullScreenDepth { Offset = at + DepthByte, Bits = bits };
        }
      }
      return found;
    }

    public static bool UsesDirect3D9(GameFile file)
    {
      foreach (string name in new[] { "d3d9.dll", "D3D9.DLL", "Direct3DCreate9" })
        if (ByteSearch.IndexOf(file.Data, Encoding.ASCII.GetBytes(name), file.Game.Start, file.GameEnd) >= 0)
          return true;
      return false;
    }

    /// <summary>Returns a copy of the data asking for 32-bit full screen.</summary>
    public byte[] ApplyTo(byte[] data)
    {
      var output = (byte[])data.Clone();
      if (output[Offset] != 16 && output[Offset] != 32)
        throw new PatchException("Unexpected full-screen colour setting at 0x" + Offset.ToString("X") + ".");
      output[Offset] = 32;
      return output;
    }
  }
}
