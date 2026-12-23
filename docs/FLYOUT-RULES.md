# PortalAIHost Flyout, Overlay & Teardown Rules

This document defines the shared `Portal.Shell.Flyouts` light-dismiss and ghost-free teardown contract for every tray flyout, popup, dialog, overlay, notification, and window in PortalAIHost.

## 1. Shared `Portal.Shell.Flyouts` Components

- **Core state & registry (`src/Portal.AiHost.Core/Shell/Flyouts/LightDismissFlyoutState.cs`):**
  - `LightDismissFlyoutState` — deterministic lifecycle state machine (`Hidden -> Showing -> Open -> Hiding -> Hidden` and terminal `Closed`), generation counter for rapid open/close safety, tray-click toggle grace (`DefaultTrayToggleGraceMs = 400`), companion settle window (`DefaultCompanionSettleMs = 300`), and system-event dismissal rules.
  - `FlyoutInstanceRegistry` — process-wide single-instance guard (`FlyoutInstanceRegistry.Shared`) that dismisses any active light-dismiss flyout before opening another, and supports fleet-wide `DismissAll(reason)`.
- **WinUI 3 / Win32 controller (`src/PortalAIHost.App/Shell/Flyouts/`):**
  - `LightDismissWindow` — base `Window` subclass exposing `LightDismissFlyoutController`, `HandleTrayClick()`, `HideFlyout()`, and `QuitFlyout()`.
  - `LightDismissFlyoutController` — handles `SetForegroundWindow` activation (`TryForceForeground` with `AttachThreadInput` fallback + `SetWindowPos(HWND_TOPMOST, ...)`), `WM_ACTIVATE` (`WA_INACTIVE`) + `Window.Activated(Deactivated)`, `Esc` handling (`WM_KEYDOWN` `VK_ESCAPE` + `Root.PreviewKeyDown`), owned-popup exclusion (`IsOwnedPopup` + `HasOpenLightDismissPopup`), `AppWindow.Closing` / `WM_CLOSE` cancel-to-hide guard, and `WindowLifecycleSubclass`.
  - `FlyoutWindowTeardown` — `ApplyCardChrome`, `PrepareShow`, `SafeHide`, `ClearBackdropAndShadow`, `HasOpenLightDismissPopup`, `DismissOpenLightDismissPopups`, `TryForceForeground`, `IsOwnedPopup`, `TrySetShownInSwitchers`, `SetBackdropSuspended`, and `RunSafe`.
  - `WindowLifecycleSubclass` — HWND subclass handling `WM_ACTIVATE`, `WM_KEYDOWN` (`VK_ESCAPE`), `WM_CLOSE`, `WM_WTSSESSION_CHANGE` (`WTS_SESSION_LOCK` / `WTS_SESSION_UNLOCK`), `WM_POWERBROADCAST` (`PBT_APMSUSPEND` / `PBT_APMRESUMESUSPEND` / `PBT_APMRESUMEAUTOMATIC`), `WM_DISPLAYCHANGE`, `WM_DPICHANGED`, and `TaskbarCreated`.

## 2. Inventory of Windows, Flyouts, Overlays, Dialogs & Popups in PortalAIHost

