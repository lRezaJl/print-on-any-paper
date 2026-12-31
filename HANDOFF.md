# Handoff — Collage Mode Polish & Bugfixes (`PrintOnAnyPaper`)

> **Purpose:** Ready-to-execute handoff document to continue work in a new chat session without losing context.  
> **Workspace:** `d:\Projects\print-on-any-paper` (.NET 6 / WPF, Windows)  
> **Last Verified State:** `dotnet build` **0 warnings / 0 errors**, `dotnet test` **34 passed / 0 failed**, `trail build` **fresh (`835 nodes, 820 edges, 39 cards`)**.

---

## 1. Current Architecture (Already Completed)

Collage mode has been fully decoupled from Individual (Single) mode's `PaperSize` preset and `ItemLayoutSettings`:

- **Shared between both modes** (edited in Single mode):
  - `PrintPageItem.Edits` (Crop, Rotation, Flip, Brightness, Contrast, ColorMode)
  - `PrintPageItem.Copies`
- **Individual (Single) mode only:**
  - `PrintPageItem.PaperSize`, `PrintPageItem.UserMargin`, `PrintPageItem.Layout` (`ItemLayoutSettings`)
- **Collage mode only:**
  - `PrintPageItem.CollageLayout` (`CollageItemLayout`: `ScalePercent` `5..100%`, default `50%`, relative to `AspectFit(printableRect, item.GetEffectiveAspectRatio())`)
  - `CollageSettings.ManualOffsets` (`Dictionary<string, CollageTileOffset>`, keyed by `"{Item.Id}#{CopyIndex}"`)

### Working Tree Note (Do Not Revert Pre-existing Edits)
All changes are currently uncommitted. These 5 files had pre-existing modifications before the Collage refactor — **leave them untouched unless required**:
- `src/PrintOnAnyPaper.App/Themes/Icons.xaml`
- `src/PrintOnAnyPaper.Core/Services/PresetSuggestionService.cs`
- `src/PrintOnAnyPaper.Core/Services/SettingsStore.cs`
- `src/PrintOnAnyPaper.Core/Services/Win32SpoolerInterop.cs`
- `tests/PrintOnAnyPaper.Tests/PresetSuggestionServiceTests.cs`

---

## 2. Priority 1 — Confirmed Bugs to Fix

### Bug 1: Collage Tile Jumping & Missing Corner Anchor During Interactive Resize
- **Files:**
  - `src/PrintOnAnyPaper.Core/Services/CollagePacker.cs` (`L373-L385`, `L501-L516`)
  - `src/PrintOnAnyPaper.App/Controls/PrintPreviewCanvas.cs` (`L939-L954`, `L1068-L1104`, `L1225-L1237`)
  - `src/PrintOnAnyPaper.App/ViewModels/MainViewModel.cs` (`L1627-L1691`)
- **Root Causes:**
  1. `CollagePacker.Pack` sorts candidates by descending area (`TileW * TileH`, `L374`) on every pack call. Dragging a corner handle across another tile's area threshold causes tiles to **swap slots or jump pages mid-drag**.
  2. `ManualOffsets` stores relative deltas from `AutoDestRectMm` (`L503-L516`). Whenever `AutoDestRectMm` shifts because another tile resized, manually positioned tiles also shift unexpectedly.
  3. `PrintPreviewCanvas.OnMouseMove` (`L1068-L1104`) only updates `ScalePercent` on `NW / NE / SW / SE` drags without adjusting the tile's position to keep the **opposite corner anchored**.
  4. When `AutoRotate` is enabled (`CollagePacker.cs:L378-L383`), resizing can flip the page-count tie-break and suddenly rotate tiles 90° mid-drag.
