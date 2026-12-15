# Taskbar Select

Use **Displays → Quick setup** to enable click-to-move. With two folders open, hover over their taskbar thumbnails. When enabled, the focus frame highlights the matching window on its own monitor.

| On the main Windows taskbar or Ghost Bar | What happens |
| --- | --- |
| Right-click the thumbnail | Focus that window on its current screen. |
| Left-click the thumbnail | Bring it to the screen you clicked on. |
| Left-click the taskbar icon of an app with one window | Bring the window here, even if another app covers it. |
| Choose **Undo** in Taskbar Select | Reverse the last eligible move. |

Windows can change how Explorer handles thumbnails. When two thumbnails in a Windows taskbar group have identical titles, Taskbar Select skips their hover cue and leaves those right-clicks to Windows.

## Install or try the app

**Windows 11 x64 · Unsigned beta · Free and open source**

1. Download Setup or the portable ZIP and `SHA256SUMS.txt` from the same [official release](https://github.com/mrlevivel/TaskbarSelect/releases). Compare the SHA-256 of the downloaded file with its entry in that list. A matching hash checks file integrity. It cannot establish who published a file. If SmartScreen or another security tool blocks the download, stop and report the warning. Keep Windows protections enabled.
2. Run Setup normally for your Windows user, or extract the whole ZIP and open `TaskbarSelect.exe`. Keep `MultiAppPopupCache.dll` beside the app. Its checksum applies to the installed or extracted DLL. Source archives are for building the app. Windows 11 normally includes the required .NET Framework.
3. In Windows, enable **Settings → Personalization → Taskbar → Taskbar behaviors → Show my taskbar on all displays**.
4. Open **Displays → Quick setup**. Choose **Identify** to see the numbers on your monitors. The main taskbar stays visible. For each secondary screen choose **Windows taskbar**, **Ghost Bar** or **Hidden**.
5. Review **Move windows with a click**, **Focus frame**, **Keyboard shortcuts** and **Start with Windows**. Try moving the sample folder in both directions. **Finish** applies the choices. **Skip setup** or **Cancel** discards the draft.

On a fresh profile, skipping setup keeps the normal taskbars and leaves movement, Ghost Bar and global shortcuts off. To enable movement later, open **Displays → All displays → Bring windows to the taskbar I click**. If a monitor is waiting on Windows, select it to see its status and choose **Refresh**.

Closing the settings window leaves the app in the tray. **Start minimized to tray** controls how a manual launch opens. **Start with Windows** controls sign-in. Use the tray menu to reopen settings or choose **Restore and exit** to quit.

## Move, focus and undo

- **Keep window size** preserves the window's pixel dimensions where possible. **Keep relative size and position** scales it to the destination's usable area. A smaller screen or an app's minimum size may limit the result.
- In **Apps**, search for an installed app even if it's closed. Turn on its exclusion to leave all its windows out of moves and Ghost Bar. Turn the switch off to include them again.
- **Pause moves** stops movement and suppresses Ghost Bar while retaining taskbar visibility choices. **Pause all** also restores managed taskbars.
- **Undo** reverses a recent move, layout or Taskbar Select shortcut minimize. Undoing a maximized move restores the previous screen and saved floating size and position. If a minimized window was already restored, closed or changed, one Undo clears that obsolete entry and leaves earlier history intact.

## Use Ghost Bar

Pick **Ghost Bar** on a secondary display. Hover at its bottom center to reveal running apps. Move away or press Esc to dismiss it. Ghost Bar leaves the full display available and stays hidden over fullscreen destinations.

For an app with several windows, hover over or click its icon to see thumbnails and titles. An icon and title can stand in for an unavailable thumbnail. **Focus here** restores or focuses a local choice. **Bring to this screen** moves a remote choice. A single-window icon can also minimize the already active local window. Local actions preserve the previous move's Undo entry.

In **Settings → Ghost Bar sensitivity**, drag a slider or enter a value. **Try it** plays a sample. **Use defaults** resets all three values.

| Setting | Range | Fresh profile |
| --- | --- | --- |
| Activation width | 80–960 physical pixels | 480 px |
| Activation height | 1–96 physical pixels | 6 px |
| Hover delay | 100–1,500 ms | 100 ms |

Focus either size field to see the activation area on each eligible display. Ghost Bar waits while that indicator is visible. For stacked monitors, increase the height and pause briefly before crossing to the lower screen. To avoid accidental openings, shrink the area or increase the delay. Changes save immediately across Ghost Bars. Older settings files without a saved height keep their 24 px fallback.

## Set your shortcuts

Enable **Keyboard shortcuts** on the **Shortcuts** tab. New profiles start with them off. Upgrading keeps your choices, including custom and disabled bindings.

| Default keys | Action |
| --- | --- |
| Ctrl+Shift+1 through 4 | Move the active window to the corresponding display. |
| Ctrl+Shift+Backspace | Undo the last eligible action. |
| Ctrl+Shift+M | Minimize the active window. |
| Ctrl+Shift+P | Toggle always on top. |
| Ctrl+Shift+W | Request a normal close, including any save prompts. |
| Ctrl+Shift+Space | Search apps on the last focused display. |
| Ctrl+Alt+Shift+Arrow | Switch focus in that direction. |
| Ctrl+Alt+Shift+Space | Open the layout picker on the active window's monitor. |

Select a row to edit it. Choose at least two of Ctrl, Alt and Shift. Click **Main key** and press the key you want, enter the whole combination or use the list. Esc stops key capture. Check for conflicts and select **Save**. To disable one action, switch it off in its editor and save. Display bindings follow Windows numbers and stay saved while disconnected. Choose keys for extra displays as needed.

In the layout picker, use the arrow keys and Enter or click a tile to choose a half, quarter or centered layout. Exclusions, minimum sizes, pause and fullscreen rules still apply. **Allow moving fullscreen apps** starts off. Exclusive fullscreen games can refuse moves.

A lit top-left corner marks a window pinned by Taskbar Select. Pinning is a toggle outside Undo. Pins and shortcut minimize respect exclusions and **Pause all**. A normal exit releases the app's pins. If a forced exit leaves one behind, reopen the app and unpin the window or close it. Disabling Administrator support requires confirmed cleanup of its pins.

## Search and customize

Use Ghost Bar's search icon or the search shortcut. Clicking a desktop selects that display too. Choose a result to open the app or bring a verified window here. If placement can't be confirmed, position it manually. Press Esc, click outside or repeat the shortcut to dismiss search and cancel pending placement. Search looks for apps and never executes a typed command.

Right-click a result, press the Apps key or use Shift+F10 for options. **Open new window** is limited to verified standard Google Chrome desktop shortcuts. Profile shortcuts, web apps and packaged entries are excluded. If the new Chrome window can't be verified, existing Chrome windows stay put.

In **Appearance**, choose **Focus frame** and compare **Focused** with **Thumbnail hover**. Choose Muted edge or Accent outline. Lighting options include None, Soft glow, Illuminated, Energy flow, Settle and Corners. A new profile starts with Forest Green, Muted edge and no lighting.

Hover over a swatch to preview it. Click to save. Choose **+** to mix a color or enter six hex digits. Check the focused window in front and the hover color behind it. **Apply** saves the color. **Cancel** keeps your previous choice. The accent also affects the app and tray icon. Windows may cache a pinned icon.

## Taskbar gaps and experimental snapping

Windows snapping and already-maximized windows can leave a gap where a taskbar was hidden. Taskbar Select leaves those native layouts alone. Try restoring and maximizing again.

**Shortcuts → Experimental snapping** starts off each session. When enabled, Windows+Left/Right moves eligible resizable windows through display halves. It uses the full display where Taskbar Select hides the taskbar, and the work area where it is visible. Native Snap Assist, groups, suggestions and quarters may behave differently. Turn it off to restore Windows key handling without changing current positions.

Minimized, maximized, fullscreen, shell and unverified windows are excluded from this mode. Pause, exclusions and administrator permissions apply. Use Undo to reverse an eligible step.

## Updates and Administrator support

Open **Settings → Check for updates** to read release notes. Checking uses GitHub's public release feed. Private and draft releases are unavailable there. The app checks only when you ask. There is no background polling or automatic installation.

- **Installed copy** — Open it normally. Choose **Download update**. You can cancel the download. Once verified, choose **Install update** and confirm before Setup opens. The updater verifies the expected installer and release checksum.
- **Portable or isolated copy** — Update manually through the official releases link. Extract the full portable ZIP. Exit the previous copy before switching. Installed and portable copies normally share settings and the Startup entry.
- **Administrator support** — Turn this on in Settings only if you want to control elevated windows. Approve Windows yourself using your usual account. Approval is remembered for this exact build across restarts. Search launches retain normal permissions when the main app is started normally. Approval adds no scheduled logon trigger or service.

**Before upgrading or uninstalling**, turn Administrator support off in the update window or Settings. Approve removal if Windows asks and wait for confirmed Off. If you cancel or removal fails, follow the status message and retry. Setup stops before replacing files if approval, shutdown or recovery remains unresolved. Never remove protected helper, approval or recovery files manually.

Upgrading preserves preferences and the Startup choice. Turn support back on after the upgrade if you want it. A changed build needs fresh approval. For older private beta 16 installations, update manually once to use the public feed.

## Try a separate portable profile

For a clean trial without changing normal preferences, first choose **Restore and exit** on the running copy and confirm restoration succeeds. Open PowerShell in the newly extracted portable folder. Use a new profile name for each fresh trial.

```powershell
$testProfile = Join-Path $env:LOCALAPPDATA 'TaskbarSelect-isolated-trial'
Start-Process -FilePath (Join-Path $PWD 'TaskbarSelect.exe') -ArgumentList ('--test-profile "{0}"' -f $testProfile)
```

The title should say **isolated test**. The trial has separate preferences and recovery data. Startup changes and production uninstall are disabled. Only one controller can manage the desktop. Choose **Restore and exit** before switching back. If the trial interface is unavailable, run the following in the same PowerShell session.

```powershell
.\TaskbarSelect.exe --test-profile "$testProfile" --restore
```

## Recovery and uninstall

**Pause all** restores managed taskbars. For the regular profile, if the interface is unavailable, open PowerShell in the app folder and run the following command.

```powershell
.\TaskbarSelect.exe --restore
```

Check for errors and confirm the taskbars are back. If recovery fails, stop and keep the app, settings and recovery files. Never delete recovery records. For a trial, include its original profile path as shown above.

Before a fresh-install test or uninstall, privately back up `%LOCALAPPDATA%\TaskbarSelect\settings.json` and any `Taskbar Select.lnk` from `shell:startup`. Record its target and Windows Startup-app state. After stopping the app, restore backed-up choices to their original location. Restore a Startup shortcut only if its target still exists.

Remove the installed app through **Windows Settings → Apps → Installed apps → Taskbar Select**. Uninstall requires recovery and confirmed removal of the saved administrator task and protected helper files before it removes settings and the app's Startup shortcut. Empty protected parent directories or inactive manual launcher staging may remain. Deleting a portable folder leaves shared preferences and any installed copy in place. Disable Startup first if the shortcut points to that folder.

## Privacy, help and license

There is no telemetry or advertising. Settings and recovery data stay local. Update checks and downloads contact GitHub without an account token. GitHub receives ordinary connection metadata such as your IP address. No settings, window titles, monitor data or diagnostics are sent with those requests. Opening a link uses your browser.

Check **Copy diagnostics** output and screenshots before sharing. Display models and layout can identify a setup. Keep raw settings and unreviewed `--inspect` output private. Use the bundled `SECURITY.md` for sensitive reports.

- [User guide](https://github.com/mrlevivel/TaskbarSelect/blob/main/docs/USER_GUIDE.md) · [Tester guide](https://github.com/mrlevivel/TaskbarSelect/blob/main/docs/BETA_TEST_GUIDE.md) · [Report a bug](https://github.com/mrlevivel/TaskbarSelect/issues/new/choose)
- Read `RELEASE_NOTES.md` for changes and `TESTING.md` for coverage. Live multi-monitor trials have been limited to one four-monitor Windows 11 PC. Windows 10, alternative taskbars, physical mixed-DPI setups and broader protected-app support remain unverified.
- This package includes the MIT `LICENSE` and artwork credits in `ARTWORK.md`.
