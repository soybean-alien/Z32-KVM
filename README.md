<h1><picture><source media="(prefers-color-scheme: dark)" srcset="assets/title-dark.svg"><img src="assets/title-light.svg" alt="Z32 KVM"></picture></h1>

![Z32 KVM](assets/hero.png)

<p align="center"><img src="assets/Z32-KVM-Stack.svg" alt="Built with C# 89.7%, Python 8.5% (GitHub language breakdown)"></p>

A Windows tray replacement for the on-monitor buttons of the Sceptre Z32 & any DDC/CI monitor; inputs switched from the tray, scenes on Ctrl+Alt+1 to 9, the monitor's menu on the PC, a test for fading or flicker, built with Anthrop\\c's Claude Opus 5.5, Opus 5.6 & Fable 5.2, input switching tested on real Sceptre Z32s.

## Why it exists

The idea for this came from daily use of three Sceptre Z32 monitors that I share with other computers. Each one has a KVM built in that follows the input, so I wanted to switch inputs from Windows without using the buttons on the monitors. I also wanted to know exactly which monitor I was controlling, by its Windows display number, its model & the graphics-card port it's plugged into. If this sounds like something you've wished for, this app was designed for myself, but I'm sharing it with you:

| Using the monitor's own buttons | With Z32 KVM |
|---|---|
| Inputs are changed in the on-screen menu, one monitor at a time | One click in the tray, or a scene on Ctrl+Alt+1 to 9 that sets every monitor at once |
| Nothing on the PC says which monitor is on which input | Each monitor by display number, model & graphics-card port; the tray icon shows every input |
| Brightness, contrast & colour are set in each monitor's own menu | Sliders for one monitor or all of them, evening dim, night mode & colour presets |
| A monitor that fades, flickers or dims gives you nothing to go on | A test that steps the brightness, reads what the monitor reports & saves a report |
| Buttons that stop responding lock you out of the menu | The settings the monitor exposes over DDC/CI, shown on the PC |

