# DCCW++

![DCCW++ app icon](design/branding/logo-preview.png)

DCCW++ is a native WinUI 3 display color calibration app for Windows 11. It aims to be a standalone alternative to Windows Display Color Calibration (`dccw.exe`) for SDR displays, with clearer controls, per-display presets, and a command line for automation. Microsoft Store is the planned distribution channel.

## Development status

**0.2 is the current development milestone.** The SDR wizard, timed preview and recovery, ICC save and undo, preset exchange, sign-in restoration, and Agent CLI are implemented. The app opens on a single home page and drills down into each tool instead of using a side navigation bar, and a display analysis page reports the colorimetry a display declares. The interface is a neutral instrument surface: fixed dark greys, hairline structure, colour reserved for data, and one set of non-linear motion curves. The Microsoft Store release is pending.

- Open the app on a single home page and drill into each tool. A breadcrumb in the title bar returns to the previous level, and keyboard focus stays on the page you opened. The home page lists every connected display with a miniature CIE diagram; selecting one opens that display's analysis.
- Read the colorimetry a display declares: EDID and ICC primaries, white point, correlated color temperature, and coverage against sRGB, Adobe RGB, DCI-P3, NTSC, and Rec. 2020. The CIE 1931 diagram plots the display gamut against those standards and reads out coordinates under the pointer. Every coordinate is a declared value from the EDID or the ICC profile, not a measurement of the panel.
- Select a display and step through gamma, brightness, contrast, grayscale color balance, and before/after comparison. When the wizard is idle, it refreshes the display list after a Windows display notification or when you return to it. It keeps a verifiable selection or prompts you to choose again. Step navigation and calibration actions stay visible as the reference content scrolls. Inspect near-black and near-white patches, compare the curves in full screen, or skip hardware controls. The app can open Windows ClearType tuning after calibration.
- Use **Identify display** to briefly show the selected monitor’s name and the display ID reported by the CLI. The marker leaves keyboard focus where it was. Identification is available for independent display paths while the wizard has no active preview.
- Adjust gamma and RGB balance while the reference pattern fills the selected display. The sliders and number fields share their values with the wizard. Before starting calibration, these values are a draft. During a preview, full-screen edits use the same timed calibration session.
- Record the monitor’s original brightness and contrast in the wizard or the full-screen pattern. Expand **Original monitor settings** to copy the values or use them to restore the monitor’s own controls. Notes stay with the selected display path in that wizard window and are discarded when the window closes.
- Preview an SDR curve with a bounded timer and an independent recovery process. The preview checks that the selected display has its own Windows color profile device. Confirm to generate and verify an ICC with the new curve and associate it with the selected display. The ICC description includes the preset name. The save message shows the preset name and ICC filename and links to Windows display settings. Driver readback can verify the logical curve. Optical results require separate validation.
- Use **Check saved calibration** on the first wizard step to see whether Windows still reports the saved ICC selection, file, and logical curve for the selected display. The check also shows when it ran. Agents can run the same check by display ID.
- Undo a saved calibration on the selected display. A timed preview shows the previous curve before you confirm the change to the previous Windows profile and its scope. Undo can follow a changed active path when Windows reports the same unique display and profile device.
- Find and recover interrupted curve or ICC previews from the wizard or the CLI. Recovery can follow a reassigned display path when the journal identifies the same unique display and Windows profile device. If confirmation completed before the worker exited, recovery can finish the saved preset and automatic restore records after checking the current display and the recorded binding.
- Create, rename, and delete local presets. Import versioned JSON, reuse a previously imported preset, or make a separate copy. Import places presets in the library for review. Display bindings stay local and protect referenced presets from deletion.
- Inspect displays and profiles, manage presets, and run calibration transactions from `dccwpp.exe`. The CLI provides stable JSON fields, exit codes, and request IDs for retrying a preview safely. It shares calibration logic with the GUI.
- Use the app in English, Simplified Chinese, or Traditional Chinese. Open a local PNG, JPEG, or TIFF full screen on the selected display. During the **Compare & save** step, open the photo from **References** to switch between the original and adjusted curves on the same image. The preview keeps its deadline. You can cancel from the photo window or the References page.