- **Target Fix Design:**
  - **Stable Manual Positioning:** In `CollageTileOffset` (or via explicit absolute target fields `PositionXMm`/`PositionYMm` alongside/replacing relative offsets, or recalculating deltas against updated `AutoDestRectMm`), ensure tiles that the user has manually moved stay pinned at their chosen sheet coordinates (clamped to sheet bounds) even if other tiles resize.
  - **Corner-Anchored Resize (`NW/NE/SW/SE`):**
    - When `IsCollageMoveUnlocked == true` (Free Move), compute the new top-left coordinates so the opposite corner stays fixed on the sheet during drag (accounting for `Rotated90`), and update the tile's manual position atomically with `ScalePercent` via a combined callback (e.g., `CollageTileResized` passing `(tileKey, newScalePercent, anchoredOffsetOrPos?)` or handling anchoring cleanly in `MainViewModel.OnCollageTileResized`).
    - When `IsCollageMoveUnlocked == false` (Auto-Fit), keep the drag interaction smooth and predictable: avoid mid-drag slot-swapping/page-jumping (e.g., keep stable placement/order while dragging and settle/re-pack cleanly on mouse-up, or ensure `CollagePageIndex` tracks the resized tile if it moves pages).
  - Add unit tests in `tests/PrintOnAnyPaper.Tests/CollagePackerTests.cs` verifying manually positioned tiles do not jump when another tile's `ScalePercent` changes.

### Bug 2: Stale `SelectedCollageTileKey` When Returning from Individual to Collage Mode
- **File:** `src/PrintOnAnyPaper.App/ViewModels/MainViewModel.cs` (`L354-L369`)
- **Root Cause:**
  ```csharp
  if (SelectedItem is not null && string.IsNullOrEmpty(_selectedCollageTileKey))
  {
      _selectedCollageTileKey = $"{SelectedItem.Id}#0";
      OnPropertyChanged(nameof(SelectedCollageTileKey));
  }
  ```
  If the user selected item A in Collage (`_selectedCollageTileKey == "A#0"`), switched to Individual mode, selected item B, and switched back to Collage, `_selectedCollageTileKey` stays `"A#0"` while `SelectedItem` is item B. Result: Scale slider edits B, while the canvas selection box, resize handles, and Offset X/Y fields still target A.
- **Target Fix:**
  - On switching `WorkflowMode` to `PrintWorkflowMode.A4Collage`:
    - If `SelectedItem is null`, clear `_selectedCollageTileKey = null`.
    - Otherwise, if `_selectedCollageTileKey` is null/empty OR does not start with `$"{SelectedItem.Id}#"`, set `_selectedCollageTileKey = $"{SelectedItem.Id}#0"`.
    - Notify `SelectedCollageTileKey`, and after `RecalculatePreview()` jump `CollagePageIndex` to the page containing `SelectedItem` if it's on another page.

### Bug 3: `GlobalColorMode` Change Leaves Non-Selected Collage Tiles Stale in Preview
- **Files:**
  - `src/PrintOnAnyPaper.App/ViewModels/MainViewModel.cs` (`L529-L541`)
  - `src/PrintOnAnyPaper.App/ViewModels/QueueItemViewModel.cs` (`L71-L78`)
- **Root Cause:** `GlobalColorMode` setter only calls `RefreshActivePreviewBitmap()`, which invalidates only `SelectedItem`. Other items keep returning their cached `_previewImage` from `QueueItemViewModel.GetPreviewImage(...)`, so Collage preview shows stale colors on all other tiles (printing works, preview is wrong).
- **Target Fix:**
  - In `GlobalColorMode` setter, invalidate all queue item preview caches (`foreach (var q in QueueItems) q.InvalidatePreviewCache();`) before calling `RefreshActivePreviewBitmap()` (and bump `RenderVersion++` even if `SelectedItem` is null in Collage mode).

### Bug 4: Queue Item Right-Click `ContextMenu` Still Runs Single-Mode `Apply Layout to All` in Collage Mode
- **File:** `src/PrintOnAnyPaper.App/Views/MainWindow.xaml` (`L208-L224`)
- **Root Cause:** The `ListBoxItem` `ContextMenu` always shows `Apply Layout to All` (`ApplyLayoutToAllCommand`), which copies Single-mode `PaperSize` & `ItemLayoutSettings`, even when in Collage mode (unlike the Queue footer at `L338-L357` which switches to `Apply Collage Scale to All`).
- **Target Fix:**
  - Bind visibility inside the `ContextMenu` via `PlacementTarget.Tag`:
    - Show `Apply Layout to All` only when `IsIndividualMode == true`.
    - Show `Apply Collage Scale to All` (`ApplyCollageScaleToAllCommand`) only when `IsCollageMode == true`.
  - Optionally clarify `Reset Adjustments` label/tooltip (e.g., `"Reset Crop & Color"` or clear tooltip) so users know it affects shared edits, not Collage scale/position.

