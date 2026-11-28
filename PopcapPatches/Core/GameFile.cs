using System;
using System.IO;
using System.Text;

namespace PopcapPatches.Core
{
  /// <summary>
  /// A PopCap game executable. Store versions (Steam and PopCap's own) are a
  /// small launcher with the real game appended after a "!popcapdrmprotect!"
  /// marker; the launcher unpacks it as popcapgame1.exe at run time. Other
  /// versions are the game on its own. Either way <see cref="Game"/> is the
  /// image that holds the checks we care about.
  /// </summary>
  sealed class GameFile
  {
    public const string DrmMarker = "!popcapdrmprotect!";
    static readonly byte[] MarkerBytes = Encoding.ASCII.GetBytes(DrmMarker);

    public byte[] Data { get; private set; }
    public PeImage Outer { get; private set; }
    public PeImage Game { get; private set; }
    public bool IsWrapped { get; private set; }

    /// <summary>Offset of the marker when <see cref="IsWrapped"/>, otherwise the end of the program image.</summary>
    public int OverlayOffset { get; private set; }

    public int GameEnd => (int)Math.Min(Data.Length, Game.RawEnd);

    public static GameFile Load(byte[] data)
    {
      if (!PeImage.TryParse(data, 0, out var outer))
        throw new PatchException("This file is not a 32-bit Windows program.");

      var file = new GameFile { Data = data, Outer = outer, Game = outer };
      long marker = outer.RawEnd;
      file.OverlayOffset = (int)Math.Min(marker, data.Length);

      if (marker + MarkerBytes.Length <= data.Length && ByteSearch.StartsWith(data, (int)marker, MarkerBytes))
      {
        int from = (int)marker + MarkerBytes.Length;
        int limit = (int)Math.Min(data.Length - 0x40L, marker + 0x4000);
        for (int i = from; i < limit; i++)
        {
          if (data[i] == (byte)'M' && data[i + 1] == (byte)'Z' && PeImage.TryParse(data, i, out var inner))
          {
            file.Game = inner;
            file.IsWrapped = true;
            break;
          }
        }
        if (!file.IsWrapped)
          throw new PatchException("This is a PopCap launcher, but the game inside it could not be read.");
      }
      return file;
    }

    /// <summary>
    /// Cheap test used while scanning a Steam library: reads only the headers
    /// and the 18 marker bytes, never the whole file.
    /// </summary>
    public static bool LooksLikePopcapLauncher(string path)
    {
      try
      {
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
          var head = new byte[(int)Math.Min(0x2000, stream.Length)];
          if (stream.Read(head, 0, head.Length) != head.Length) return false;
          if (!PeImage.TryParse(head, 0, out var outer)) return false;
          if (outer.RawEnd + MarkerBytes.Length > stream.Length) return false;
          stream.Position = outer.RawEnd;
          var marker = new byte[MarkerBytes.Length];
          if (stream.Read(marker, 0, marker.Length) != marker.Length) return false;
          return ByteSearch.StartsWith(marker, 0, MarkerBytes);
        }
      }
      catch (IOException) { return false; }
      catch (UnauthorizedAccessException) { return false; }
    }
  }
}
