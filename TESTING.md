# Testing Taskbar Select

## Beta 23

The setup checks cover fresh and existing profiles, drafts, skipping setup, monitor identity and a layout change before Finish. Display tests separate the saved choice from whether Explorer is ready. Shortcut tests cover the master switch, modifier selection, keyboard capture, disabled bindings and conflicts. The Apps checks cover closed and running apps, stale search results and saved rules.

Appearance checks exercise preset and custom colors, canceling a preview, focus and hover colors, reduced animation, lighting and repeated repaints. Ghost Bar checks cover sensitivity bounds and its preview. Movement and thumbnail checks include competing input, ambiguous titles, minimized windows, relative sizing, Undo and recovery.

For a release, compare the installed build with the published beta 22 baseline, including the companion DLL. Use existing profiles with renamed monitors, custom keys, disabled shortcuts and exclusions, and verify a fresh profile separately. Run the installer and administrator checks in their intended disposable environments. A profile migration test alone cannot verify a real update or Windows consent prompts.

## Beta 22

The thumbnail tests cover first hover, duplicate titles alongside a unique title, and right-click handling when Explorer exposes or omits the activation action. Minimized-window tests cover delayed restores, other input during the wait, and moving the selected window only once. Ghost Bar tests cover turning the focus frame off while a preview is open. The package checks compare all nine portable files with their build inputs.

The reader checks also cover pausing and resuming thumbnail lookup. Restore checks distinguish a confirmed move from a partial placement change that can be undone. Token checks cover the standard permissions required to start the Windows thumbnail reader.

## Beta 21 release qualification

- Passed 40,225 application checks and 236 dedicated updater checks. The Ghost Bar focus cases passed. One native shortcut rebind check was skipped because the key combination was already in use.
- Exercised the update window's Administrator support switch with Windows approval. Canceling kept the verified download available and installation blocked. Approving the change enabled installation.
- Upgraded a running beta 20 installation through the updater with a controlled test feed. Verified the new executable, saved settings, and Start with Windows choice. The release packages include refreshed documentation and the same tested application executable and installer logic.

## Beta 20 release qualification

The Build workflow compiles the application and native broker with warnings as errors, executes the applicable integrated suite, verifies production-profile and lifecycle contracts, and compares the exact eight portable entries to their build inputs.

The installer gate uses a disposable Windows account at genuine Medium integrity. It installs the hash-pinned public beta 19 baseline, checks a running upgrade with synthetic saved preferences and Startup, verifies the exact target executable and registration, exercises recovery and refusal cases, and cleans up its owned installation. The separate administrator boundary exercises the actual protected launch and fixed authorized operations. Interactive UAC, remembered-approval install and uninstall, and reboot are separate physical checks.

The baseline uses the exact Setup and checksum files from the [published beta 19 release](https://github.com/mrlevivel/TaskbarSelect/releases/tag/v1.0.0-beta.19), verified against pinned SHA-256 hashes. This installer fixture is separate from the app's update feed.

Tray-launch tests cover the default Off value for fresh and older settings, saved switch values, and the Settings control. The Windows launch checks exercise manual starts with the switch Off and On, reopening Settings from a second launch, and the quiet sign-in launch path with both switch values.

Monitor identity tests cover mismatched legacy records, disabled and reconnected monitors, duplicate and incomplete paths, saved nicknames and taskbar preferences, and connected-display shortcuts. The beta 19 lookup fix was also checked on a four-monitor Windows 11 desktop. During a display disconnect, each remaining screen retained its original name and settings key. All four matched after reconnecting.

## Updater coverage

Focused tests cover numeric version ordering, exact official feed and asset URLs, repository-specific GitHub CDN redirects, rejection of the legacy repository and asset namespace, hostile URLs, bounded responses, digest/checksum disagreement, staging identity, tampering, cancellation and install eligibility.

A complete controlled updater trial must exercise the Settings button, checking, download progress, No then Yes confirmation, ordinary Setup and normal reopens with preserved synthetic preferences. Record any source-built test predecessor and controlled transport separately from signed-out checks of the published GitHub feed and downloads.

## Running tests

On Windows 11 x64:

```powershell
.\Build.ps1
.\Package.ps1 -SkipInstaller
```

The package command runs the ordinary suite and packaging guards. Individual pure suites include `--self-test-search-placement`, `--self-test-updates`, `--self-test-monitor-shortcuts`, `--self-test-owned-snap` and `--self-test-relative-move`. Check each command's source before running a native or lifecycle integration fixture.

Ordinary self-tests do not change Explorer taskbars. Dedicated startup, lifecycle, recovery, desktop-input and administrator tests can change state and belong in an owned disposable environment or an explicitly arranged local trial.

## Voluntary physical checks

Use the [beta tester guide](https://github.com/mrlevivel/TaskbarSelect/blob/main/docs/BETA_TEST_GUIDE.md) for taskbar visibility, ordinary and grouped taskbar moves, Ghost Bar, search, shortcuts, minimize and Undo, pin cues, appearance and optional administrator support.

Most physical experience is on one four-monitor Windows 11 PC. Different Windows builds, physical scaling combinations, stacked/disconnected displays, prolonged lock/wake, other protected apps and different-account UAC still need broader testing. Synthetic geometry passes describe their fixtures rather than every hardware arrangement.

See the [official releases](https://github.com/mrlevivel/TaskbarSelect/releases) for the distributed packages' exact hashes, executed checks, skips and limits.
