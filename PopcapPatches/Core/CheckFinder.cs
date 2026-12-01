using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace PopcapPatches.Core
{
  enum CheckKind
  {
    /// <summary>The game refusing to run once its file has been changed.</summary>
    Signature,
    /// <summary>"Not enough video memory." – blocks 3D on modern graphics cards.</summary>
    VideoMemory,
    /// <summary>"Unsupported video card" – a warning that discourages 3D.</summary>
    VideoCard,
  }

  enum JumpForm
  {
    /// <summary>Two bytes: 7x rel8.</summary>
    Short,
    /// <summary>Six bytes: 0F 8x rel32.</summary>
    Near,
  }

  /// <summary>One conditional jump that decides whether a check fails.</summary>
  sealed class PatchSite
  {
    public CheckKind Check;
    public int Offset;
    public JumpForm Form;
    /// <summary>True when the jump has already been made unconditional.</summary>
    public bool Patched;
    /// <summary>How it was located: "message" or "pattern".</summary>
    public string Method;
    public int Length => Form == JumpForm.Short ? 2 : 6;
  }

  sealed class CheckScan
  {
    public List<PatchSite> Sites { get; } = new List<PatchSite>();
    public List<string> Notes { get; } = new List<string>();

    public IEnumerable<PatchSite> For(CheckKind kind) => Sites.Where(s => s.Check == kind);
    public bool Found(CheckKind kind) => For(kind).Any();
    public bool IsPatched(CheckKind kind) => Found(kind) && For(kind).All(s => s.Patched);
  }

  /// <summary>
  /// Locates the checks inside a game. The first choice is to find the game's
  /// own error message and the jump that skips it, which survives recompiles
  /// that defeat fixed byte patterns. The original tool's patterns remain as
  /// a fallback for builds without the message.
  /// </summary>
  static class CheckFinder
  {
    public static readonly IReadOnlyDictionary<CheckKind, string[]> Messages = new Dictionary<CheckKind, string[]>
    {
      { CheckKind.Signature, new[] { "Signature check failed on " } },
      // Chuzzle (2005) spells it "enought" (upstream issue #10).
      { CheckKind.VideoMemory, new[] { "Not enough video memory.", "Not enought video memory" } },
      { CheckKind.VideoCard, new[] { "Unsupported video card: %s" } },
    };

    // Conditions that mean "the check passed, skip the failure".
    static readonly byte[] PassedIfNotZero = { 0x75 };                    // jnz
    static readonly byte[] PassedIfEnough = { 0x73, 0x77, 0x7D, 0x7F };  // jae, ja, jge, jg

    sealed class Legacy
    {
      public MaskedPattern Unpatched;
      public MaskedPattern Patched;
      public int SiteIndex;
      public JumpForm Form;
    }

    static Legacy MakeLegacy(string unpatched, string patched, int siteIndex, JumpForm form) => new Legacy
    {
      Unpatched = MaskedPattern.Parse(unpatched),
      Patched = MaskedPattern.Parse(patched),
      SiteIndex = siteIndex,
      Form = form,
    };

    static readonly Dictionary<CheckKind, Legacy[]> LegacyPatterns = new Dictionary<CheckKind, Legacy[]>
    {
      {
        CheckKind.Signature, new[]
        {
          MakeLegacy("C? FF D2 84 C0 0F 85 ?? ?? ?? ?? 68", "C? FF D2 84 C0 E9 ?? ?? ?? ?? 90 68", 5, JumpForm.Near),
        }
      },
      {
        CheckKind.VideoMemory, new[]
        {
          MakeLegacy("FF C1 E8 14 ?? ?? ?? ?? ?? ?? ?? ?? ?? ?? ?? ?? 73", "FF C1 E8 14 ?? ?? ?? ?? ?? ?? ?? ?? ?? ?? ?? ?? EB", 16, JumpForm.Short),
        }
      },
      {
        CheckKind.VideoCard, new[]
        {
          MakeLegacy("8B ?? 50 EB 03 8D ?? ?? ?? ?? ?? ?? FF FF 84 C0 75", "8B ?? 50 EB 03 8D ?? ?? ?? ?? ?? ?? FF FF 84 C0 EB", 16, JumpForm.Short),
          // Peggle Deluxe (upstream issue #1): the same code with two more bytes in the middle.
          MakeLegacy("8B ?? 50 EB 03 8D ?? ?? ?? ?? ?? ?? ?? ?? FF FF 84 C0 75", "8B ?? 50 EB 03 8D ?? ?? ?? ?? ?? ?? ?? ?? FF FF 84 C0 EB", 18, JumpForm.Short),
        }
      },
    };

    public static CheckScan Scan(GameFile file)
    {
      var scan = new CheckScan();
      foreach (CheckKind kind in Enum.GetValues(typeof(CheckKind)))
      {
        var sites = FindByMessage(file, kind, scan.Notes);
        if (sites.Count == 0) sites = FindByPattern(file, kind, scan.Notes);
        if (sites.Count == 0) scan.Notes.Add(kind + ": not found.");
        scan.Sites.AddRange(sites);
      }
      return scan;
    }

    static List<PatchSite> FindByMessage(GameFile file, CheckKind kind, List<string> notes)
    {
      var sites = new List<PatchSite>();
      byte[] data = file.Data;
      var codeRanges = file.Game.CodeRanges(data.Length);
      int references = 0;

      foreach (string text in Messages[kind])
      {
      byte[] message = Encoding.ASCII.GetBytes(text);
      int textAt = file.Game.Start;
      while ((textAt = ByteSearch.IndexOf(data, message, textAt, file.GameEnd)) >= 0)
      {
        if (file.Game.TryFileOffsetToVa(textAt, out uint address))
        {
          // "push <address of the message>"
          var push = new byte[5];
          push[0] = 0x68;
          BitConverter.GetBytes(address).CopyTo(push, 1);

          foreach (var range in codeRanges)
          {
            int at = range.Key;
            while ((at = ByteSearch.IndexOf(data, push, at, range.Value)) >= 0)
            {
              references++;
              var site = kind == CheckKind.VideoCard
                ? GuardBehindTest(data, at, range.Key)
                : GuardRightBefore(data, at, range.Key, kind == CheckKind.Signature ? PassedIfNotZero : PassedIfEnough)
                  ?? (kind == CheckKind.VideoMemory ? GuardAfterCompare(data, at, range.Key) : null);
              if (site != null && sites.All(s => s.Offset != site.Offset))
              {
                site.Check = kind;
                site.Method = "message";
                sites.Add(site);
              }
              at++;
            }
          }
        }
        textAt++;
      }
      }

      if (references > 0 && sites.Count == 0)
        notes.Add(kind + ": the message is used by the game, but the jump that guards it was not recognised.");
      if (sites.Count > 4)
      {
        notes.Add(kind + ": too many candidates (" + sites.Count + "), ignoring them.");
        sites.Clear();
      }
      return sites;
    }

    /// <summary>The guarding jump sits directly before the push (video memory and signature checks).</summary>
    static PatchSite GuardRightBefore(byte[] d, int push, int lowest, byte[] passConditions)
    {
      if (push - 2 >= lowest)
      {
        byte op = d[push - 2];
        if ((sbyte)d[push - 1] > 0 && Array.IndexOf(passConditions, op) >= 0)
          return new PatchSite { Offset = push - 2, Form = JumpForm.Short };
      }
      if (push - 6 >= lowest)
      {
        if (d[push - 6] == 0x0F && Array.IndexOf(passConditions, (byte)(d[push - 5] - 0x10)) >= 0
            && BitConverter.ToInt32(d, push - 4) > 0)
          return new PatchSite { Offset = push - 6, Form = JumpForm.Near };
        if (d[push - 6] == 0xE9 && d[push - 1] == 0x90 && BitConverter.ToInt32(d, push - 5) > 1)
          return new PatchSite { Offset = push - 6, Form = JumpForm.Near, Patched = true };
      }
      if (push - 2 >= lowest && d[push - 2] == 0xEB && (sbyte)d[push - 1] > 0)
        return new PatchSite { Offset = push - 2, Form = JumpForm.Short, Patched = true };
      return null;
    }

    /// <summary>
    /// Some builds put a few instructions between the guarding jump and the
    /// push (Chuzzle: cmp eax,ecx ; mov [ebp-24h],eax ; jae ; sub esp,1Ch ; ...).
    /// Accept a forward "enough" jump within 20 bytes of the push only when a
    /// compare comes shortly before it, so stray operand bytes are not mistaken
    /// for a jump.
    /// </summary>
    static PatchSite GuardAfterCompare(byte[] d, int push, int lowest)
    {
      for (int p = push - 3; p >= Math.Max(lowest + 8, push - 20); p--)
      {
        bool pass = Array.IndexOf(PassedIfEnough, d[p]) >= 0;
        if (!pass && d[p] != 0xEB) continue;
        int target = p + 2 + (sbyte)d[p + 1];
        if ((sbyte)d[p + 1] <= 0 || target <= push + 5) continue;
        bool compareBefore = false;
        for (int c = p - 8; c < p - 1; c++)
          if (d[c] == 0x3B || d[c] == 0x39) { compareBefore = true; break; }
        if (!compareBefore) continue;
        return new PatchSite { Offset = p, Form = JumpForm.Short, Patched = !pass };
      }
      return null;
    }

    /// <summary>
    /// The guarding jump follows a "test al,al" / "test eax,eax" a little before
    /// the push and jumps past it (video card check). Requiring the test keeps
    /// stray bytes inside other instructions from being mistaken for a jump.
    /// </summary>
    static PatchSite GuardBehindTest(byte[] d, int push, int lowest)
    {
      for (int p = push - 2; p >= Math.Max(lowest + 2, push - 96); p--)
      {
        // test reg,reg with the same register (al/eax, ecx, edx, ebx, esi, edi), e.g. Bejeweled Twist's test edx,edx
        byte modrm = d[p - 1];
        bool sameRegister = modrm >= 0xC0 && ((modrm >> 3) & 7) == (modrm & 7);
        bool afterTest = (d[p - 2] == 0x84 || d[p - 2] == 0x85) && sameRegister;
        if (!afterTest) continue;

        if (d[p] == 0x75 || d[p] == 0xEB)
        {
          int target = p + 2 + (sbyte)d[p + 1];
          if (target > push) return new PatchSite { Offset = p, Form = JumpForm.Short, Patched = d[p] == 0xEB };
        }
        if (p + 6 <= push)
        {
          if (d[p] == 0x0F && d[p + 1] == 0x85 && (long)p + 6 + BitConverter.ToInt32(d, p + 2) > push)
            return new PatchSite { Offset = p, Form = JumpForm.Near };
          if (d[p] == 0xE9 && d[p + 5] == 0x90 && (long)p + 5 + BitConverter.ToInt32(d, p + 1) > push)
            return new PatchSite { Offset = p, Form = JumpForm.Near, Patched = true };
        }
      }
      return null;
    }

    static List<PatchSite> FindByPattern(GameFile file, CheckKind kind, List<string> notes)
    {
      var sites = new List<PatchSite>();
      var codeRanges = file.Game.CodeRanges(file.Data.Length);

      foreach (var legacy in LegacyPatterns[kind])
      {
        var hits = new List<PatchSite>();
        foreach (var range in codeRanges)
        {
          foreach (int at in legacy.Unpatched.FindAll(file.Data, range.Key, range.Value, 8))
            hits.Add(new PatchSite { Check = kind, Offset = at + legacy.SiteIndex, Form = legacy.Form, Method = "pattern" });
          foreach (int at in legacy.Patched.FindAll(file.Data, range.Key, range.Value, 8))
            hits.Add(new PatchSite { Check = kind, Offset = at + legacy.SiteIndex, Form = legacy.Form, Method = "pattern", Patched = true });
        }
        if (hits.Count == 1)
        {
          sites.Add(hits[0]);
          return sites;
        }
        if (hits.Count > 1)
          notes.Add(kind + ": the byte pattern matched " + hits.Count + " places, so it was not used.");
      }
      return sites;
    }
  }
}
