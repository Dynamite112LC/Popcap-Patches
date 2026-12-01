using System;

namespace PopcapPatches.Core
{
  /// <summary>
  /// On a widescreen desktop the older PopCap framework runs full screen at
  /// the desktop resolution and draws its 4:3 picture centred, with black bars
  /// at the sides. The presentation rectangle is computed as:
  ///   y = 0 ; width = gameWidth * desktopHeight / gameHeight ; x = (desktopWidth - width) / 2
  /// The patch replaces that with width = desktopWidth and x = 0, so the
  /// picture is stretched across the whole screen. Mouse input follows,
  /// because the framework maps the mouse through the same rectangle.
  /// </summary>
  sealed class StretchPatch
  {
    const int Length = 39;

    // mov eax,[edi+w] ; imul eax,ecx ; cdq ; idiv [edi+h] ; mov [edi+Y],0 ; mov [edi+W],eax ;
    // mov eax,ebx ; sub eax,[edi+W] ; cdq ; sub eax,edx ; sar eax,1   (then: mov [edi+X],eax)
    static readonly MaskedPattern Letterbox = MaskedPattern.Parse(
      "8B 47 ?? 0F AF C1 99 F7 7F ?? C7 87 ?? ?? 00 00 00 00 00 00 89 87 ?? ?? 00 00 " +
      "8B C3 2B 87 ?? ?? 00 00 99 2B C2 D1 F8 89 87");

    // mov [edi+W],ebx ; mov [edi+Y],0 ; xor eax,eax ; nop...   (then: mov [edi+X],eax)
    static readonly MaskedPattern Stretched = MaskedPattern.Parse(
      "89 9F ?? ?? 00 00 C7 87 ?? ?? 00 00 00 00 00 00 33 C0 " +
      "90 90 90 90 90 90 90 90 90 90 90 90 90 90 90 90 90 90 90 90 90 89 87");

    public int Offset { get; private set; }
    public bool IsPatched { get; private set; }
    int YField, WidthField;

    public static StretchPatch Find(GameFile file)
    {
      StretchPatch found = null;
      foreach (var range in file.Game.CodeRanges(file.Data.Length))
      {
        foreach (int at in Letterbox.FindAll(file.Data, range.Key, range.Value, int.MaxValue))
        {
          // The width field must be the same in the store and the subtraction.
          int width = BitConverter.ToInt32(file.Data, at + 22);
          if (BitConverter.ToInt32(file.Data, at + 30) != width) continue;
          if (found != null) return null;
          found = new StretchPatch { Offset = at, YField = BitConverter.ToInt32(file.Data, at + 12), WidthField = width };
        }
        foreach (int at in Stretched.FindAll(file.Data, range.Key, range.Value, int.MaxValue))
        {
          if (found != null) return null;
          found = new StretchPatch
          {
            Offset = at,
            IsPatched = true,
            WidthField = BitConverter.ToInt32(file.Data, at + 2),
            YField = BitConverter.ToInt32(file.Data, at + 8),
          };
        }
      }
      return found;
    }

    public byte[] ApplyTo(byte[] data)
    {
      var output = (byte[])data.Clone();
      var code = new byte[Length];
      for (int i = 0; i < code.Length; i++) code[i] = 0x90;
      code[0] = 0x89; code[1] = 0x9F;                       // mov [edi+W], ebx   (desktop width)
      BitConverter.GetBytes(WidthField).CopyTo(code, 2);
      code[6] = 0xC7; code[7] = 0x87;                       // mov [edi+Y], 0
      BitConverter.GetBytes(YField).CopyTo(code, 8);
      BitConverter.GetBytes(0).CopyTo(code, 12);            //   ... value 0
      code[16] = 0x33; code[17] = 0xC0;                     // xor eax, eax       (x = 0)
      code.CopyTo(output, Offset);
      return output;
    }

    /// <summary>Puts the original letterbox code back, taken from the untouched game file.</summary>
    public byte[] RestoreFrom(byte[] data, byte[] original)
    {
      if (original == null || original.Length != data.Length || !Letterbox.IsMatch(original, Offset))
        throw new PatchException("The original letterbox code is not available, so stretching cannot be turned off. Use Undo instead.");
      var output = (byte[])data.Clone();
      Array.Copy(original, Offset, output, Offset, Length);
      return output;
    }
  }
}
