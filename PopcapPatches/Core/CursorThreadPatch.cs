using System;
using System.Collections.Generic;

namespace PopcapPatches.Core
{
  /// <summary>
  /// The older PopCap framework runs a cursor thread that, every 10 ms, checks
  /// whether the game is idle (no frame drawn recently):
  ///   if (timeGetTime() - lastDraw > frameTime + 5)  paint the cursor straight onto the screen
  ///   else                                           store the position for the next frame
  /// The direct painting flickers on modern Windows and takes the display lock
  /// from a second thread, which can deadlock the game.
  ///
  /// The patch rewrites the idle branch so it sets the framework's "cursor
  /// needs redrawing" flag and then stores the position. The game's own draw
  /// loop then draws a frame with the cursor in it, even on static screens such
  /// as loading screens and pop-ups.
  ///
  /// Found by shape: add reg,5 ; cmp ; jbe short over the idle branch, with
  /// push 10 ; call [Sleep] shortly after, and the store branch addressing the
  /// app through esi. The flag's offset is read from the framework's cursor
  /// code: call SetCursorImage ; test al,al ; je ; mov byte [esi+flag], 1.
  /// </summary>
  sealed class CursorThreadPatch
  {
    static readonly MaskedPattern Decision = MaskedPattern.Parse("83 C? 05 3B ?? 76 ??");
    static readonly MaskedPattern SleepTen = MaskedPattern.Parse("6A 0A FF 15");
    static readonly MaskedPattern IndirectCall = MaskedPattern.Parse("FF 15");
    static readonly MaskedPattern SetsDirtyFlag = MaskedPattern.Parse("E8 ?? ?? ?? ?? 84 C0 74 07 C6 86 ?? ?? 00 00 01");

    /// <summary>Absolute offset of the jbe that skips the idle branch.</summary>
    public int Offset { get; private set; }
    /// <summary>Length of the idle branch that follows the jbe.</summary>
    public int BranchLength { get; private set; }
    /// <summary>Offset of the "cursor needs redrawing" flag inside the app object.</summary>
    public int DirtyFlag { get; private set; }
    public bool IsPatched { get; private set; }

    int BranchStart => Offset + 2;

    public static CursorThreadPatch Find(GameFile file)
    {
      byte[] d = file.Data;
      var ranges = file.Game.CodeRanges(d.Length);

      // The framework's cursor routine sets the flag in two places, so the right
      // offset appears at least twice. Unrelated code with the same shape (Peggle
      // has one storing to 0x9C) appears once and is ignored.
      var counts = new Dictionary<int, int>();
      foreach (var range in ranges)
      {
        foreach (int at in SetsDirtyFlag.FindAll(d, range.Key, range.Value, int.MaxValue))
        {
          int value = BitConverter.ToInt32(d, at + 11);
          counts[value] = counts.TryGetValue(value, out int n) ? n + 1 : 1;
        }
      }
      var repeated = new List<int>();
      foreach (var pair in counts) if (pair.Value >= 2) repeated.Add(pair.Key);
      if (repeated.Count != 1) return null;
      int? flag = repeated[0];

      var found = new List<CursorThreadPatch>();
      foreach (var range in ranges)
      {
        foreach (int at in Decision.FindAll(d, range.Key, range.Value, int.MaxValue))
        {
          int jump = at + 5;
          int length = d[jump + 1];
          if (d[at + 4] < 0xC0 || length < 12 || length > 64) continue;   // register compare, room for the new code
          if (SleepTen.FindAll(d, jump, jump + 2 + length + 60, 1).Count == 0) continue;
          if (IndirectCall.FindAll(d, at - 48, at, 1).Count == 0) continue;   // the timeGetTime call (33 bytes back in Peggle)
          int store = jump + 2 + length;
          if (!LoadsFromEsi(d, store, store + 20)) continue;                   // the store branch addresses the app through esi
          var patch = new CursorThreadPatch { Offset = jump, BranchLength = length, DirtyFlag = flag.Value };
          patch.IsPatched = ByteSearch.StartsWith(d, patch.BranchStart, patch.NewBranch());
          found.Add(patch);
        }
      }
      return found.Count == 1 ? found[0] : null;
    }

    /// <summary>mov r32, [esi+disp32] anywhere in the range (Zuma uses ecx, Peggle eax).</summary>
    static bool LoadsFromEsi(byte[] d, int from, int to)
    {
      for (int i = from; i + 1 < to && i + 1 < d.Length; i++)
        if (d[i] == 0x8B && (d[i + 1] & 0xC7) == 0x86) return true;
      return false;
    }

    /// <summary>mov byte [esi+flag], 1 ; jmp short to the store branch ; no-ops.</summary>
    byte[] NewBranch()
    {
      var code = new byte[BranchLength];
      for (int i = 0; i < code.Length; i++) code[i] = 0x90;
      code[0] = 0xC6;
      code[1] = 0x86;
      BitConverter.GetBytes(DirtyFlag).CopyTo(code, 2);
      code[6] = 0x01;
      code[7] = 0xEB;
      code[8] = (byte)(BranchLength - 9); // from the end of the jmp to the store branch
      return code;
    }

    public byte[] ApplyTo(byte[] data)
    {
      var output = (byte[])data.Clone();
      if (output[Offset] != 0x76 || output[Offset + 1] != BranchLength)
        throw new PatchException("Unexpected cursor-thread code at 0x" + Offset.ToString("X") + ".");
      NewBranch().CopyTo(output, BranchStart);
      return output;
    }
  }
}
