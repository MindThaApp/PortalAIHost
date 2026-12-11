# Keyboard Arrow Wrap-Around Navigation (`ListWrapNavigation`)

Status: implemented (`Portal.AiHost.Core.Ui.ListWrapPolicy` + `PortalAIHost.App.Controls.ListWrapNavigation`).

## Rule Summary

All navigable lists, card repeaters, and multi-column grids share the same keyboard arrow wrap-around behavior via `ctl:ListWrapNavigation.IsEnabled="True"`.

### 1. Fresh Key Press vs. Held Auto-Repeat
- **Fresh edge press (`KeyRoutedEventArgs.KeyStatus.WasKeyDown == false`)**:
  - Vertical list: `Up` on the first item (`index == 0`) wraps to the last item (`count - 1`); `Down` on the last item (`index == count - 1`) wraps to the first item (`0`).
  - Horizontal list: backward (`Left` in LTR, `Right` in RTL) on `0` wraps to `count - 1`; forward on `count - 1` wraps to `0`.
  - Grid / multi-column wrapped layout (`columnCount > 1`):
    - `Up` on row `0` wraps to `min(lastRow * columnCount + col, count - 1)` when `lastRow > 0`.
    - `Down` on `lastRow` wraps to `col` (row `0`) when `lastRow > 0`.
    - `Left` / `Right` wrap across row ends **only** at the very first item (`0`) and very last item (`count - 1`), never at intermediate row ends.
- **Held key / auto-repeat (`KeyRoutedEventArgs.KeyStatus.WasKeyDown == true`)**:
  - **ALWAYS stops at the edge** and **never wraps**, in **both** normal motion and Reduce Motion modes.
  - Normal motion: plays a ~120 ms elastic Composition translation spring `"bump"` in the edge direction.
  - Reduce Motion: plays a subtle edge tint/fade (`EdgeTint`) instead of the elastic bump.

### 2. Range Selection, Modifiers, Pointer & Wheel
- `Shift+Up` / `Shift+Down` (and `Shift+Left` / `Shift+Right` in grids/horizontal lists): **never wraps**; stops at the edge with the edge bump (or edge tint under Reduce Motion).
- `Ctrl+Home` / `Ctrl+End` and `Ctrl+Arrow`: untouched (`ListWrapPolicy` returns `None`).
- Scroll wheel and touch scrolling: untouched (never wraps).
- Inner arrow-consuming controls (`TextBox`, `ComboBox`, `Slider`, `NumberBox`, `TimePicker`, `DatePicker`, etc.) retain arrow key ownership.

### 3. Wrap Scroll & Landed Feedback
- **Normal motion**: smooth scroll into view (`BringIntoViewOptions.AnimationDesired = true`) + brief highlight pulse on the landed item (subtle accent tint fade and scale pulse).
- **Reduce Motion** (`!UISettings.AnimationsEnabled` or in-app `Appearance.Motion != FollowWindows`):
  - Quick non-animated scroll (`BringIntoViewOptions.AnimationDesired = false`).
  - Short fade highlight on the landed item (no scale/bounce motion).
  - Edge stop uses a subtle edge tint/fade (`EdgeTint`), never an elastic bump, and never wraps on held auto-repeat.

### 4. Edge Cases & Performance
- `0` items: no-op (`PassThrough`).
- `1` item: edge arrow stops with `EdgeBump` / `EdgeTint` and never self-wraps.
- Single-row multi-column grid (`lastRow == 0`): `Up` / `Down` stops with `EdgeBump` / `EdgeTint` (no self-wrap).
- `ListWrapPolicy.Evaluate` uses strictly `O(1)` integer arithmetic with zero allocations, scaling cleanly to `10,000+` items without UI stalls.

### 5. Wired Surfaces
- `src/PortalAIHost.App/Pages/ModelsPage.xaml`: `DownloadsQueueList` (`ListView`), `ModelCategoryChips` (`ItemsRepeater` with `UniformGridLayout`), `DownloadedModelsList`, catalogue group `Rows`, `PartialFiles`, `ProfileRows`, and `Remote.Rows` (`ItemsControl`).
- `src/PortalAIHost.App/Pages/DevicesPage.xaml`: `DevicesCardsList` (`ItemsControl`).
- `src/PortalAIHost.App/Pages/AppsPage.xaml`: `AppsPendingList` and `AppsClientsList` (`ItemsControl`).
