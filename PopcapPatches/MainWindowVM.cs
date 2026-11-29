using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using PopcapPatches.Core;

namespace PopcapPatches
{
  abstract class Notifier : INotifyPropertyChanged
  {
    public event PropertyChangedEventHandler PropertyChanged;
    protected void Changed([CallerMemberName] string name = null) =>
      PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    /// <summary>Tells the window that every property may have changed.</summary>
    protected void ChangedAll() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
  }

  /// <summary>One game in the list, described in plain language.</summary>
  sealed class GameVM : Notifier
  {
    static readonly Brush Green = Frozen(0x2E, 0x9E, 0x5B);
    static readonly Brush Amber = Frozen(0xD9, 0x8E, 0x04);
    static readonly Brush Red = Frozen(0xD0, 0x3B, 0x3B);
    static readonly Brush Grey = Frozen(0x8A, 0x8F, 0x98);

    static Brush Frozen(byte r, byte g, byte b)
    {
      var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
      brush.Freeze();
      return brush;
    }

    public GameInstall Install { get; }
    public GameAnalysis Analysis { get; private set; }

    public GameVM(GameInstall install, GameAnalysis analysis)
    {
      Install = install;
      Analysis = analysis;
    }

    public void Update(GameAnalysis analysis)
    {
      Analysis = analysis;
      ChangedAll();
    }

    public string Name => Install.Name;
    public bool CanFix => Analysis.CanFix;
    public bool CanUndo => Analysis.HasBackup;
    public bool SupportsHiRes => Analysis.SupportsHiRes;
    public bool HasFullScreenDepth => Analysis.Depth != null;
    public bool HasCursorThread => Analysis.CanSmoothCursor;
    public bool HasStretch => Analysis.Stretch != null;
    public string RecommendedCursorText => Analysis.RecommendsGameCursor
      ? "Recommended for this game (its own cursor)"
      : "Recommended for this game (Windows cursor)";

    public string Badge
    {
      get
      {
        switch (Analysis.State)
        {
          case GameState.Fixed: return "Fixed";
          case GameState.Blocked: return "Needs fixing";
          case GameState.Reverted: return "Fix again";
          case GameState.Optional: return "Working, fix optional";
          case GameState.FixedButFailing: return "Fixed, still reporting a problem";
          case GameState.Unrecognised: return "Version not recognised";
          default: return "Cannot be read";
        }
      }
    }

    public Brush BadgeBrush
    {
      get
      {
        switch (Analysis.State)
        {
          case GameState.Fixed: return Green;
          case GameState.Blocked: return Red;
          case GameState.Unreadable: return Red;
          case GameState.Reverted: return Amber;
          case GameState.FixedButFailing: return Amber;
          default: return Grey;
        }
      }
    }

    public string Headline
    {
      get
      {
        switch (Analysis.State)
        {
          case GameState.Fixed: return Analysis.Scan.Sites.All(s => s.Patched) ? "Fixed" : "Partly fixed";
          case GameState.Blocked: return "3D graphics are blocked";
          case GameState.Reverted: return "The fix was removed";
          case GameState.Optional: return "Working – fixing is optional";
          case GameState.FixedButFailing: return "Fixed, but the game still reports a problem";
          case GameState.Unrecognised: return "This version is not recognised yet";
          default: return "This game file cannot be read";
        }
      }
    }

    public string Explanation
    {
      get
      {
        string text;
        switch (Analysis.State)
        {
          case GameState.Fixed:
            text = "The outdated graphics checks are switched off. Start the game from Steam as usual, or press Play.";
            break;
          case GameState.Blocked:
            text = "The game recorded “" + Analysis.FailureReason + "”. That check dates from before modern graphics cards and gets the answer wrong. Press “Fix this game”.";
            break;
          case GameState.Reverted:
            text = "The original game file is back, which usually happens after a Steam update or file check. Press “Fix this game” to apply the fix again.";
            break;
          case GameState.Optional:
            text = "The game is not reporting a 3D problem on this PC. Fixing still switches off the outdated checks and applies the choices below.";
            break;
          case GameState.FixedButFailing:
            text = "The game recorded “" + Analysis.FailureReason + "” after it was fixed. Start it once more; if this stays, press “Copy report” and send it to the developers.";
            break;
          case GameState.Unrecognised:
            text = "The tool could not find the graphics checks in this file, so the game file will be left alone. The choices below can still be applied. Press “Copy report” to ask for this version to be supported.";
            break;
          default:
            text = Analysis.Error;
            break;
        }
        if (Analysis.IsRunning) text += " The game is running now: close it before fixing.";
        return text;
      }
    }

