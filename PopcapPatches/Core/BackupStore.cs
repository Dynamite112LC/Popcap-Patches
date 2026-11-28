using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace PopcapPatches.Core
{
  [DataContract]
  sealed class BackupInfo
  {
    [DataMember] public string ToolVersion;
    [DataMember] public string CreatedUtc;
    [DataMember] public string ExePath;
    /// <summary>SHA-256 of the untouched game file held in the backup.</summary>
    [DataMember] public string ExeSha256;
    [DataMember] public bool HasCompat;
    [DataMember] public List<RegKeyDto> Registry = new List<RegKeyDto>();
    /// <summary>Registry keys that did not exist before the fix, so Undo removes them.</summary>
    [DataMember] public List<string> CreatedKeys = new List<string>();
  }

  /// <summary>
  /// Keeps the original game file, compat.cfg and settings for one game so
  /// "Undo" can put everything back. Lives in the user's own app-data folder,
  /// which is always writable and is left alone by Steam.
  /// </summary>
  sealed class BackupStore
  {
    public string Folder { get; }
    public string ExeFile => Path.Combine(Folder, "original.exe");
    public string CompatFile => Path.Combine(Folder, CompatConfig.FileName);
    public string InfoFile => Path.Combine(Folder, "backup.json");

    public static string Root { get; set; } =
      Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PopcapPatches", "Backups");

    public BackupStore(GameInstall game)
    {
      string id;
      using (var sha = SHA1.Create())
        id = GameRegistry.ToHex(sha.ComputeHash(Encoding.UTF8.GetBytes(Path.GetFullPath(game.ExePath).ToLowerInvariant()))).Substring(0, 8);
      Folder = Path.Combine(Root, Sanitize(game.ExeBaseName) + "-" + id);
    }

    static string Sanitize(string name)
    {
      var text = new StringBuilder();
      foreach (char c in name ?? "") text.Append(char.IsLetterOrDigit(c) ? c : '_');
      return text.Length == 0 ? "game" : text.ToString();
    }

    public bool Exists => File.Exists(InfoFile);
    public bool HasOriginalExe => File.Exists(ExeFile);

    public BackupInfo Load()
    {
      if (!File.Exists(InfoFile)) return null;
      try
      {
        using (var stream = File.OpenRead(InfoFile))
          return (BackupInfo)new DataContractJsonSerializer(typeof(BackupInfo)).ReadObject(stream);
      }
      catch (SerializationException) { return null; }
      catch (IOException) { return null; }
    }

    public void Save(BackupInfo info)
    {
      Directory.CreateDirectory(Folder);
      using (var stream = File.Create(InfoFile))
        new DataContractJsonSerializer(typeof(BackupInfo)).WriteObject(stream, info);
    }

    public void Delete()
    {
      if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
    }

    public static string Sha256(byte[] data)
    {
      using (var sha = SHA256.Create())
        return GameRegistry.ToHex(sha.ComputeHash(data));
    }

    public static string Sha256OfFile(string path)
    {
      if (!File.Exists(path)) return null;
      using (var sha = SHA256.Create())
      using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        return GameRegistry.ToHex(sha.ComputeHash(stream));
    }
  }
}