| Surface | Type | Activation / Dismiss Rule | Teardown & Lifecycle Guard |
|---|---|---|---|
| `TrayPopupWindow` (`LightDismissWindow`) | Left-click tray flyout (`--tray-popup=x,y` or `EventTrayPopup`) | Light-dismiss: `SetForegroundWindow` on open; closes immediately on outside click, taskbar click, external deactivation (`WM_ACTIVATE` / `Activated`), `Esc`, or second tray click (`HandleTrayClick()` 400 ms deactivation grace). Stays open on inside control clicks and child popups. | `LightDismissFlyoutController` + `FlyoutWindowTeardown.SafeHide` + `WindowLifecycleSubclass`: stops `_openBoard` storyboard and resets `Opacity`/`Slide.Y`, stops `TrayPopupViewModel` polling, closes open light-dismiss popups, suspends & clears `SystemBackdrop`, disables DWM non-client shadow (`DWMWA_NCRENDERING_POLICY = DWMNCRP_DISABLED`), cloaks (`DWMWA_CLOAK = 1`), calls `AppWindow.Hide()` + `ShowWindow(SW_HIDE)` + `SetWindowPos(SWP_HIDEWINDOW)`. Cancels `Closing` unless `QuitFlyout()` is called. |
| `MainWindow` | Primary app shell `Window` (`MicaBackdrop` / `DesktopAcrylicBackdrop` / Solid) | Primary window; stays open until closed by the user (`HideForWelcome()` hides while `WelcomeWindow` is open). | `WindowLifecycleSubclass` (`subclassId: 100`) dismisses open command palette & light-dismiss WinUI `Popup`s (`DismissOpenLightDismissPopups`, preserving modal `ContentDialog`s) on external deactivation; dismisses `FlyoutInstanceRegistry.Shared` and open popups on `SessionLock`/`Unlock`, `PowerSuspend`/`Resume`, `DisplayChanged`, `DpiChanged`, and `ExplorerRestarted`; `Navigate()` and `TogglePalette()` dismiss open popups first; `HideForWelcome()` uses `SafeHide`; `Closed` calls `ClearBackdropAndShadow` and guards `Apply()` when closed or suspended. |
| `WelcomeWindow` | First-run onboarding window | Closes on Finish, Skip, `Esc`, or close button. | `WindowLifecycleSubclass` (`subclassId: 102`) dismisses open light-dismiss popups (e.g. `LanguagePicker` dropdown) on external deactivation and system lifecycle events; `Closed` stops `_arriveBoard` storyboard and calls `FlyoutWindowTeardown.ClearBackdropAndShadow`. |
| `MainWindow` `PaletteScrim` / `PaletteCard` | In-window Command Palette overlay (`Ctrl+K` / `Ctrl+Shift+P`) | Closes on `Esc`, scrim click, item execution, navigation, or `MainWindow` external deactivation / system lifecycle events. | Collapsed cleanly via `Palette.Close()`; `MainWindow` `DismissMainTransientPopups` closes it alongside WinUI popups. |
| `MainWindow` `AppMenuButton` `MenuFlyout` | Title-bar WinUI `MenuFlyout` | WinUI built-in light-dismiss (`Esc`, outside click, item click). | Closed via `DismissOpenLightDismissPopups` on window deactivation, system lifecycle events, navigation, palette toggle, and close. |
| `DevicesPage` `DevicesRename` & `DevicesLimits` `Flyout`s (incl. `TimePicker`s) | In-page WinUI `Flyout`s | WinUI built-in light-dismiss (`Esc`, outside click). | Closed in `DevicesPage.OnNavigatedFrom` and `MainWindow` deactivation / system lifecycle events via `DismissOpenLightDismissPopups`. |
| `ModelsPage` `ModelMoreBtn` `MenuFlyout` | Per-model action `MenuFlyout` | WinUI built-in light-dismiss (`Esc`, outside click, item click). | Closed in `ModelsPage.OnNavigatedFrom` and `MainWindow` deactivation / system lifecycle events via `DismissOpenLightDismissPopups`. |
| `InfoTip` (`TeachingTip`) | Settings/info `(i)` light-dismiss `TeachingTip` | `IsLightDismissEnabled="True"`; closes on outside click, `Esc`, or second click. | Explicitly sets `Tip.IsOpen = false` on `Unloaded` and avoids refocusing `TipButton` when unloaded; also closed by `DismissOpenLightDismissPopups`. |
| `LanguagePicker`, `Settings`, `AppsPage`, `DevicesPage`, `TryItPage` `ComboBox`es | WinUI `ComboBox` dropdown `Popup`s | WinUI built-in light-dismiss (`Esc`, outside click, selection). | Closed on navigation (`SettingsPage.ShowTopic`/`ShowHome`, `OnNavigatedFrom`), window deactivation, and system lifecycle events via `DismissOpenLightDismissPopups`. |
| `SettingsPage` drill-in & `SettingsAnchors` highlight | In-page transition / border highlight `Storyboard`s | Non-blocking visual transitions. | `SettingsPage` stops `_drillInBoard` and resets `Opacity`/`X` before starting a new drill-in or returning home (`ShowHome()`). |
| `WinUiDialogService` (`ConfirmAsync`, `ShowInfoAsync`, `ShowApprovalAsync`, `Pairing`, `ToolToken`, `WorksWith`) | Modal WinUI `ContentDialog`s | Modal to `MainWindow` `XamlRoot` (`IsLightDismissEnabled == false`). | Preserved by `DismissOpenLightDismissPopups`; managed sequentially via `_one` `SemaphoreSlim`. |
| `TrayIcon` (`Portal.AiHost.Platform.Windows/Tray/TrayIcon.cs`) | Hidden message-loop window + `Shell_NotifyIconW` + Win32 `TrackPopupMenuEx` + `ShowBalloon` | Right-click menu calls `SetForegroundWindow(_hwnd)` before `TrackPopupMenuEx` and `DestroyMenu` in `finally`; balloons are OS-managed via `Shell_NotifyIconW` (`NiifRespectQuietTime`). | Hidden message HWND (`-32000,-32000`, never `WS_VISIBLE`); re-adds icon on `TaskbarCreated`; deletes icon and destroys window on `Dispose()`. |

