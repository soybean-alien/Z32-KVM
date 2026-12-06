# Z32 KVM

![Z32 KVM](assets/hero.png)

<p align="center"><img src="assets/Z32-KVM-Stack.svg" alt="Built with C# and Python"></p>

A small Windows tray app that switches your monitors' inputs from the PC, so you never have to reach for the buttons on the monitor. It was made for the Sceptre Z32, whose built-in KVM follows the input: switch the input and the keyboard and mouse go with it. It works with any monitor that supports DDC/CI.

![Z32 KVM window](assets/screenshot.png)

## What it does

- **Switch inputs** from the tray menu or the window: DisplayPort 1, DisplayPort 2 / USB-C, HDMI 1, HDMI 2.
- **Know which monitor is which.** Each one is shown by its Windows display number and exact model, with the graphics-card port it's plugged into (for example "DP 2 on RTX 5080"), its resolution and refresh rate, and where it sits in your Windows layout. **Identify** flashes the number on the screen itself.
- **Scenes.** Set the inputs you want and save them as a scene. Run scene 1 to 9 with **Ctrl+Alt+1** to **Ctrl+Alt+9**, from anywhere.
- **Brightness and contrast** sliders for each monitor, plus one for all of them at once.
- **Evening dim.** Dims at a time you choose and puts each monitor back to its own brightness in the morning.
- **Night mode.** A warm colour for the evening, made with the monitor's own red, green and blue settings. Turning it off restores your daytime colour.
- **Colour presets** (sRGB, 6500 K, 7500 K, user and so on, whatever the monitor offers).
- **Turn a monitor off or on** from the tray.
- **Display scale and orientation**, the same settings as Windows Settings. An orientation change undoes itself after 15 seconds unless you keep it.
- **Align screens.** One click snaps the Windows display layout so screens that almost touch really touch and their edges line up. Even a few pixels of gap leave an invisible wall the mouse can't cross. Like the orientation setting, it undoes itself after 15 seconds unless you keep it.
- **Smooth dragging between screens with different scaling** (say a 125% monitor next to a 100% one): the window rescales once when you let go, not on every border it crosses.
- **Tray icon shows the current inputs:** one coloured bar per monitor.
- **Display info** in small print: HDR capable and on or off, G-Sync, colour profile and graphics driver version.

It lives in the tray, runs one copy at a time and keeps its memory use low when the window is closed, so it can run all day.

## Install

1. Download `Z32KVM-Setup-<version>.exe` from [Releases](../../releases) and run it. No admin rights needed.
2. It needs the free [.NET Desktop Runtime 8 or newer](https://dotnet.microsoft.com/download/dotnet/8.0) (x64). The installer checks and points you to it if it's missing.
3. Tick **Start with Windows** if you want it in the tray from startup.

Windows 10 or 11, 64-bit. Settings are kept in `%APPDATA%\Z32KVM\settings.json`.

## Good to know

- Turn on **DDC/CI** in each monitor's on-screen menu if a monitor doesn't respond.
- When you switch a monitor to another computer, Windows may stop seeing it, so this PC can't switch it back. Switch back from the other computer or with the monitor's buttons.
- VGA and DVI are hidden at first: the Z32 lists them even though it doesn't have those ports. Right-click the input buttons to show hidden inputs or rename an input (for example "Work laptop").
- Port numbers (DP 1, DP 2) come from the graphics driver and may not match the order printed on the card.

## Build from source

```powershell
dotnet publish -c Release -o publish -p:PublishSingleFile=true --self-contained false
```

The installer is built with [Inno Setup 6](https://jrsoftware.org/isinfo.php): `ISCC.exe installer\Z32KVM.iss`. The icon and hero are drawn by `tools/make_art.py` (Python, Pillow).

## Credits and AI disclosure
- Made by **soybean_alien**. Licensed under the **GNU General Public License v3.0** (see [LICENSE](LICENSE)).
- Built on [.NET 8](https://github.com/dotnet/runtime) Windows Forms. Installer made with [Inno Setup](https://jrsoftware.org/isinfo.php) by Jordan Russell and Martijn Laan.
- Sceptre and Z32 are trademarks of Sceptre Inc. NVIDIA, G-Sync and RTX are trademarks of NVIDIA. Z32 KVM is an unofficial project and isn't affiliated with Sceptre or NVIDIA.
- **AI disclosure:** Z32 KVM was designed with and written by **Claude Code (Anthropic, Claude Opus 5.5)**, directed and tested by the author. Input switching, monitor detection and the display info were tested on real Sceptre Z32 monitors before release.