The SDR curve backend requires an independent display in SDR and checks for MHC2 hardware calibration before previewing. ICC association previews also check the current and candidate profiles for MHC2. The wizard links to Windows display settings for Advanced Color and MHC2, and to Microsoft's HDR calibration tool for active HDR displays. In the installed MSIX, enable the Windows sign-in task and opt in for each calibrated display in Settings. The background monitor checks saved bindings at sign-in, on resume, and when the display layout, color mode, or path availability changes. It retries briefly when Windows cannot yet read the selected ICC or logical curve. If a preview is active, the monitor retries at 15-second intervals within a bounded wait.

Settings shows when the last automatic restore check ran, what triggered it, and why the selected display was skipped or still needs recovery. If Windows cannot read the sign-in task state, the monitor waits for Windows to confirm permission before processing the queued event. Refresh restore results to read the latest report.

Display calibration and ICC preview require a local Windows session. In Remote Desktop, DCCW++ keeps reference patterns and presets available and reports `remote_session_blocked` for display previews. Windows Display Color Calibration also requires a local session.

The home page, the single-page shell, the display analysis page, presets, references, settings, and the calibration wizard were reviewed with local screenshots at 200% scaling on the development build, and the x64 development package passed the standard-user Windows Sandbox install, alias, and startup checks. They are newer than the verified checkpoint below, and no instrument measurement was used for any reported coordinate.

### Verified development checkpoint