## 3. Light-Dismiss Contract

1. **Reliable foreground activation on open:** Every `LightDismissWindow` calls `AppWindow.Show(true)`, `SetWindowPos(HWND_TOPMOST, ..., SWP_SHOWWINDOW)`, `Window.Activate()`, and `FlyoutWindowTeardown.TryForceForeground(hwnd)` (`SetForegroundWindow` with `AttachThreadInput` fallback) so `WM_ACTIVATE(WA_INACTIVE)` and `Window.Activated(Deactivated)` fire reliably when clicking another window or the taskbar.
2. **Stay open for valid internal interactions:**
   - Clicks inside interactive controls on `TrayPopupWindow` (`TrayUnloadBtn`, `TrayLoadBtn`, `TrayOpenBtn`, active-job pause/cancel buttons, `InfoBar` close button, etc.).
   - Owned WinUI popups (`FlyoutWindowTeardown.IsOwnedPopup` via `GW_OWNER` / `GA_ROOTOWNER` / `IsChild` and `FlyoutWindowTeardown.HasOpenLightDismissPopup`).
3. **Dismiss immediately on:**
   - Outside click / taskbar click / external window deactivation (`WM_ACTIVATE(WA_INACTIVE)` or `Window.Activated(Deactivated)`).
   - `Esc` key (`WM_KEYDOWN` `VK_ESCAPE` + `Root.PreviewKeyDown`, unless an inner `ComboBox` / light-dismiss popup consumes it first).
   - Second tray icon click (`HandleTrayClick()` toggles open -> hidden, and suppresses accidental immediate reopen within the 400 ms deactivation grace window).
   - Opening another light-dismiss flyout (`FlyoutInstanceRegistry.Shared.RegisterOpen`).

## 4. No-Ghost-Window Teardown Contract

When hiding any flyout or closing any window:

