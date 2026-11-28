using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;
using Microsoft.Win32;

namespace PopcapPatches.Core
{
  [DataContract]
  sealed class RegValueDto
  {
    [DataMember] public string Name;
    /// <summary>"DWord", "String" or "Binary".</summary>
    [DataMember] public string Kind;
    [DataMember] public string Data;
  }

  [DataContract]
  sealed class RegKeyDto
  {
    /// <summary>Path below HKEY_CURRENT_USER.</summary>
    [DataMember] public string Path;
    [DataMember] public List<RegValueDto> Values = new List<RegValueDto>();
  }

  /// <summary>
  /// A game's settings in the registry. PopCap games keep them under
  /// HKCU\Software in a key named after the program, but the parent differs
  /// per release (Steam, SteamPopCap or PopCap), and one game can use more
  /// than one of them, so the keys are discovered instead of assumed.
  /// </summary>
  sealed class GameRegistry
  {
    public const string Is3D = "Is3D";
    public const string ScreenMode = "ScreenMode";
    public const string CustomCursors = "CustomCursors";
    public const string HiRes = "HiRes";
    public const string Test3DKey = "Test3D";
    public const string NeedsConfirmation = "NeedsConfirmation";

    /// <summary>The only values the tool ever changes. Everything else is the player's.</summary>
    public static readonly string[] ManagedValues = { Is3D, ScreenMode, CustomCursors, HiRes, NeedsConfirmation };

    /// <summary>
    /// The key a game's start-up code uses before it switches to its store
    /// key. Steam builds of Zuma's Revenge decide high resolution here, while
    /// their Options screen saves the choice under SteamPopCap, so the option
    /// never takes effect unless this key is set too.
    /// </summary>
    public static string RetailKey(string exeBaseName) => @"Software\PopCap\" + exeBaseName;

    public static bool KeyExists(string path)
    {
      using (var key = Registry.CurrentUser.OpenSubKey(path)) return key != null;
    }

    /// <summary>Writes a number to an exact key, creating the key when needed.</summary>
    public static void WriteIntAt(string path, string name, int value)
    {
      using (var key = Registry.CurrentUser.CreateSubKey(path))
        key.SetValue(name, value, RegistryValueKind.DWord);
    }

    public static int? ReadIntAt(string path, string name)
    {
      using (var key = Registry.CurrentUser.OpenSubKey(path))
        return key?.GetValue(name) is int value ? value : (int?)null;
    }

    /// <summary>Removes a key the tool created, leaving it alone if something else has written to it since.</summary>
    public static void DeleteCreatedKey(string path)
    {
      using (var key = Registry.CurrentUser.OpenSubKey(path, true))
      {
        if (key == null) return;
        key.DeleteValue(HiRes, false);
        if (key.ValueCount > 0 || key.SubKeyCount > 0) return;
      }
      Registry.CurrentUser.DeleteSubKey(path, false);
    }

    /// <summary>Values left out of reports because they hold a player's name.</summary>
    public static readonly string[] PrivateValues = { "CurUser", "LastUser" };

    static readonly string[] Parents = { @"Software\SteamPopCap", @"Software\Steam", @"Software\PopCap" };

    /// <summary>Every key that belongs to the game, the main one first.</summary>
    public List<string> KeyPaths { get; } = new List<string>();
    public string PrimaryKey => KeyPaths.FirstOrDefault();
    public bool Exists => KeyPaths.Count > 0;