---

## 3. Priority 2 — UX & Feature Polish

1. **Deduplicate / Unify Collage Positioning Controls (`MainWindow.xaml`)**
   - Currently both the Preview Toolbar (`L411-L441`: toggle + `"Reset Layout"`) and the `Collage Settings` card (`L1050-L1079`: toggle + `"Reset Pos"`) expose the exact same Free Move toggle and Reset Positions action with inconsistent labels.
   - Clean up by either unifying the label (`"Reset Positions"` / `"Reset Pos"`) or keeping the quick toggle + reset in the Preview Toolbar and replacing the duplicate card row with a concise hint/status or keeping one canonical location.
2. **Effective DPI Indicator in Collage Mode (`MainViewModel.cs:L1394-L1424`, `MainWindow.xaml:L728-L755` / `L1099-L1211`)**
   - Currently `ComputeEffectiveDpi()` returns `0` whenever `IsCollageMode == true`.
   - Compute effective DPI for the selected item's active collage placement (`ImageRectMm` / tile size in mm) using `GetEffectiveSourcePixels()` (accounting for `Rotated90` if rotated) and display the green/yellow/red DPI badge in the Collage bottom bar or inside `Selected Image (Collage)` card.
3. **Unchecked-Item Indicator in `Selected Image (Collage)` Card (`MainViewModel.cs`, `MainWindow.xaml:L1099-L1211`)**
   - When some items in the Queue are checked (`IsSelected == true`) and the user clicks an **unchecked** item, `CollagePacker` excludes it from the sheet, yet `Selected Image (Collage)` stays fully enabled with no indication that the item isn't on the sheet.
   - Add a computed property (e.g., `IsSelectedItemExcludedFromCollage`) and show a small info/warning banner inside the card with a quick `"Include in Collage"` button/checkbox.
4. **Optional (Confirm with User Before Implementing):**
   - **AutoRotate 100% Scale Ceiling (`CollagePacker.cs:L204-L214`):** Decide whether a landscape image on a portrait sheet with `AutoRotate` enabled should allow `100%` to use the rotated printable fit base (`max(AspectFit(w,h,a), AspectFit(h,w,a))`) or stay strictly at natural-orientation `AspectFit`.
   - **Undo / Redo (`Ctrl+Z` / `Ctrl+Y`):** Not currently implemented; confirm if desired as a separate task.

---

## 4. Workflow & Verification Checklist for Next Session

1. **Repo Navigation Rules (`AGENTS.md`):**
   - Query Trail (`trail ask`, `trail skeleton`, `trail callers`, `trail grep`) before grepping or reading files; read only targeted line ranges (`<=180L`).
2. **Implementation Order:**
   - Fix **Priority 1 Bugs 1–4** first (starting with Bug 1 carefully so resize + Free Move feels rock-solid).
   - Apply **Priority 2 Polish 1–3** (and ask user about Optional item 4 if needed).
3. **Tests & Verification:**
   - Add targeted unit tests in `tests/PrintOnAnyPaper.Tests/CollagePackerTests.cs` (and any ViewModel unit tests if applicable).
   - Run:
     ```powershell
     dotnet build --nologo -v minimal && dotnet test --nologo -v minimal && trail build && trail check
     ```
   - Confirm **0 warnings, 0 errors, all tests passing**.
4. **Cleanup:**
   - Delete this `HANDOFF.md` file once the tasks are done (or before committing).

---

## 5. Starter Prompt for the New Chat

You can paste this directly in the new chat:

> فایل `HANDOFF.md` رو بخون و اول ۴ باگ Priority 1 (به‌خصوص پرش کاشی‌ها و Anchor گوشه‌ها هنگام Resize در کلاژ) و بعد موارد ۱ تا ۳ از Priority 2 رو کامل پیاده‌سازی و تست کن.
