# Copy benchmarks (headless, CI)

Benchmarks for the file-copy work (reflink / `copy_file_range`): seed a fixture, copy it with
`PosixFileOperationsService.CopyAsync` — the call behind copy/paste in the app — and report
wall-clock seconds and throughput. The harness is `scripts/linux/benchmark-copy.py` driving the
`scripts/linux/copy-bench` console project; the workflow is `benchmark-copy.yml`
(`workflow_dispatch`, plus `push` on `bench/**`), one matrix job per benchmark, min/median/max
for both the `origin/main` path ("before", checked out from the merge base) and the branch
("after") in the same job summary.

## Method

- Fixtures, seeded by the harness under `--output`'s `fixtures/` folder on the runner only, never
  committed: `copy-2k-small` is a tree of 2000 files of 1–8 KiB over eight subfolders with
  deterministic contents (seeded PRNG) and mtimes one month back; `copy-1g` is a single ~1 GiB
  `os.urandom` file (random so the kernel cannot shortcut identical pages).
- Each `CopyBench` invocation performs one unmeasured warmup copy (JIT, page cache), then three
  measured runs; every measured run copies into a fresh `O_EXCL`-created destination tree and
  deletes it afterwards. CopyAsync runs with default options, so verification, metadata restore
  and the per-file rename/publish are included; progress is not wired.
- ubuntu-24.04 runners copy on ext4, so the branch's chain lands on `copy_file_range` (FICLONE is
  unsupported there); btrfs/XFS filesystems would take the atomic reflink and cannot be produced
  on the CI runner. Numbers are runner-to-runner comparable within one job only.

## Run locally

Build the harness (the command from `AGENT-RULES.md`, Release is enough):

```bash
dotnet build scripts/linux/copy-bench/CopyBench.csproj -c Release
python3 scripts/linux/benchmark-copy.py --benchmark copy-2k-small \
    --copybench scripts/linux/copy-bench/bin/Release/net10.0/CopyBench --output /tmp/copy-bench
```

Mind the disk: the `copy-1g` fixture writes ~1 GiB (and its copies are deleted per run). Each run
prints the summary table and writes `<label>-copybench.log`, `<label>/run-NN/timing.jsonl` and
`summary.md` under `--output`; `--summarize` re-prints the table from an existing output directory.

## Results (ubuntu-24.04 CI runner, ext4, Release)

Filled in from the `Copy benchmarks (Linux, headless)` workflow runs; compare runs against each
other, not against local machines.

| Benchmark | Copy path | Runs | Min (s) | Median (s) | Max (s) | MiB/s (median) |
|---|---|---|---|---|---|---|
| copy-2k-small | before: 1 MiB managed loop (merge-base) | 3 | 0.399 | 0.406 | 0.425 | 21.7 |
| copy-2k-small | after: reflink → copy_file_range → loop | 3 | 0.343 | 0.365 | 0.420 | 24.1 |
| copy-1g | before: 1 MiB managed loop (merge-base) | 3 | 5.178 | 5.227 | 5.455 | 195.9 |
| copy-1g | after: reflink → copy_file_range → loop | 3 | 4.725 | 4.753 | 4.783 | 215.4 |

Run [48025560879](https://github.com/MemerGamer/LinuxFiles/actions/runs/48025560879), 2026-12-08, `perf/fast-copy` at 759dbb3c1. The runner's ext4 supports `copy_file_range` but not FICLONE, and the copy is disk-bound (~215 MiB/s), so the kernel path saves the user-space round trips but not the I/O: ~9–10% on both workload shapes. The step change is the FICLONE stage on btrfs/XFS, which the runner cannot demonstrate; there the whole-content copy becomes free.