    public string SettingsText
    {
      get
      {
        if (!Analysis.Registry.Exists)
          return "No saved settings yet. Start the game once so it creates them.";
        var lines = new List<string>
        {
          "3D graphics: " + (Analysis.Is3D == null ? "the game decides (on when your card passes its own test)" : OnOff(Analysis.Is3D)),
          "Screen: " + (Analysis.ScreenMode == null ? "not set" : Analysis.ScreenMode == 0 ? "window" : "full screen"),
          "Game-drawn cursor: " + OnOff(Analysis.CustomCursors),
        };
        if (Analysis.SupportsHiRes) lines.Add("High-resolution graphics: " + OnOff(Analysis.HiRes));
        if (Analysis.Depth != null) lines.Add("Full-screen colour: " + (Analysis.Depth.Is32Bit ? "32-bit" : "16-bit (emulated by Windows, can flicker)"));
        if (!string.IsNullOrEmpty(Analysis.Warning)) lines.Add("Game's warning: " + Analysis.Warning);
        return string.Join(Environment.NewLine, lines);
      }
    }

    static string OnOff(int? value) => value == null ? "not set" : value == 0 ? "off" : "on";

    public string SteamText
    {
      get
      {
        if (Analysis.UsesSteamApi)
          return "Steam achievements: this game reports to Steam. The fix does not touch that part. Keep starting the game from Steam or with Play, because achievements only register when Steam starts the game.";
        if (Install.IsSteam)
          return "Steam achievements: this game has no Steam achievements to lose.";
        return "";
      }
    }

    public string Technical
    {
      get
      {
        var text = new StringBuilder();
        Report.Describe(text, Analysis);
        return text.ToString();
      }
    }
  }

  sealed class MainWindowVM : Notifier
  {
    readonly Window window;
    readonly List<GameInstall> manualGames = new List<GameInstall>();

    public MainWindowVM(Window window)
    {
      this.window = window;
    }

    public ObservableCollection<GameVM> Games { get; } = new ObservableCollection<GameVM>();

    GameVM selected;
    public GameVM Selected
    {
      get => selected;
      set
      {
        selected = value;
        Changed();
        Changed(nameof(HasSelection));
        Changed(nameof(NoSelection));
        Changed(nameof(CanAct));
        SyncOptionsWithGame();
      }
    }

    public bool HasSelection => Selected != null;
    public bool NoSelection => Selected == null;

    string emptyText = "Looking for your games…";
    public string EmptyText
    {
      get => emptyText;
      set { emptyText = value; Changed(); }
    }

    bool notBusy = true;
    public bool NotBusy
    {
      get => notBusy;
      set { notBusy = value; Changed(); Changed(nameof(CanAct)); }
    }
    public bool CanAct => NotBusy && Selected != null;

    // What "Fix this game" will do.
    public bool Enable3D { get; set; } = true;
    public bool RemoveCardWarning { get; set; } = true;
    public bool FullScreen32Bit { get; set; } = true;
    public bool SmoothGameCursor { get; set; } = true;
    bool stretchToFill;
    public bool StretchToFill
    {
      get => stretchToFill;
      set { stretchToFill = value; Changed(); }
    }

    /// <summary>Options that are a choice rather than a fix start from the game's current state, so Fix never silently undoes them.</summary>
    void SyncOptionsWithGame() => StretchToFill = Selected?.Analysis.Stretch?.IsPatched ?? false;
    /// <summary>0 = recommended for this game, 1 = Windows cursor, 2 = the game's own cursor.</summary>
    public int CursorIndex { get; set; }
    public bool HiRes { get; set; } = true;
    /// <summary>0 = leave as it is, 1 = window, 2 = full screen.</summary>
    public int ScreenIndex { get; set; }

    string log = "Ready.";
    public string Log
    {
      get => log;
      set { log = value; Changed(); }
    }

    void AddLog(string line) => window.Dispatcher.Invoke(() => Log += Environment.NewLine + line);