1. **Cancel animations and timers first:** Stop every `Storyboard`, `DispatcherQueueTimer`, and live host polling (`ViewModel.Hide()`); reset animated properties (`Opacity = 1`, `TranslateTransform` offsets) and close open child popups (`DismissOpenLightDismissPopups`).
2. **Clear composition backdrop while hidden or closing:** Call `FlyoutWindowTeardown.SetBackdropSuspended(window, true)` and set `window.SystemBackdrop = null` so `DesktopAcrylicBackdrop` / `MicaBackdrop` disconnects cleanly and background `ApplyAppearance` / `UISettings.ColorValuesChanged` callbacks never re-attach a backdrop to a hidden HWND.
3. **Clear DWM non-client shadow & cloak:** Set `DWMWA_NCRENDERING_POLICY = DWMNCRP_DISABLED` and `DWMWA_CLOAK = 1` before hiding/closing.
4. **Hide both WinUI and Win32 state:** Call `AppWindow.Hide()`, `ShowWindow(hwnd, SW_HIDE)`, and `SetWindowPos(..., SWP_HIDEWINDOW | SWP_NOACTIVATE | SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER)`.
5. **Eliminate `Hide` vs `Close` races:** `LightDismissWindow` cancels `Closing`/`WM_CLOSE` and runs `SafeHide` unless `QuitFlyout()` is called on shutdown; `TrySetShownInSwitchers` guards `AppWindow.IsShownInSwitchers` against `NotImplementedException` / `COMException` / `InvalidOperationException`.

## 5. Lifecycle Resilience Contract

All flyout windows and primary/onboarding windows subscribe via `WindowLifecycleSubclass` to:

- **Rapid open/close:** Generation tokens (`LightDismissFlyoutState.Generation`) abort stale transitions and make `Hide` / `Quit` idempotent.
- **Session lock / unlock:** `WTSRegisterSessionNotification` -> `WM_WTSSESSION_CHANGE` (`WTS_SESSION_LOCK`, `WTS_SESSION_UNLOCK`).
- **Sleep / resume:** `WM_POWERBROADCAST` (`PBT_APMSUSPEND`, `PBT_APMRESUMESUSPEND`, `PBT_APMRESUMEAUTOMATIC`).
- **Display / DPI changes:** `WM_DISPLAYCHANGE` and `WM_DPICHANGED` (suppressed during active `Relayout()` / `Show()` layout calls).
- **Explorer restart:** `RegisterWindowMessageW("TaskbarCreated")`.

## 6. Fleet Flyout Test Template

1. **Unit tests (`tests/Portal.AiHost.Core.Tests/Shell/LightDismissFlyoutStateTests.cs`):**
   - Outside click / deactivation dismisses after activation.
   - `Esc` dismisses (and `EscapeIntercept` preserves open when intercepting).
   - Inside clicks / owned popups / companion interactions stay open.
   - Second tray click hides when open and suppresses accidental immediate reopen within `DefaultTrayToggleGraceMs` (400 ms), while allowing reopen after `Esc`, `SecondTrayClick`, `ProgrammaticHide`, or after the grace window expires.
   - `FlyoutInstanceRegistry` enforces a single active flyout at a time.
   - Rapid open/close, `Close` idempotency, and all system lifecycle events (`SessionLock`, `SessionUnlock`, `PowerSuspend`, `PowerResume`, `DisplayChanged`, `DpiChanged` with layout suppression, `ExplorerRestarted`) dismiss cleanly.
2. **Automated UIA / Win32 top-level window audit test (`tests/PortalAIHost.Flyout.Tests/FlyoutAuditTests.cs`, run only in the test account outside the console session, and serialized with `Global\PortalMarathonUiSmokeLock`):**
   - Launch `PortalAIHost.App.exe` from an isolated temp copy against an isolated temp `--state-dir=` with `--fake=loaded --tray-popup=400,400`.
   - Wait for the `TrayPopupWindow` HWND via Win32 `EnumWindows` + UIA.
   - Verify clicking/invoking an inside button (`TrayUnloadBtn` -> transitions to `TrayLoadBtn`) keeps the flyout open.
   - Verify activating another window (or delivering `WM_ACTIVATE(WA_INACTIVE)` when the workstation is locked) dismisses the flyout cleanly.
   - Verify `Esc`, `WTS_SESSION_LOCK`, and second-tray-click (`--tray-popup=400,400` redirect) dismiss cleanly.
   - Verify `MainWindow` open and `WM_CLOSE` teardown leaves zero visible top-level windows.
   - Assert via Win32 `EnumWindows` and UIA top-level inspection that **zero** visible top-level HWNDs remain for the app process and **zero** leftover processes remain (`LEFTOVER_PROCS=0`).