    public static GameRegistry Find(string exeBaseName)
    {
      var result = new GameRegistry();
      string wanted = Normalize(exeBaseName);
      if (wanted.Length == 0) return result;

      var found = new List<KeyValuePair<string, int>>();
      foreach (string parent in Parents)
      {
        try
        {
          using (var key = Registry.CurrentUser.OpenSubKey(parent))
          {
            if (key == null) continue;
            foreach (string child in key.GetSubKeyNames())
            {
              if (Normalize(child) != wanted) continue;
              using (var game = key.OpenSubKey(child))
              {
                if (game == null) continue;
                // The key the game itself writes to has its screen mode in it.
                int rank = game.GetValue(ScreenMode) != null ? 0 : game.GetValue("LastGameExecuted") != null ? 1 : 2;
                found.Add(new KeyValuePair<string, int>(parent + @"\" + child, rank));
              }
            }
          }
        }
        catch (Exception e) when (IsAccessProblem(e)) { }
      }
      result.KeyPaths.AddRange(found.OrderBy(f => f.Value).Select(f => f.Key));
      return result;
    }

    static string Normalize(string name) =>
      new string((name ?? "").Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    static bool IsAccessProblem(Exception e) =>
      e is System.IO.IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException;

    /// <summary>Reads a number from whichever of the game's keys has it.</summary>
    public int? GetInt(string name)
    {
      foreach (string path in KeyPaths)
      {
        try
        {
          using (var key = Registry.CurrentUser.OpenSubKey(path))
          {
            if (key?.GetValue(name) is int value) return value;
          }
        }
        catch (Exception e) when (IsAccessProblem(e)) { }
      }
      return null;
    }

    /// <summary>Writes a number where the game already keeps it, or in the main key when it is new.</summary>
    public bool SetInt(string name, int value)
    {
      if (!Exists) return false;
      string target = PrimaryKey;
      foreach (string path in KeyPaths)
      {
        using (var key = Registry.CurrentUser.OpenSubKey(path))
        {
          if (key?.GetValue(name) != null) { target = path; break; }
        }
      }
      using (var key = Registry.CurrentUser.OpenSubKey(target, true))
      {
        if (key == null) return false;
        key.SetValue(name, value, RegistryValueKind.DWord);
        return true;
      }
    }

    /// <summary>The result of the game's last 3D self-test, or null when it has none stored.</summary>
    public string GetTest3D(string name)
    {
      foreach (string path in KeyPaths)
      {
        try
        {
          using (var key = Registry.CurrentUser.OpenSubKey(path + @"\" + Test3DKey))
          {
            if (key?.GetValue(name) is string text) return text;
          }
        }
        catch (Exception e) when (IsAccessProblem(e)) { }
      }
      return null;
    }

    /// <summary>Forgets the stored 3D self-test so the game runs it again.</summary>
    public bool ClearTest3D()
    {
      bool removed = false;
      foreach (string path in KeyPaths)
      {
        using (var key = Registry.CurrentUser.OpenSubKey(path, true))
        {
          if (key == null || !key.GetSubKeyNames().Contains(Test3DKey, StringComparer.OrdinalIgnoreCase)) continue;
          key.DeleteSubKeyTree(Test3DKey, false);
          removed = true;
        }
      }
      return removed;
    }

    /// <summary>Copies the game's keys and their Test3D subkeys so they can be put back later.</summary>
    public List<RegKeyDto> Snapshot()
    {
      var keys = new List<RegKeyDto>();
      foreach (string path in KeyPaths)
      {
        foreach (string full in new[] { path, path + @"\" + Test3DKey })
        {
          using (var key = Registry.CurrentUser.OpenSubKey(full))
          {
            if (key == null) continue;
            var dto = new RegKeyDto { Path = full };
            foreach (string name in key.GetValueNames())
            {
              var value = ToDto(name, key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames), key.GetValueKind(name));
              if (value != null) dto.Values.Add(value);
            }
            keys.Add(dto);
          }
        }
      }
      return keys;
    }

    /// <summary>
    /// Puts back what the tool changed: the managed values and the stored 3D
    /// test. Volume, saves and other personal values are left as they are now.
    /// </summary>
    public static void Restore(List<RegKeyDto> snapshot)
    {
      if (snapshot == null) return;
      foreach (var saved in snapshot)
      {
        bool isTest = saved.Path.EndsWith(@"\" + Test3DKey, StringComparison.OrdinalIgnoreCase);
        if (isTest)
        {
          using (var key = Registry.CurrentUser.CreateSubKey(saved.Path))
          {
            foreach (string name in key.GetValueNames()) key.DeleteValue(name, false);
            foreach (var value in saved.Values) Write(key, value);
          }
          continue;
        }

        using (var key = Registry.CurrentUser.OpenSubKey(saved.Path, true))
        {
          if (key == null) continue;
          foreach (string name in ManagedValues)
          {
            var value = saved.Values.FirstOrDefault(v => v.Name == name);
            if (value != null) Write(key, value);
            else key.DeleteValue(name, false);
          }
          // The game had no stored test before the fix, so remove the one made since.
          bool hadTest = snapshot.Any(s => string.Equals(s.Path, saved.Path + @"\" + Test3DKey, StringComparison.OrdinalIgnoreCase));
          if (!hadTest) key.DeleteSubKeyTree(Test3DKey, false);
        }
      }
    }

    static RegValueDto ToDto(string name, object data, RegistryValueKind kind)
    {
      switch (kind)
      {
        case RegistryValueKind.DWord:
          return new RegValueDto { Name = name, Kind = "DWord", Data = ((int)data).ToString(CultureInfo.InvariantCulture) };
        case RegistryValueKind.String:
          return new RegValueDto { Name = name, Kind = "String", Data = (string)data };
        case RegistryValueKind.Binary:
          return new RegValueDto { Name = name, Kind = "Binary", Data = ToHex((byte[])data) };
        default:
          return null;
      }
    }

    static void Write(RegistryKey key, RegValueDto value)
    {
      switch (value.Kind)
      {
        case "DWord":
          key.SetValue(value.Name, int.Parse(value.Data, CultureInfo.InvariantCulture), RegistryValueKind.DWord);
          break;
        case "String":
          key.SetValue(value.Name, value.Data ?? "", RegistryValueKind.String);
          break;
        case "Binary":
          key.SetValue(value.Name, FromHex(value.Data ?? ""), RegistryValueKind.Binary);
          break;
      }
    }

    public static string ToHex(byte[] bytes)
    {
      var text = new StringBuilder(bytes.Length * 2);
      foreach (byte b in bytes) text.Append(b.ToString("X2"));
      return text.ToString();
    }

    public static byte[] FromHex(string text)
    {
      var bytes = new byte[text.Length / 2];
      for (int i = 0; i < bytes.Length; i++)
        bytes[i] = byte.Parse(text.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
      return bytes;
    }
  }
}