    public async Task LoadGames()
    {
      NotBusy = false;
      string keep = Selected?.Install.ExePath;
      try
      {
        var found = await Task.Run(() =>
        {
          var installs = SteamLibrary.FindPopcapGames();
          foreach (var manual in manualGames)
            if (!installs.Any(i => SamePath(i.ExePath, manual.ExePath))) installs.Add(manual);
          return installs.Select(i => new GameVM(i, GameFixer.Analyze(i))).ToList();
        });
        Games.Clear();
        foreach (var game in found) Games.Add(game);
        Selected = Games.FirstOrDefault(g => SamePath(g.Install.ExePath, keep)) ?? Games.FirstOrDefault();
        EmptyText = "No PopCap games were found in your Steam library.\n\nPress “Add a game file…” or drop the game's .exe file onto this window.";
      }
      finally
      {
        NotBusy = true;
      }
    }

    static bool SamePath(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public async Task AddFile(string path = null)
    {
      if (path == null)
      {
        var dialog = new OpenFileDialog
        {
          Title = "Choose the game's program file",
          Filter = "Programs (*.exe)|*.exe|All files (*.*)|*.*",
        };
        if (dialog.ShowDialog(window) != true) return;
        path = dialog.FileName;
      }
      if (!File.Exists(path)) return;
      path = Path.GetFullPath(path);

      if (!Games.Any(g => SamePath(g.Install.ExePath, path)) && !manualGames.Any(g => SamePath(g.ExePath, path)))
      {
        string name = null;
        try { name = FileVersionInfo.GetVersionInfo(path).ProductName; }
        catch (IOException) { }
        if (string.IsNullOrWhiteSpace(name)) name = Path.GetFileNameWithoutExtension(path);
        manualGames.Add(new GameInstall { Name = name.Trim(), ExePath = path });
      }
      await LoadGames();
      Selected = Games.FirstOrDefault(g => SamePath(g.Install.ExePath, path)) ?? Selected;
    }

    FixOptions CurrentOptions() => new FixOptions
    {
      Enable3D = Enable3D,
      RemoveCardWarning = RemoveCardWarning,
      Cursor = CursorIndex == 1 ? CursorChoice.Windows : CursorIndex == 2 ? CursorChoice.Game : CursorChoice.Recommended,
      FullScreen32Bit = FullScreen32Bit,
      SmoothGameCursor = SmoothGameCursor,
      StretchToFill = StretchToFill,
      HiRes = HiRes,
      Screen = ScreenIndex == 1 ? ScreenChoice.Windowed : ScreenIndex == 2 ? ScreenChoice.FullScreen : ScreenChoice.Keep,
    };

    public Task FixSelected()
    {
      var options = CurrentOptions();
      return RunOnGame("Fixing", game => GameFixer.Fix(game, options, AddLog), "Done. Start the game from Steam or press Play.");
    }

    public Task UndoSelected() =>
      RunOnGame("Undoing the fix for", game => GameFixer.Undo(game, AddLog), "Done. The game is back as it was.");

    async Task RunOnGame(string verb, Action<GameInstall> action, string success)
    {
      var game = Selected;
      if (game == null || !NotBusy) return;
      NotBusy = false;
      Log = verb + " " + game.Name + "…";
      try
      {
        await Task.Run(() => action(game.Install));
        AddLog(success);
      }
      catch (Exception e) when (e is PatchException || e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException)
      {
        AddLog("Not done: " + e.Message);
      }
      finally
      {
        var analysis = await Task.Run(() => GameFixer.Analyze(game.Install));
        game.Update(analysis);
        if (game == Selected) SyncOptionsWithGame();
        NotBusy = true;
      }
    }

    public void PlaySelected()
    {
      if (Selected == null) return;
      try
      {
        GameFixer.Play(Selected.Install);
        Log = "Starting " + Selected.Name + (Selected.Install.IsSteam ? " through Steam…" : "…");
      }
      catch (Exception e) when (e is Win32Exception || e is InvalidOperationException || e is IOException)
      {
        Log = "Could not start the game: " + e.Message;
      }
    }

    public async Task CopyReport()
    {
      if (!NotBusy) return;
      NotBusy = false;
      try
      {
        var installs = Games.Select(g => g.Install).ToList();
        string report = await Task.Run(() => Report.Build(installs));
        Clipboard.SetText(report);
        Log = "Report copied. Paste it into a new issue on the project's GitHub page. It contains no player names and no game files.";
      }
      catch (System.Runtime.InteropServices.ExternalException)
      {
        Log = "Could not reach the clipboard. Try again.";
      }
      finally
      {
        NotBusy = true;
      }
    }
  }
}
