# Taskbar Select 1.0.0-beta.22

**Beta 22 for Windows 11 x64**

## What changed

- On the main Windows taskbar or Ghost Bar, hover over the body of a thumbnail to preview that window on its own monitor. With **Focus frame** enabled, the preview uses a contrasting color. Right-click to focus the window where it is. The frame changes to your focus color in place. Turning **Focus frame** off keeps the Ghost Bar preview available without its outline.
- Left-click a thumbnail on another monitor to bring the selected window there. Taskbar Select gives a minimized window time to restore on the first click. Undo returns the moved window to its previous monitor.
- If two native thumbnails have identical titles, Taskbar Select skips the hover cue and leaves their right-clicks to Windows. Other, uniquely identifiable thumbnails in the group still work. Windows also handles the right-click when it does not expose an activation action for a thumbnail.
- **Keep relative size and position** now resizes windows more smoothly between differently sized monitors.
- The Taskbar Select window opens directly on the selected monitor when brought over from a minimized state. Pausing window moves also pauses the Windows thumbnail reader.

## Install or upgrade

In an installed beta 21 copy, open **Settings > Check for updates**. For a manual installation, verify **TaskbarSelect-1.0.0-beta.22-Setup.exe** or **TaskbarSelect-1.0.0-beta.22-portable.zip** against the accompanying **SHA256SUMS.txt**. These packages are unsigned.

Before upgrading an installed copy, turn **Administrator support** off and wait for the app to confirm. Setup preserves your preferences and Startup choice. To try the portable copy with separate preferences, see **Isolated Portable Trial** in the bundled README.

## Known limitations

- Native Windows snapping can leave space where a hidden taskbar used to be. Optional **Experimental snapping** provides separate Windows+Left/Right placement and starts Off each launch. Snap Assist, groups, and quarter layouts can behave differently.
- Mirrored or remote displays can have generic names when Windows cannot identify a unique active monitor. Controls that rely on the monitor identity may be unavailable in that case.
- Physical validation covers a four-monitor Windows 11 desktop. Other display hardware, mixed scaling, prolonged lock and wake, and different-account Windows approval have limited coverage.

See the bundled **TESTING.md** for verification scope.