Build `0170bbd` produced the x64 and ARM64 development MSIX packages at version `0.2.0.0`. Local validation passed 494 unit and simulated-backend tests and 176 CLI process checks. GitHub Actions archives the packages, corresponding source, runtime reports, and x64 certification preflight. [Build and artifacts](https://github.com/Water-Run/DCCWpp/actions/runs/46836120174)

| Validation environment | Verified behavior |
| --- | --- |
| Hosted Windows Server 2025 x64 and Windows 11 ARM64, elevated accounts | Both signed development packages installed and uninstalled successfully. Each passed 173 installed-CLI checks. The alias opened native WinUI with the requested display and preset. Sign-in startup began disabled, and opening the draft created zero calibration sessions. |
| Hosted Windows Server 2025 x64 and Windows 11 ARM64, disposable standard users | Each user installed and removed a signed development package, used the CLI alias, and opened native WinUI with a selected display and preset. The upgrade from 0.1.0.0 to 0.2.0.0 preserved the preset and saved display observation. Startup remained disabled and the checks created zero calibration sessions. |
| Earlier x64 Windows Sandbox development builds, standard-user accounts | Verified MSIX installation, uninstallation, CLI alias use, in-place upgrade with preset retention, and interactive WinUI cold launch. Separate interactive checks covered the wizard at 200% scaling, preset import, and opt-in sign-in startup. |
| Windows 11 x64 desktop, non-elevated process in an administrator account | A registered development layout passed CLI-to-WinUI handoff on a secondary display. Read-only checks on the three connected SDR paths reported matching display state before and after the checks. |

The release still requires a physical SDR acceptance pass covering preview, save, cancellation, undo, and sign-in or reconnect restoration. Other open items include comparison with the original DCCW workflow, signed-MSIX CLI handoff from a standard user signed in at a local Windows 11 console, and DCCW++'s own Partner Center identity, Store-signed testing, and certification. [Acceptance criteria](docs/ROADMAP.md) · [Store runbook](docs/STORE.md) · [Test history](docs/STATUS.md)

## Build from source

Use Windows 11, PowerShell 7, the .NET SDK selected by [global.json](global.json), and Visual Studio with Windows application development tools and Windows SDK 26100. The application pins Windows App SDK `1.8.260317003`.

```powershell
./scripts/Build.ps1 -Test
./scripts/Build.ps1 -Configuration Release -Package
```

The first command builds the unpackaged app and CLI and runs core and simulated worker tests. The second produces an unsigned development MSIX under `artifacts/packages/`. It uses a development identity. See the [Microsoft Store runbook](docs/STORE.md) for the packaging and submission steps.

## Command line

The MSIX registers `dccwpp.exe` for the Windows user who installed it. If Windows cannot find the command, check that DCCW++ is enabled under **App execution aliases** in Windows Settings. An agent whose `PATH` omits WindowsApps can invoke the enabled alias at `%LOCALAPPDATA%\Microsoft\WindowsApps\dccwpp.exe`. See [Windows alias troubleshooting](docs/CLI.md#windows-执行别名).

For local development, run the built CLI directly or use `dotnet run --project src/DccwPlus.Cli --` followed by the arguments.

```powershell
dccwpp.exe capabilities --json
dccwpp.exe displays list --json
dccwpp.exe wizard open --display $displayId --preset $presetId --dry-run --json
dccwpp.exe wizard open --display $displayId --preset $presetId --json
dccwpp.exe presets validate examples/neutral.dccw.json --json
dccwpp.exe calibration diagnose --display $displayId --json
dccwpp.exe calibration capture --json
dccwpp.exe calibration inspect --display $displayId --json
dccwpp.exe calibration verify $calibrationId --json
dccwpp.exe calibration preview --display $displayId --gamma 2.3 --red-gain 0.97 --dry-run --json
dccwpp.exe apply $presetId --display $displayId --dry-run --json
dccwpp.exe bindings restore --dry-run --json
dccwpp.exe startup status --json
dccwpp.exe startup last-restore --json
dccwpp.exe recovery status --json
```

The capability report lists command effects, dry-run support, and request ID support. For a preset dry run, set `$presetId` to a saved preset ID and `$displayId` to an ID from `displays list`. The dry run checks for interrupted previews, reads the current curve and ICC association, and builds a candidate ICC in memory. Calling `apply` without `--dry-run` repeats those checks and starts a timed SDR preview if they pass. Use `calibration status`, `calibration confirm`, or `calibration revert` with its session ID.

`wizard open` hands the calibration to a person. Use the installed alias or the copy of the CLI in the unpackaged WinUI build's `Cli` directory. It opens a new wizard on the requested display and loads the optional preset as an editable draft from the default data directory. The command waits for WinUI to acknowledge the handoff. The user starts any display preview separately in the wizard.

For direct numeric control, use `calibration preview` with a display ID and Gamma or RGB gain values. Start with `--dry-run` and check `data.canPreview`. Once the user is ready to review, run the preview with a request UUID and use its `sessionId` with `calibration update` to tune individual values or switch between `--original` and `--adjusted`. The 10–60 second deadline is fixed for a CLI preview. Ask the user to inspect the display before confirming. The preset can enter the library as part of the confirmed save.

Confirming a calibration or an undo keeps the current preview deadline. DCCW++ checks it before each Windows write and just before publishing the confirmed result. At publication it rechecks the ICC file, Windows selection and scope, and the logical curve. A failed check sends the session through the same recovery path as an expired preview. Use `calibration status` to check the result, including any pending recovery.

Standalone ICC association previews require a unique Windows color profile device. They recheck the selected display, scope, active ICC, file fingerprint, and deadline just before publishing the ready or confirmed state. Use `profiles status` to read the resulting association or recovery state.

Use `calibration observe <session-id> --json` or `profiles observe <session-id> --json` to check whether the preview worker is still handling an unfinished session. Add `--wait-seconds 15` to wait up to 15 seconds for a final outcome. Read `data.outcome` alongside `data.session.status`. The observation leaves the display and the original preview deadline untouched.

If `confirm` or `revert` returns exit code 4 with `error.code` set to `recovery_required`, the preview worker has stopped while the session still needs recovery. Run `recover` with the same command group (`calibration` or `profiles`) and session ID to attempt restoration, then check the returned state.

A late `calibration update`, an ICC confirmation or revert that did not reach the requested state, and an ICC recovery that remains pending return exit code 4. Read `error.code` for the reason and use the corresponding `status` command for the full session.

`calibration confirm` uses the recorded display outcome if the worker encounters a later error writing local records. If a confirmed session reports `bindingStatus: pending`, query it with `calibration status <session-id> --json` and try `calibration recover <session-id> --json` to finish the local records. Use `recovery status --json` to find outstanding work across sessions.

In the installed MSIX, `startup enable --json` and `startup disable --json` control the current user's DCCW++ sign-in task. Use `startup status --json` to read the Windows state and `bindings list --json` to inspect the separate per-display restore preferences. If the user turned DCCW++ off in Windows Startup apps, `startup enable` returns exit code 4 and `startup_disabled_by_user`. DCCW++ Settings links to the Windows page where the user can re-enable it.

If Windows disables the task by policy, `startup status` returns `DisabledByPolicy` and `startup enable` returns exit code 4 and `startup_managed_by_policy`. In that state, `startup disable` returns the current effective state and leaves the prior user preference in place.

Generate a UUID before starting a preview with `calibration preview`, `apply`, `calibration undo`, or `profiles preview` and pass it as `--request-id`. If the response is lost, use that UUID to check the session or retry the same command and arguments. Check the exit code and JSON `ok` field, then read the outcome fields in `data`. The [CLI reference](docs/CLI.md) covers command effects, transaction states, and exit codes.

Save `calibration capture --json` output before and after a test. Use `dccwpp.exe calibration compare before.json after.json --json` to compare the configuration device, effective ICC, separate current-user and system-wide defaults, logical curve, display topology, and Windows calibration loader setting offline. For a whole-desktop match, check both `status: matched` and `fullDesktopCoverage: true`. Captures record whether the session is remote, and comparisons across known local and remote sessions report `inconclusive`. [Manual SDR acceptance steps](docs/ROADMAP.md#m1--03--sdr-实机闭环)

`calibration verify` takes the session ID of a previously confirmed calibration and reads its current state. It checks the selected ICC association, the saved ICC fingerprint, and the logical curve. It can locate a uniquely identifiable display after its active path changes and checks any recorded Windows profile device before comparing the calibration. If an unfinished preview may have changed the display, verification reports `inconclusive` with `recovery_required`. Use `recovery status` to find the interrupted session, then verify after resolving it.

`calibration inspect --display` finds a confirmed save for the selected display. It prefers a save that matches the active ICC name and otherwise compares Windows with the latest save for the same display and profile device. Read `data.reasonCode` and, when a comparison is available, `data.verification.status`. `no_saved_calibration` means the display has no confirmed DCCW++ save to compare.

## Project layout

| Project | Responsibility |
| --- | --- |
| `DccwPlus.Core` | Calibration transactions, presets, storage, and localization |
| `DccwPlus.Windows` | Display discovery, ICC and gamma backends, recovery hosts, and startup integration |
| `DccwPlus.App` | WinUI 3 home page, display analysis, calibration wizard, settings, and MSIX manifest |
| `DccwPlus.Cli` | Command-line entry point for users, scripts, and agents |
| `DccwPlus.Core.Tests` | Tests for data validation, calibration state, and recovery |
| `DccwPlus.Windows.Tests` | Preview-worker and command coordination tests with a simulated display backend |

- [Roadmap and acceptance criteria](docs/ROADMAP.md)
- [Development status and handoff](docs/STATUS.md)
- [Reference photography requirements](docs/PHOTOGRAPHY.md)
- [Privacy notice](docs/PRIVACY.md)

## License and references

DCCW++ is licensed under [GPL-3.0-only](LICENSE). MSIX packages include third-party notices, and [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) records the CIE 1931 colour-matching data and its CC BY-SA 4.0 license. The [Store runbook](docs/STORE.md) describes how to build both architectures from an archived source snapshot and record checksums for development MSIX files or Store uploads. Bundled photographs will have separate attribution and license records.

The UI follows [WinUI Gallery](https://github.com/microsoft/WinUI-Gallery) conventions. [RunOnce](https://github.com/Water-Run/RunOnce) is the reference for Microsoft Store packaging, and Clash# is a reference for language selection and fallback. DCCW++ uses its own implementation and runs independently of these apps and `dccw.exe`.
