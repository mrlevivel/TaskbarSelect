# Taskbar Select previews

The [nine-second illustration](find-and-move.gif) shows how the same Projects window can be focused on the right or moved to the left. The monitors, windows, pointer and movement are original diagrams. Animation timing is illustrative. The walkthrough pairs these illustrations with actual controls and a synthetic narration.

## Beta 23 controls

The [renderer](../tools/Render-Docs.cs) draws these Windows Forms controls from a matching Beta 23 executable. It uses four sample displays, example nicknames and in-memory app lists. It prints only its own controls. The examples illustrate selected settings and are separate from the desktop behavior tests in [TESTING.md](../../TESTING.md).

| View | Example |
| --- | --- |
| [Quick setup](quick-setup.png) | The taskbar selection step, with the setup header and navigation cropped out |
| [Displays](displays.png) | Main taskbar, one Ghost Bar, another Windows taskbar and a hidden bar |
| [Apps](apps.png) | Search for Paint while it's closed, with the app excluded |
| [Shortcuts](shortcuts.png) | Display names, directional focus and window actions with shortcuts enabled |
| [Shortcut editor](edit-shortcut.png) | Draft key change for Display 2 |
| [Appearance](appearance.png) | Live custom accent preview before Apply |
| [Settings](settings.png) | The Ghost Bar sensitivity card at its default values |

## Regenerating the still images

Use a disposable, shell-free Windows 11 x64 desktop at 100% scaling. Run only with the matching trusted app build. The fixture refuses a desktop with taskbars. It uses a controller with desktop integration disabled, an in-memory shortcut registrar and an unused test profile. Never point it at a user's settings. It checks that no profile was written and no test forms or shortcuts remain. Windows, fonts and animation timing can affect individual pixels.

Compile the renderer as an x64 .NET Framework 4.8 console application together with `src/TaskbarSelect/AssemblyInfo.cs`. Reference System.Core, System.Drawing and System.Windows.Forms. Supply the path to TaskbarSelect.exe, its independently verified SHA-256 and a new, empty output directory, in that order. Inspect all seven images for layout, unwanted content and privacy before copying the approved files here. The animated illustration is produced separately.

The four filenames ending in `-beta18.png` remain for earlier links. See the [previous image notes](https://github.com/mrlevivel/TaskbarSelect/blob/v1.0.0-beta.22/docs/images/README.md) for their source, controls and hashes.
