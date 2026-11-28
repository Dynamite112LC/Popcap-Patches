# Popcap Patches

Fixes 3D graphics, high resolution and cursor problems in old PopCap games on Windows 10 and 11, in one click.

Based on [the1812/Popcap-Patches](https://github.com/the1812/Popcap-Patches) and [cheez3d/popcap-patches](https://github.com/cheez3d/popcap-patches/).

## Why games need fixing

PopCap games from 2004–2010 test your graphics card when they start. Those tests were written before modern graphics cards existed and often get the answer wrong. The most common one reports **"Not enough video memory"** on cards with gigabytes of it. The game then turns 3D off, which makes it slower, blurrier and prone to a flickering or vanishing mouse pointer.

This tool switches those outdated tests off and sets the game's options for you.

## How to use it

1. Download `PopcapPatches.exe` from the [Releases](../../releases) page and open it. There is nothing to install.
2. Your PopCap games from Steam are listed on the left. Each shows its state:
   - 🔴 **Needs fixing**: the game has blocked 3D.
   - ⚪ **Working, fix optional**: no problem reported, but you can still apply the fix and settings.
   - 🟢 **Fixed**.
   - 🟠 **Fix again**: Steam has put the original file back, usually after an update or "Verify integrity of game files".
3. Pick a game, choose what to fix, and press **Fix this game**.
4. Start the game from Steam as usual, or press **Play**.

Changed your mind? Press **Undo**. The game file, `compat.cfg` and settings go back exactly as they were. Your volume, saves and other preferences are never touched.

Game not listed (disc, PopCap or other download)? Press **Add a game file…** or drag the game's `.exe` onto the window.

### What the options do

| Option | What it changes |
| --- | --- |
| Turn on smooth 3D graphics | Removes the video memory test, turns 3D on, and makes the game re-test your card |
| Remove the "unsupported video card" warning | Removes the warning that discourages 3D on cards the game does not know |
| Use 32-bit colour in full screen | Older games (for example Zuma Deluxe) ask for 16-bit colour in full screen, which Windows can only emulate. This makes them ask for 32-bit instead. See [Zuma Deluxe in full screen](#zuma-deluxe-in-full-screen) |
| Cursor | **Recommended** picks per game: the Windows cursor for older DirectDraw games, whose own cursor flickers, and the game's own cursor for Direct3D 9 games such as Zuma's Revenge, where the Windows cursor can vanish in full screen |
| Use high-resolution graphics | Turns on the sharper art in games that have it (for example Zuma's Revenge) and relaxes the rule that only allows it on NVIDIA and ATI cards. See [High resolution in Zuma's Revenge](#high-resolution-in-zumas-revenge) |
| Screen | Sets whether the game starts in a window or full screen |

## Steam achievements

Fixed games keep their Steam achievements:

- The fix only changes the graphics tests inside the game. It never writes to `steam_api.dll` and checks afterwards that the file is unchanged.
- Achievements only register when Steam starts the game. Use Steam or the tool's **Play** button, not the `.exe` directly.

## Games

The tool finds the tests by looking for the game's own error messages, so it is not limited to a fixed list of versions. These Steam versions have been checked:

| Game | Result |
| --- | --- |
| Zuma Deluxe | All tests found; full screen switched to 32-bit colour with the Windows cursor |
| Zuma's Revenge | All tests found, `compat.cfg` updated for 3D and high resolution |
| Plants vs. Zombies: Game of the Year | All tests found (the previous version of this tool could not patch it) |

Games reported to work with the previous version (Bejeweled 2, 3, Blitz and Twist; Peggle Deluxe and Nights) use the same engine and the earlier patterns are kept as a fallback.

If your game says **Version not recognised**, press **Copy report** and paste it into a new issue. The report has the bytes around each test and your graphics card, which is enough to add support. It contains no game files and no player names.

## Zuma Deluxe in full screen

Zuma Deluxe and other games built on the older PopCap framework had two full-screen problems on Windows 10 and 11, and the tool now fixes both without any wrapper DLL:

- **16-bit colour.** The framework hard-codes full screen as 640x480 in 16-bit colour. No modern display offers 16-bit, so Windows wraps the game in its colour-conversion layer (`DWM8And16BitMitigation`, which Windows adds by itself). The tool changes the one byte that requests 16-bit to 32. It finds that byte by the framework's code pattern, not a fixed address, and leaves Direct3D 9 games alone.
- **The game's own cursor.** With custom cursors on, a separate thread paints the cursor straight onto the screen surface, outside the game's normal drawing, while holding the display lock. Under Windows' full-screen emulation this flickers, and with overlays or wrappers it can deadlock the game. With the Windows cursor the thread stays idle.

Tested on Steam Zuma Deluxe (Intel Iris Xe, 1920x1080): full screen in 32-bit colour with 3D on, a smooth cursor, and no freezes. The game only renders at 640x480 (4:3), so it shows black bars on a widescreen display. To fill the screen instead, set your graphics driver's scaling to "Stretch". The picture will look wide.

Wrappers were tried and are not used. dgVoodoo2 fixed the shape, but the cursor still flickered and the game froze within a minute; the freezes involved the Steam overlay's cursor hooks. If you add a DirectDraw wrapper yourself, turn off the Steam overlay for that game. For a borderless window, [DDrawCompat](https://github.com/narzoul/DDrawCompat) has a report of Zuma Deluxe working perfectly on Windows 11.

## High resolution in Zuma's Revenge

The Steam version of Zuma's Revenge cannot turn on high resolution from its own Options screen, even on a fast PC:

- When the game starts, it decides on high resolution using `HKEY_CURRENT_USER\Software\PopCap\ZumasRevenge\HiRes`. It does this before it switches to its Steam settings key, and it saves its decision back there.
- The Options screen saves your choice to `HKEY_CURRENT_USER\Software\SteamPopCap\ZumasRevenge\HiRes`, which the start-up code never reads.

So ticking high resolution in Options restarts the game, which comes back in low resolution every time. This is why editing `compat.cfg` alone never fixed it ([upstream issue #5](https://github.com/the1812/Popcap-Patches/issues/5)). The tool sets `HiRes` in the key the start-up code reads, relaxes `compat.cfg`, and clears any half-finished "keep these settings?" change the game left behind.

After fixing, the first start re-tests your graphics card, so judge 3D and the cursor after one full start.

## Known limits

- **Full screen in older games:** fixed for Zuma Deluxe (see above). Other old games such as the Peggle series are untested; if full screen misbehaves, play in a window. Store versions run the game from `C:\ProgramData\PopCap Games\<Game>\popcapgame1.exe`, so a wrapper DLL placed only in the Steam folder is not loaded.
- **Aspect ratio:** in full screen these 4:3 games may be stretched or cropped on wide screens. A wrapper set to keep the aspect ratio fixes this.
- **Laptops with two graphics chips:** the game remembers its 3D test per graphics chip. If it starts on the other chip it tests again.
- **Peggle on Steam:** if a patched Peggle reports *Unable to load Steam.dll*, see [this Steam guide](https://steamcommunity.com/sharedfiles/filedetails/?id=2328380020).

## Where things are kept

- Backups: `%LOCALAPPDATA%\PopcapPatches\Backups`, one folder per game.
- Game settings: `HKEY_CURRENT_USER\Software\` under `SteamPopCap`, `Steam` or `PopCap` depending on the game. The tool finds the right one.

## Command line

```
PopcapPatches.exe --report report.txt [extra-game.exe ...]
PopcapPatches.exe --patch-copy game.exe patched.exe
```

`--report` writes the same report as the button. `--patch-copy` writes a patched copy and leaves the original alone.

## Building

Requires the .NET SDK (8 or later) on Windows. The app targets .NET Framework 4.8, which is part of Windows 10 and 11, so the result is a single small `.exe`.

```
dotnet build -c Release
dotnet test
```

Tests that use real game files run when Zuma Deluxe, Zuma's Revenge or Plants vs. Zombies are installed from Steam in the default folder, and pass trivially otherwise. They only read the installed games; patching is tested on copies. If `dotnet test` reports *No test is available*, the folder path is too long for .NET Framework: clone the repository to a shorter path such as `C:\src`.
