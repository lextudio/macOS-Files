# Folder-open, sort-change, filter and startup benchmarks (headless, CI)

BaselineCI benchmarks for the folder-opening, sorting, filtering and startup work: seed a folder, navigate or
click, and measure frames and trace scopes on a private Xvfb display. The harness is
`scripts/linux/benchmark-folder-open.py`; it delegates all app, input and capture work to
`scripts/linux/headless-run.sh`, like `benchmark-grouped.py`. The workflow is
`benchmark-folder-open.yml` (`workflow_dispatch` with an optional comma-separated `benchmarks`
subset, plus `push` on `bench/**`, which always runs all of them), one matrix job per benchmark,
min/median/max in the job summary.

## Method

- Fixtures: `Documents/bench10k` or `bench100k` with N empty files (`file-00000.txt`…, four
  extensions, mtimes set one month back so the Details rows cannot render ticking relative
  timestamps), seeded through `FILES_SANDBOX_SEED` into the sandbox home; both folders are pinned
  to the Details layout through `layoutpreferences.json`, so navigation lands in Details with
  default columns on a fresh sandbox (default 1280×800 window on the 1600×1000 Xvfb screen).
- Frames: `ffmpeg x11grab` grabs of the private display, hashed per pixel buffer. From a baseline
  frame grabbed right before the action we report first paint (first changed frame), and settled =
  last frame change before 700 ms of stillness, reported only after the stillness held for 3–6 s.
- First correct paint (folder-open): OCR (tesseract, as in `benchmark-grouped.py`) of the name
  column crop until seeded filenames appear. The status-bar item count is OCR-checked once the
  listing settled. Capture timestamps exclude OCR time.
- Startup: fresh launch per run, hashing from a fixed baseline about one second after the process
  starts (the app-relative view is the `startup.*` traces in `app.log`); Home UI visible is the
  first frame whose OCR shows Home in the sidebar region.
- Sort: the traced `sort-change` scope (added around `OrderFilesAndFoldersAsync` plus applying the
  result in `ShellViewModel.UpdateSortOptionStatusAsync`/`UpdateSortDirectionStatusAsync`, zero-cost
  when `FILES_TRACE` is off) covers the whole sort; the frame watch covers the settled repaint
  after each of three Details header clicks (option → Date modified, option → Name, direction
  toggle on Name).
- Filter: `Ctrl+Shift+F` shows the filter header and focuses its text box, so no mouse input is
  needed; four debounced filter applies on the 10k folder are measured to the settled repaint —
  typing `file-00` (10,000 → ~1,000 items), appending `0` twice (`file-000`, ~100 items, then
  `file-0000`, ~10 items) and clearing the box (back to 10,000) — each stage's keystrokes land
  inside the 250 ms filter debounce, so a stage is exactly one apply. The traced `filter-change`
  scope (around `ShellViewModel.ApplyDebouncedFilterChangesAsync`, zero-cost when `FILES_TRACE` is
  off) covers the diff computation plus the UI publish. The stage frames are hashed below the
  filter header (the focused text box's caret blinks forever, so a whole-frame hash never
  settles); the status bar sits at the window bottom in both layouts, so the count check reuses
  the unshifted crop and verifies the filtered item count after each stage.
- Fresh-files idle: `fresh-files-idle` seeds 10,000 files with mtime = now (the opposite of the other
  fixtures, on purpose) and opens the folder in Details view. Fresh labels tick every second, so the
  listing cannot reach the settled metric's stillness until after the minute boundary; the job waits
  only for the first OCR-verified frame showing seeded filenames, then hashes frames over two 30 s
  idle windows — churn starting at mtime+25 s at the earliest (relative labels seconds-granular,
  rows legitimately repaint each second) and quiet from mtime+95 s, crossing the mtime+120 s minute
  boundary (steady state: nothing but the one legitimate minute flip should repaint) — sampling the
  app process's own CPU (utime+stime from `/proc/<pid>/stat`, matched by anchored cmdline so the
  `dbus-run-session` wrapper is not sampled) at the frame-poll cadence in both. This measures the
  per-second relative-date refresh: legitimate label changes still repaint, so the discriminating
  signals are the changed-frame cadence in the quiet window and the app CPU the refresh burns while
  nothing needs redrawing.
- Trace records: `FILES_TRACE=1` `app.log`, summarised per operation like the select-all workflow
  (`folder-enumeration`, `folder-enumeration-batch`, `sort-change`, `startup.*`).

Runs per benchmark: folder-open-10k 3 runs × 3 navigations, folder-open-100k 2 runs × 2, sort
2 runs × 3 clicks, filter-10k 3 runs × 4 stages, startup 3 runs, fresh-files-idle 3 runs. Runner
hardware (ubuntu-24.04, software rendering, `nice -n 19`, Debug/JIT) differs from the local cohorts
in `ui-slowness.md`; compare runs against each other, not against local numbers.

## Run locally

Build using the command in `AGENT-RULES.md`, then:

```bash
python3 scripts/linux/benchmark-folder-open.py --benchmark folder-open-10k --output /tmp/folder-bench
python3 scripts/linux/benchmark-folder-open.py --benchmark startup --output /tmp/folder-bench
```

Pillow and tesseract (English data) are required. Each run seeds its own sandbox home, launches the
app on a private display and writes `run-NN/{app.log,timing.jsonl,*.png}`; the script ends by
printing the summary table. `--summarize` re-prints it from an existing output directory.
