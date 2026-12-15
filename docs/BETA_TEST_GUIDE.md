# Beta Tester Guide

> **Beta 23 for Windows 11 x64.** Download Setup or the portable ZIP and matching checksums from the [official release](https://github.com/mrlevivel/TaskbarSelect/releases/tag/v1.0.0-beta.23).

The most useful feedback covers Quick setup, existing preferences after an upgrade and how well the new controls work on your screens. Windows updates can change taskbar behavior. Save your work and stop if windows or taskbars behave unexpectedly.

[Testing scope](../TESTING.md) · [What's new](../RELEASE_NOTES.md) · [User guide](USER_GUIDE.md)

## Download and Install

1. Download the beta 23 installer and checksum file from the official release page.
2. Compare the SHA-256 of **TaskbarSelect-1.0.0-beta.23-Setup.exe** with its matching line in **SHA256SUMS.txt** before running it.
3. Use Windows 11 x64. The included .NET Framework normally needs no extra installation. Run Setup for your Windows user without administrator access, then open **Taskbar Select** from Start. This unsigned build may trigger SmartScreen. A checksum verifies file integrity. It cannot establish the publisher's identity. If Windows blocks Setup, leave security protections enabled and check with the person providing the build.

Before running Setup or uninstall, turn **Administrator support** Off and approve Windows if requested; wait for confirmed Off. Cancelled or failed removal remains incomplete. Before a fresh-install trial or uninstall, use **Restore and exit**, confirm recovery succeeded and the app stopped, then privately back up `%LOCALAPPDATA%\TaskbarSelect\settings.json` and any **Taskbar Select.lnk** in `shell:startup`. Note the shortcut target and Windows Startup-app state. Uninstall removes saved choices and the owned Startup entry after successful recovery and confirmed approval absence. Stop and keep the app files if recovery fails. The [user guide](USER_GUIDE.md#installing-the-beta) explains backup and returning to those choices.

Upgrades are designed to preserve settings. For a portable trial, verify and extract **TaskbarSelect-1.0.0-beta.23-portable.zip** completely before running the EXE. It shares settings and Startup with the installed app. Opening another copy while one is active opens that existing copy. A new folder does not create clean defaults. Use an explicit test profile, a separate Windows user or a test PC for a clean first run without resetting your normal profile. Do not delete recovery files or change Startup simply to test installation.

For an isolated portable trial, follow the [separate-profile command](USER_GUIDE.md#isolated-portable-trial). The extracted package needs no maintainer launcher. Restore and stop that explicit profile before returning to the installed app.

## Short Check

Try the parts you use. Note your app version and whether you installed it or used the portable ZIP.

1. **Check the starting point.** With new settings, **Quick setup** opens. Use **Skip setup** to keep the original taskbars and leave movement and shortcuts off. On an upgrade, check that monitor nicknames, app exclusions, startup preferences and shortcut choices survived.
2. **Open Displays → Quick setup.** Confirm the map matches Windows. Use **Identify**. Choose a mode for one secondary monitor and go back a page to check that the draft stays. **Cancel** should leave saved choices alone.
3. **Try setup again.** Review the switches, then hover over the sample folder and its thumbnail. Right-click to focus it in place and left-click to move it. Move it back from the other side. Real windows should stay put during practice. **Finish** applies your choices.
4. **Move one window.** With click-to-move on, minimize a disposable folder window. Click its icon on another screen once. It should arrive there. **Undo** should return it. Check a same-screen click still behaves normally.
5. **Find one of two folders.** Open two differently named folders. On the main Windows taskbar, hover over one thumbnail and then the other. With the focus frame on, the outline should follow the correct window. Right-click to focus without moving, then left-click to move it. Repeat on Ghost Bar if enabled.
6. **Exclude a closed app.** Search for an installed app in **Apps** without launching it. Turn on its switch, open it and verify that taskbar clicks leave it on its screen and Ghost Bar omits it. Turn the exclusion back off. Check **Refresh** and reopen Settings.
7. **Test an optional shortcut.** With **Keyboard shortcuts** on, select one row and try key capture. Esc should stop listening. Check a conflict leaves the previous choice usable. Save an available combination, try it and restore your preferred keys. The master switch should keep your choices while it is off.
8. **Check the two colors.** In **Appearance**, compare Focused and Thumbnail hover. Open **+**, enter a custom color and cancel. Your original choice should stay. Apply a new color, try Settle and Corners, then reopen the window to check what was saved.
9. **Adjust Ghost Bar.** On a secondary monitor with Ghost Bar, use **Settings → Try it**, change the delay and narrow the width. Compare the sample with the bottom-center edge. Check that **Use defaults** returns to 480 × 6 pixels and 100 ms. Restore any personal values.
10. **Check recovery.** Pause moves, then pause all. The first keeps your taskbar choices visible. The second should restore managed taskbars. Resume and use **Restore and exit** when finished. If recovery is incomplete, keep the app files and follow [recovery steps](#if-something-goes-wrong).

## Optional desktop checks

- **Optional startup** Inspect **Start with Windows** and, if relevant, Windows **Startup apps**. Report a Windows-disabled entry. To try **Start minimized to tray**, turn it On, choose **Restore and exit** from the tray menu, and launch Taskbar Select again. Settings should stay closed on that launch and open when you launch again while the app is running. Return the switch to your preferred setting. Report natural sign-in behavior when you next encounter it.
- **Optional search and close** Use a disposable app with no unsaved work. Open search from Ghost Bar or Ctrl+Shift+Space. Check typing focus, the destination after a desktop click, and how search closes when you press the shortcut again or click outside. Choose an app result and note any manual placement message. Ctrl+Shift+W should request a normal close and allow save prompts.
- **Optional focus and layout** Check the binding status under Shortcuts, then try directional focus and the layout picker on disposable windows. Escape/repeated shortcut should cancel; an applied layout should respect usable space and minimum size and be recoverable with Undo when safe.
- **Optional administrator support** Only if you want to test administrator windows, enable support in Settings and approve Windows' prompt yourself. Use your usual account and an eligible disposable window. Keep your security settings unchanged. On remembers approval for this exact build through app or PC restart. Off stops the helper and removes saved approval, which may require another Windows prompt. If you cancel removal, the status should remain incomplete. The native launcher cache is separate from preferences at `%LOCALAPPDATA%\Temp\TaskbarSelect.Launchers`. The approved managed helper remains in protected Windows Common Application Data. Record whether enable, movement and Undo actually succeeded, then disable support if it is not wanted.

## Display identity

**Monitor names.** Note the display labels and any saved nicknames. In Windows **Settings > System > Display**, disconnect one secondary display if Windows offers that option. Verify the remaining displays retain their labels and nicknames. Restore the original display mode and confirm the returning display's label and nickname.

## Search and window placement

**App search placement.** Focus a window on the destination display, press Ctrl+Shift+Space, search for a direct desktop app such as Telegram and select it. Check both an already running window on another display and a fully closed app started by search. Each should arrive on the search display. If several windows match or placement is unavailable, retain the message instead of repeatedly launching the app.

**Connected-display shortcuts.** Save a movement shortcut for a secondary display and check that its row disappears on disconnect. Reconnect it and verify the binding when the same Windows display number returns.

**Relative size and Undo.** Move a narrow floating or snapped window through a smaller display and back without manually changing its layout. On return, check the starting size and position. Then move a maximized window and Undo the move. Confirm the previous monitor and maximized state, then restore the window to check its saved floating size and position.

## Other Optional Checks

**Experimental snapping:** it must be Off after each launch. Only if wanted, turn **Shortcuts → Experimental snapping** On and try Windows+Left/Right on a disposable, resizable app window. Compare a display whose taskbar is hidden with one whose taskbar is visible, then try repeated presses across monitors and Undo. Pause moves should suspend this mode. Turning it Off leaves positions in place and restores normal Windows handling; restarting the app must leave it Off. Native Snap Assist, groups, suggestions and quarter layouts may differ. Keep administrator support Off unless you independently want the separate approved-helper check.

**Chrome new window:** normal click and Enter still open or bring the verified app window. For a supported standard Google Chrome desktop-app shortcut, right-click the result or use Apps/Shift+F10 and choose **Open new window** only if you want another Chrome window. Existing Chrome windows must not move as a fallback. Record whether the newly opened window was placed on the search display or required manual placement. Profile-specific, web-app, packaged and other-app entries are outside this capability. Query-field right-click should retain its text-edit menu; result keyboard options should not show a second Edit menu.

Report the exact version and observed result. Stop if an action's outcome is uncertain.

## Guided Update Check

Open **Settings > Check for updates**. It should remain responsive while checking and show plain-text release notes or a clear unavailable/up-to-date result. A private repository is unavailable to the anonymous updater even when a signed-in browser can view it, and draft releases are not offered as updates. During a private trial, use the reviewed Setup provided by the maintainer. Do not provide credentials or a GitHub token; the app has no token-based fallback. Closing the update window should cancel pending work without changing preferences or permission settings.

Only when a maintainer supplies a reviewed newer public release and explicitly arranges an upgrade trial: check **Download update**, cancellation and retry, then **Install update** with its separate confirmation. Use the installed production app opened normally; portable, isolated and elevated copies must not start installation. If Administrator support is On or approval is saved, switch **Administrator support** to **Off** in the update window and approve Windows if asked. Check that cancellation leaves the switch On and the download available for retry. Confirm the switch shows Off and installation becomes available after approval. After the upgrade, compare saved appearance, monitor, shortcut and Startup choices. A changed build needs fresh administrator approval. Do not uninstall or replace your regular app simply to complete this guide.

Packages remain unsigned and Windows may warn. See the [testing scope](../TESTING.md) for exact-candidate results.

## If Something Goes Wrong

Use **Pause all** first. If the app cannot be used or was forcibly stopped, run this from the folder containing the executable:

```powershell
.\TaskbarSelect.exe --restore
```

This stops the running instance and attempts restoration without uninstalling. Check errors and the exit status; it is not a guaranteed repair. Recovery avoids overwriting later geometry changes made by another app, and exact saved work areas can be unavailable if the recovery journal is malformed or unreadable. Do not delete or edit recovery files, force a crash, or uninstall just to test recovery. Stop and report an unresolved problem.

## Report Safely

Use the repository's bug report form. Include the app version, Windows build, installer or portable use, display count/resolution/scaling, expected versus actual behavior, and short reproduction steps. For movement, note the sizing mode, direct click versus thumbnail, and pause state; for startup or recovery, report what you actually observed. Unsupported configurations are useful context, not proof of compatibility.

**Copy diagnostics** in Settings is optional. It omits raw monitor identities, nicknames, app names, and exclusion paths, but display models and layout can still identify your setup. Review and redact all text and screenshots. Do not post raw settings, full `--inspect` output, window titles, private paths, serial numbers, or unique device IDs. Follow [SECURITY.md](../SECURITY.md) for security-sensitive reports.

The app has no telemetry, analytics, background update checks or automatic installation. Deliberately opening **Check for updates** contacts GitHub anonymously over HTTPS; **Download update** contacts GitHub's release-asset service too. No settings, diagnostics, monitor information or window titles are uploaded, and no account tokens are used. GitHub sees ordinary connection metadata such as your IP address. Reports are shared only when you choose to submit them; opening a GitHub link uses your browser. Settings and the recovery journal remain local under `%LOCALAPPDATA%\TaskbarSelect`.
