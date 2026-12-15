# Changelog

## 1.0.0-beta.23

- Add a four-step Quick setup with a display map and a sample folder for practicing hover, focus and movement. Reopen it from Displays.
- Show each secondary monitor's saved taskbar mode and current status. Offer a retry if Windows cannot confirm restoration on exit.
- Search installed apps to exclude them without opening them. Refresh the list of running apps without losing saved exclusions.
- Group keyboard shortcuts by action and support direct key entry. New profiles start with shortcuts disabled. Existing profiles retain their bindings.
- Preview the focus and hover colors, enter a custom accent, and choose Settle or Corners lighting. Add a Ghost Bar sensitivity preview.
- Share title lookups across a group of taskbar thumbnails and reduce repeated work during idle and focus updates.

## 1.0.0-beta.22

- Hover over a window thumbnail on Ghost Bar or the Windows taskbar to preview the window on its own monitor. Right-click to focus it there. With the focus frame enabled, its preview color changes to the configured focus color as the window takes focus.
- Improve first-click selection in grouped taskbar thumbnails and show the focus animation once the moved window lands.
- Smooth out resizing when a window moves between displays with different sizes or scaling and **Keep relative size and position** is enabled.

## 1.0.0-beta.21

- Add an **Administrator support** switch to the update window. If Windows doesn't confirm that support was turned off, keep the verified download available and offer a retry.

## 1.0.0-beta.20

- Add **Start minimized to tray** for manual launches. It defaults to Off. Launch Taskbar Select again while it is running to open Settings.

## 1.0.0-beta.19

- Fix duplicate monitor names after disabling a display in Windows Settings by matching each screen to its active monitor interface.
- Keep saved nicknames, taskbar visibility, and Ghost Bar choices associated with verified monitor identities. When a match is ambiguous, show a generic monitor label and defer those preferences until the match can be verified.

## 1.0.0-beta.18

- Fix app search leaving Telegram and similar desktop apps on their previous monitor instead of the display where search was opened.
- Recognize verified direct shortcuts when a window has no explicit app identity, for both existing windows and newly launched apps.
- Preserve exact executable, window lifetime, exclusions and cancellation checks; profile arguments, conflicting identities and ambiguous windows remain restricted.
- Carry forward beta 17's features, updater address and saved-settings format.
- Clarify public downloads and anonymous update checks in the user, tester and bundled guides, including how private trials and draft releases differ.
- Group application source, tests, native helper, build tools and installer definitions into folders while retaining the root build commands.

## 1.0.0-beta.17

- Prepare the reviewed Taskbar Select source for its public beta repository.
- Move the updater and repository links to the new official home while retaining exact repository and download checks.
- Retain per-connected-display shortcut rows, saved bindings through disconnect/reconnect, relative sizing through smaller displays and maximized-move Undo.
- Retain taskbar-click moves, Ghost Bar, app search, Chrome's new-window action, directional focus, layout picker, minimize, shared Undo, always on top and its corner cue.
- Retain optional remembered administrator support, explicit maintenance cleanup, per-user installation, local settings and user-requested updates.
- Update documentation, licensing/provenance links and synthetic control images.

The public repository begins with a reviewed source snapshot. Its release page records exact candidate verification. This changelog describes available behavior and does not claim that every supported Windows or display configuration has been tested.
