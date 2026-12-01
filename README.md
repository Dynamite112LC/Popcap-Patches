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
| Stretch the picture to fill a widescreen display | Older games only, off by default. Removes the black bars in full screen by stretching the 4:3 picture across the screen; the mouse still aims correctly |
| Draw the game's own cursor with each frame | Older games only. Makes the game's own cursor smooth everywhere, including loading screens and pop-ups, and removes a cause of freezes. See [Zuma Deluxe in full screen](#zuma-deluxe-in-full-screen) |
| Cursor | **Recommended** picks per game: the game's own cursor when the tool can make it smooth (older games) or when it is reliable anyway (Direct3D 9 games such as Zuma's Revenge), otherwise the Windows cursor |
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
| Game | Result |
| --- | --- |
| Zuma Deluxe | All checks found; 32-bit full screen, smooth game cursor, optional stretch. Played and confirmed |
| Zuma's Revenge | All checks found; `compat.cfg` and high resolution fixed. Played and confirmed |
| Plants vs. Zombies: Game of the Year | All checks found (the previous version could not patch it) |
| Peggle Deluxe (Steam) | All checks found, 32-bit full screen and smooth game cursor (upstream issues #1, #7). Checked from the file only |
| Chuzzle (Steam) | Video memory check found; its message is spelled "enought" (upstream issues #2, #10). Checked from the file only |
| Bejeweled Twist (Japanese) | Video memory and video card checks found; no DRM launcher (upstream issue #8). Checked from the file only |

The Peggle, Chuzzle and Bejeweled Twist files were the ones attached to the original project's issues. Other games built on the same engine (Bejeweled 2, 3 and Blitz, Peggle Nights) should work the same way, and the earlier byte patterns are kept as a fallback.

If your game says **Version not recognised**, press **Copy report** and paste it into a new issue. The report has the bytes around each test and your graphics card, which is enough to add support. It contains no game files and no player names.

## Issues from the original project

Status of the issues reported on [the1812/Popcap-Patches](https://github.com/the1812/Popcap-Patches/issues):

| Issue | Problem | Status |
| --- | --- | --- |
| [#1](https://github.com/the1812/Popcap-Patches/issues/1) | Peggle Deluxe (Steam): no match | **Fixed.** All checks found; 32-bit full screen and smooth cursor also apply |
| [#2](https://github.com/the1812/Popcap-Patches/issues/2) | Zuma Deluxe support | **Fixed and played.** Full screen with 3D, smooth cursor, optional stretch |
| [#3](https://github.com/the1812/Popcap-Patches/issues/3) | Zuma's Revenge (disc): not working | **Unknown.** No game file was attached; use **Copy report** to help |
| [#4](https://github.com/the1812/Popcap-Patches/issues/4) | Zuma's Revenge (Origin): no match | **Unknown.** Not checked |
| [#5](https://github.com/the1812/Popcap-Patches/issues/5) | Zuma's Revenge: hi-res not activated | **Fixed and played.** See [High resolution in Zuma's Revenge](#high-resolution-in-zumas-revenge) |
| [#6](https://github.com/the1812/Popcap-Patches/issues/6) | Peggle (Steam): Unable to load Steam.dll | **Outside this tool.** A Steam problem; see the Peggle note under [Known limits](#known-limits) |
| [#7](https://github.com/the1812/Popcap-Patches/issues/7) | Peggle: not both full screen and 3D | **Fixed for Zuma Deluxe** (played); the same fix applies to Peggle |
| [#8](https://github.com/the1812/Popcap-Patches/issues/8) | Bejeweled Twist (Japanese): no match | **Fixed.** Both video checks found |
| [#9](https://github.com/the1812/Popcap-Patches/issues/9) | "Too many matches in data" | **Addressed.** The tool now searches only game code and requires one match; no file was attached to confirm |
| [#10](https://github.com/the1812/Popcap-Patches/issues/10) | Chuzzle: no match | **Fixed.** Video memory check found (its message is spelled "enought") |

"Fixed" without "played" means the game file was checked and patched by the tool, but nobody has played the patched game yet.

## Zuma Deluxe in full screen

Zuma Deluxe and other games built on the older PopCap framework had two full-screen problems on Windows 10 and 11, and the tool now fixes both without any wrapper DLL:

- **16-bit colour.** The framework hard-codes full screen as 640x480 in 16-bit colour. No modern display offers 16-bit, so Windows wraps the game in its colour-conversion layer (`DWM8And16BitMitigation`, which Windows adds by itself). The tool changes the one byte that requests 16-bit to 32. It finds that byte by the framework's code pattern, not a fixed address, and leaves Direct3D 9 games alone.
- **The game's own cursor.** Three things combine:
  - The framework turns full-screen page flipping off whenever Windows reports a Tablet PC (`GetSystemMetrics(SM_TABLETPC)`), so 2003-era pen users could see their cursor. Every touchscreen laptop reports a Tablet PC today. Without page flipping, frames go straight to the screen and never contain the cursor.
  - The cursor then exists only because a separate thread paints it straight onto the screen surface, while holding the display lock, whenever the game is idle. Under Windows' full-screen emulation this flickers, and with overlays or wrappers it can deadlock the game.
  - The game only draws a new frame when something changes, so on static screens nothing else would move the cursor.

  The tool keeps page flipping on for Tablet PCs and changes the cursor thread. Instead of painting, it sets the framework's own "cursor needs redrawing" flag, so the game draws a normal frame with the cursor in it. All three changes are found by code shape, and the flag's offset is read from the game's code.

**Black bars and stretching.** On a widescreen display the framework does not switch the display to 640x480. It stays at the desktop resolution and draws its 4:3 picture centred, with black bars at the sides. Windows and graphics-driver scaling settings therefore have no effect. The optional **Stretch the picture to fill a widescreen display** setting changes that one calculation (width = desktop width, left edge = 0), so the picture fills the screen. The mouse follows automatically, because the framework maps it through the same rectangle. It is off by default because everything looks wider. Unticking it later restores the original code from the backup.

Tested on Steam Zuma Deluxe (Intel Iris Xe, 1920x1080, touchscreen): full screen in 32-bit colour with 3D on, the game's own cursor smooth everywhere, stretched to fill the screen with correct aiming, and no freezes.

Wrappers were tried and are not used. dgVoodoo2 fixed the shape, but the cursor still flickered and the game froze within a minute; the freezes involved the Steam overlay's cursor hooks. If you add a DirectDraw wrapper yourself, turn off the Steam overlay for that game. For a borderless window, [DDrawCompat](https://github.com/narzoul/DDrawCompat) has a report of Zuma Deluxe working perfectly on Windows 11.

## High resolution in Zuma's Revenge

The Steam version of Zuma's Revenge cannot turn on high resolution from its own Options screen, even on a fast PC:

- When the game starts, it decides on high resolution using `HKEY_CURRENT_USER\Software\PopCap\ZumasRevenge\HiRes`. It does this before it switches to its Steam settings key, and it saves its decision back there.
- The Options screen saves your choice to `HKEY_CURRENT_USER\Software\SteamPopCap\ZumasRevenge\HiRes`, which the start-up code never reads.

So ticking high resolution in Options restarts the game, which comes back in low resolution every time. This is why editing `compat.cfg` alone never fixed it ([upstream issue #5](https://github.com/the1812/Popcap-Patches/issues/5)). The tool sets `HiRes` in the key the start-up code reads, relaxes `compat.cfg`, and clears any half-finished "keep these settings?" change the game left behind.

After fixing, the first start re-tests your graphics card, so judge 3D and the cursor after one full start.

## Known limits

- **Full screen in older games:** fixed for Zuma Deluxe (see above). Other old games such as the Peggle series are untested; if full screen misbehaves, play in a window. Store versions run the game from `C:\ProgramData\PopCap Games\<Game>\popcapgame1.exe`, so a wrapper DLL placed only in the Steam folder is not loaded.
- **Aspect ratio:** Zuma Deluxe can keep its 4:3 shape with black bars or, with the stretch option, fill a widescreen display. Other games are untested.
- **Laptops with two graphics chips:** the game remembers its 3D test per graphics chip. If it starts on the other chip it tests again.
- **Peggle on Steam:** if a patched Peggle reports *Unable to load Steam.dll*, see [this Steam guide](https://steamcommunity.com/sharedfiles/filedetails/?id=2328380020).

## Where things are kept

- Backups: `%LOCALAPPDATA%\PopcapPatches\Backups`, one folder per game.
- Game settings: `HKEY_CURRENT_USER\Software\` under `SteamPopCap`, `Steam` or `PopCap` depending on the game. The tool finds the right one.

## Command line

```
PopcapPatches.exe --report report.txt [extra-game.exe ...]
PopcapPatches.exe --patch-copy game.exe patched.exe
PopcapPatches.exe --fix game.exe [--stretch]
PopcapPatches.exe --undo game.exe
```

`--report` writes the same report as the button. `--patch-copy` writes a patched copy and leaves the original alone. `--fix` and `--undo` do the same as the buttons, with the default choices. Their log goes to `%TEMP%\PopcapPatches-last.txt`.

## Building

Requires the .NET SDK (8 or later) on Windows. The app targets .NET Framework 4.8, which is part of Windows 10 and 11, so the result is a single small `.exe`.

```
dotnet build -c Release
dotnet test
```

Tests that use real game files run when Zuma Deluxe, Zuma's Revenge or Plants vs. Zombies are installed from Steam in the default folder, and pass trivially otherwise. To also test Peggle, Chuzzle and the Japanese Bejeweled Twist, set `POPCAP_EXTRA_GAMES` to a folder containing `Peggle.exe`, `Chuzzle.exe` and `BejeweledTwist.exe`. They only read the installed games; patching is tested on copies. If `dotnet test` reports *No test is available*, the folder path is too long for .NET Framework: clone the repository to a shorter path such as `C:\src`.

GitHub Actions builds and tests every push and pull request (`.github/workflows/build.yml`) and keeps the program as a downloadable build artifact.

## Releasing

Set `<Version>` in `PopcapPatches/PopcapPatches.csproj`, merge to `master`, then push a matching tag:

```
git tag v2.2.0
git push origin v2.2.0
```

`.github/workflows/release.yml` checks the tag matches the version, builds and tests on GitHub's machines, and publishes the release with `PopcapPatches.exe` and its SHA-256. Releases are not code-signed yet, so Windows SmartScreen may warn on first run. The workflow is ready for free signing through SignPath Foundation; [docs/SIGNING.md](docs/SIGNING.md) lists the steps.
