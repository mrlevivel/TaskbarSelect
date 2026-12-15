# Taskbar Select

**Find a window on another monitor and bring it here with one click.**

I use four monitors. When I lose track of a folder, I hover over its thumbnail on my taskbar to see where it is. I can right-click to focus it there or left-click to bring it to me.

[**Download Setup (recommended)**](https://github.com/mrlevivel/TaskbarSelect/releases/download/v1.0.0-beta.23/TaskbarSelect-1.0.0-beta.23-Setup.exe) · [Portable ZIP](https://github.com/mrlevivel/TaskbarSelect/releases/download/v1.0.0-beta.23/TaskbarSelect-1.0.0-beta.23-portable.zip) · [Checksums & release notes](https://github.com/mrlevivel/TaskbarSelect/releases/tag/v1.0.0-beta.23) · [User guide](docs/USER_GUIDE.md)

Free and open source · Windows 11 x64 · Beta 23 · **Unsigned downloads**

<a id="see-it-in-action"></a>

![Two monitors show the Projects folder outlined on the right. A right-click focuses it there. A left-click on its thumbnail brings it to the left monitor.](docs/images/find-and-move.gif)

[Narrated walkthrough (2:15, MP4)](https://github.com/mrlevivel/TaskbarSelect/releases/download/v1.0.0-beta.23/TaskbarSelect-overview.mp4) · [Read the steps](docs/USER_GUIDE.md#window-movement)

<a id="what-it-does"></a>

## Find it, focus it or bring it here

| On the main Windows taskbar or Ghost Bar | What happens |
| --- | --- |
| Hover over a window **thumbnail** | Preview the window on its own screen. The focus frame highlights it when enabled. |
| **Right-click** the thumbnail | Focus it there without moving it. |
| **Left-click** the thumbnail | Bring that window to the monitor you clicked on. |

If the app has just one window, click its icon directly. **Undo** puts the window back.

**Win+Shift+←/→** moves the active window. Taskbar Select lets you bring over a minimized or background window without focusing it first.

## Choose which monitors get a taskbar

Keep the main Windows taskbar. On each secondary display, keep the Windows taskbar, hide it, or choose **Ghost Bar**. Ghost Bar appears when you hover at the bottom center and gets out of the way when you leave.

[![Displays tab showing four monitors. Display 2 uses Ghost Bar, Display 3 keeps its Windows taskbar and Display 4 has no bar.](docs/images/displays.png)](docs/images/displays.png)

<details>
<summary><strong>See the other four tabs</strong></summary>

### Apps

Search installed apps and exclude one from window moves and Ghost Bar, even while it's closed.

![The Apps tab has an exclusion switch for each app](docs/images/apps.png)

### Shortcuts

Send a window straight to a display, switch focus, open the layout picker or undo a move. Select a row to change its keys.

![Shortcut overview with named displays and key combinations](docs/images/shortcuts.png)

### Appearance

Preview the active and hovered windows together. Choose a frame style, lighting and a preset or custom accent.

![The live custom color editor shows both window outlines](docs/images/appearance.png)

### Settings

Adjust the Ghost Bar hover area and delay. Use **Try it** to preview the result.

![Sensitivity sliders and the Ghost Bar preview in Settings](docs/images/settings.png)

[How these illustrations and control previews were made](docs/images/README.md)

</details>

<a id="install-and-get-started"></a>

## Get started

**New in Beta 23** · [Quick setup](docs/USER_GUIDE.md#quick-setup) lets you try this with a sample folder before moving any of your own windows.

1. **Verify your download.** Compare the file's SHA-256 with its entry in [SHA256SUMS.txt](https://github.com/mrlevivel/TaskbarSelect/releases/download/v1.0.0-beta.23/SHA256SUMS.txt). Setup installs for your Windows user. For the portable version, extract the entire ZIP first.
2. In Windows, open **Settings → Personalization → Taskbar → Taskbar behaviors** and enable **Show my taskbar on all displays**.
3. Open **Quick setup**. Use **Identify** to match the displays, choose your taskbars and leave **Move windows with a click** on to try the example above. Practice with the sample folder, then select **Finish**. You can reopen setup from **Displays**.
4. To use shortcuts, turn on **Keyboard shortcuts**. With the default keys, **Ctrl+Shift+2** sends the active window straight to Display 2. New profiles start with shortcuts off. Upgrading keeps your saved choices.

**Windows may show “Windows protected your PC”** because the downloads are unsigned. A checksum verifies the file against the published copy. It doesn't establish publisher identity. Keep Windows security protections enabled. If Windows blocks the download or Setup, stop and [report the warning](https://github.com/mrlevivel/TaskbarSelect/issues/new/choose).

<a id="shortcuts-updates-and-more"></a>

## Good to know

- **Closing the window** leaves Taskbar Select in the tray. **Pause all** restores managed taskbars. Use **Restore and exit** to quit. If the interface is unavailable, see [recovery steps](docs/USER_GUIDE.md#recovery).
- **Updates are manual.** Choose **Settings → Check for updates**. Installed copies can download and install after confirmation. Portable copies [update manually](docs/USER_GUIDE.md#guided-updates). Both share preferences unless you [use a test profile](docs/USER_GUIDE.md#isolated-portable-trial).
- **Administrator support is optional** for apps such as Task Manager. Turn it fully off before updating or uninstalling. Each new build needs [fresh approval](docs/USER_GUIDE.md#optional-administrator-support).
- **Privacy.** Settings stay on your PC. There are no ads or analytics. Update checks and downloads contact GitHub only on request. [What the app reads and stores](docs/USER_GUIDE.md#privacy-and-diagnostics).

<a id="beta-limitations"></a>

## Beta limits and feedback

Windows updates can change Explorer's taskbar behavior. If two thumbnail titles are identical, Taskbar Select can leave the choice to Windows. Native snapping can leave a gap at a hidden taskbar. [Experimental snapping](docs/USER_GUIDE.md#experimental-snapping-session-opt-in) is optional and starts off each session. Fullscreen games and protected apps can refuse moves.

Most physical testing has been on one four-monitor PC. Mixed scaling, reconnects, sleep and wake, and different Windows builds need more coverage. [Testing scope](TESTING.md) · [Try a short check](docs/BETA_TEST_GUIDE.md#short-check)

<a id="help-and-privacy"></a>

[Report a bug](https://github.com/mrlevivel/TaskbarSelect/issues/new/choose) with your app version, monitor layout and steps to reproduce it. Remove personal paths, window titles, raw settings and serial numbers before posting. [Report security issues privately](SECURITY.md#reporting).

[MIT license](LICENSE) · [Build and contribute](CONTRIBUTING.md) · [Artwork](assets/ARTWORK.md)