What was tested on real monitors & what wasn't: [What's tested](#whats-tested).

![Z32 KVM window](assets/screenshot.png)

## What it does

The Sceptre Z32's built-in KVM follows the input: switch the input & the keyboard & mouse go with it.

- **Switch inputs** from the tray menu or the window: DisplayPort 1, DisplayPort 2 / USB-C, HDMI 1, HDMI 2.
- **Know which monitor is which.** Each one is shown by its Windows display number & exact model, with the graphics-card port it's plugged into (for example "DP 2 on RTX 5080"), its resolution & refresh rate & where it sits in your Windows layout. **Identify** flashes the number on the screen itself.
- **Scenes.** Set the inputs you want & save them as a scene. Run scene 1 to 9 with **Ctrl+Alt+1** to **Ctrl+Alt+9**, from anywhere.
- **Brightness & contrast** sliders for each monitor, plus one for all of them at once.
- **Evening dim.** Dims at a time you choose & puts each monitor back to its own brightness in the morning.
- **Night mode.** A warm colour for the evening, made with the monitor's own red, green & blue settings. Turning it off restores your daytime colour.
- **Colour presets** (sRGB, 6500 K, 7500 K, user & so on, whatever the monitor offers).
- **Test a monitor** that fades, flickers or dims by itself. **Test…** steps through the brightness levels, shows a dark scene to catch dynamic contrast (DCR), then watches a white screen while reading what the monitor reports, next to a good monitor if you have one. It looks for eco, light-sensor & picture-mode settings too, gives a likely cause & saves a report. It reads the brightness setting, not the light itself, so it asks what you saw. A test you stop early says it didn't finish.
- **Monitor menu on the PC.** **Menu…** shows every setting the monitor lets the PC control (picture mode, colour, sharpness, volume, menu language, resets & so on), so you need its buttons less. What appears depends on the monitor. Settings that aren't standard are shown but never changed.
- **Turn a monitor off or on** from the tray.
- **Display scale & orientation**, the same settings as Windows Settings. An orientation change undoes itself after 15 seconds unless you keep it.
- **Align screens.** One click snaps the Windows display layout so screens that almost touch really touch & their edges line up. Even a few pixels of gap leave an invisible wall the mouse can't cross. Like the orientation setting, it undoes itself after 15 seconds unless you keep it.
- **Smooth dragging between screens with different scaling** (say a 125% monitor next to a 100% one): the window rescales once when you let go, not on every border it crosses.
- **Tray icon shows the current inputs:** one coloured bar per monitor.
- **Display info** in small print: HDR capable & on or off, G-Sync, colour profile & graphics driver version.

It lives in the tray, runs one copy at a time & keeps its memory use low when the window is closed, so it can run all day.

## What's tested

| Part | Tested on |
|---|---|
| Input switching, monitor detection, display info | Real Sceptre Z32 monitors |
| Monitor test | A simulated monitor & one run on a real Sceptre Z32, before the result fixes |
| Monitor menu | A simulated monitor; not yet on a real one |
| Scenes, hotkeys, evening dim, night mode, power, scale, orientation | Built, not yet tested on real monitors |
| Closing when an installer asks | A test copy on Windows 11, with Windows' Restart Manager |

## Install

1. Download `Z32KVM-Setup-<version>.exe` from [Releases](../../releases) & run it. No admin rights needed.
2. It needs the free [.NET Desktop Runtime 8 or newer](https://dotnet.microsoft.com/download/dotnet/8.0) (x64). The installer checks & points you to it if it's missing.
3. Tick **Start with Windows** if you want it in the tray from startup.

Windows 10 or 11, 64-bit. Settings are kept in `%APPDATA%\Z32KVM\settings.json`. The installer isn't code-signed, so SmartScreen may ask you to confirm ("More info", then "Run anyway").

## Good to know

- Turn on **DDC/CI** in each monitor's on-screen menu if a monitor doesn't respond.
- When you switch a monitor to another computer, Windows may stop seeing it, so this PC can't switch it back. Switch back from the other computer or with the monitor's buttons.
- VGA & DVI are hidden at first: the Z32 lists them even though it doesn't have those ports. Right-click the input buttons to show hidden inputs or rename an input (for example "Work laptop").
- Many monitors don't tell the PC whether ECO, DCR or auto brightness is on. If a screen dims by itself, check for them in its own menu first. ECO is often one of the picture modes.
- Port numbers (DP 1, DP 2) come from the graphics driver & may not match the order printed on the card.

## Build from source

```powershell
dotnet publish -c Release -o publish -p:PublishSingleFile=true --self-contained false
```

The installer is built with [Inno Setup 6](https://jrsoftware.org/isinfo.php): `ISCC.exe installer\Z32KVM.iss`. The icon & hero are drawn by `tools/make_art.py` (Python, Pillow).

## Declaration of GenAI usage

All ideas and decisions steered by soybean_alien in cooperation with:

### Claude Opus 5.5

- **Input switching:** DDC/CI input select per monitor, from the tray & the window
- **Monitor identity:** display number, model, graphics-card port, layout map & Identify
- **Scenes:** saved input sets on global hotkeys
- **Picture:** brightness & contrast sliders, evening dim, night mode, colour presets
- **Display settings:** power, scale, orientation, Align screens & smooth dragging between scales
- **Display info:** HDR, G-Sync, colour profile & driver version
- **Branding:** icon, hero banner & screenshot
- **Installer:** per-user Inno Setup installer with the .NET runtime check

### Claude Opus 5.6

- **Monitor test:** brightness steps, dark scene, timed white screen, likely cause & saved report
- **Monitor menu:** the monitor's DDC/CI settings on the PC, non-standard codes read-only
- **Test results:** stopped tests, black screens & settings that never move reported plainly

### Claude Fable 5.2

- **Git:** history cleanup, tag & release
- **Front page:** title, opening line, comparison table & this declaration
- **License:** switch to the MIT License
- **Build:** Windows build of the app & installer
- **Upgrades:** the app exits when an installer or Windows ends its session

## License

[MIT License](LICENSE).

- Built on [.NET 8](https://github.com/dotnet/runtime) Windows Forms. Installer made with [Inno Setup](https://jrsoftware.org/isinfo.php) by Jordan Russell & Martijn Laan.
- Sceptre & Z32 are trademarks of Sceptre Inc. NVIDIA, G-Sync & RTX are trademarks of NVIDIA. Z32 KVM is an unofficial project & isn't affiliated with Sceptre or NVIDIA.
