#!/usr/bin/env python3
# Copyright (c) Files Community
# Licensed under the MIT License.

"""Headless copy benchmarks; run with python3 after building scripts/linux/copy-bench (the
benchmark workflow builds it in Release). Measures PosixFileOperationsService.CopyAsync, the
code path behind copy/paste in the app, on the runner's filesystem (ubuntu-24.04: ext4), like
benchmark-folder-open.py measures the folder-open path.

Benchmarks (see docs/linux-port/investigations/copy-benchmarks.md):
  copy-2k-small  a tree of 2000 small files (1-8 KiB over eight subfolders), copied whole; the
                 per-file work (open/verify/metadata/rename) dominates.
  copy-1g        one ~1 GiB random file, copied; the bulk-content path dominates.

Fixtures are created here, on the machine that runs the benchmark, and never committed. Each
measured run copies into a fresh destination and deletes it afterwards; CopyBench runs one
unmeasured warmup first. Pass --label before/after when comparing two builds of src/; the
summary table lists every label found under --output.
"""

import argparse
import json
import os
from pathlib import Path
import random
import statistics
import subprocess
import sys
import time

BENCHMARKS = ("copy-2k-small", "copy-1g")
SMALL_FILE_COUNT = 2000
SMALL_TREE_FOLDERS = 8
SMALL_FILE_MIN_BYTES = 1024
SMALL_FILE_MAX_BYTES = 8 * 1024
BIG_FILE_BYTES = 1024**3
RUNS = 3
CHUNK_BYTES = 1024 * 1024
COPYBENCH_TIMEOUT_SECONDS = 1800


def total_size(path):
	"""Total bytes of all regular files under path."""
	if path.is_file():
		return path.stat().st_size
	return sum(entry.stat().st_size for entry in path.rglob("*") if entry.is_file())


def seed_fixture(benchmark, work):
	"""Creates the source fixture; deterministic for small files, urandom for the big one."""
	source = work / "source"
	if benchmark == "copy-2k-small":
		random_generator = random.Random(20261208)  # Same tree on every run and every runner.
		mtime = time.time() - 30 * 86400  # Like the folder-open fixtures, mtimes one month back.
		for index in range(SMALL_FILE_COUNT):
			folder = source / f"batch-{index % SMALL_TREE_FOLDERS:02d}"
			folder.mkdir(parents=True, exist_ok=True)
			path = folder / f"file-{index:05d}.dat"
			path.write_bytes(random_generator.randbytes(
				random_generator.randint(SMALL_FILE_MIN_BYTES, SMALL_FILE_MAX_BYTES)))
			os.utime(path, (mtime, mtime))
	else:
		source.mkdir(parents=True, exist_ok=True)
		path = source / "one-gib.bin"
		# Recreated when missing or truncated; this exists only on the machine running the benchmark.
		if not path.exists() or path.stat().st_size != BIG_FILE_BYTES:
			with open(path, "wb") as file:
				remaining = BIG_FILE_BYTES
				while remaining > 0:
					chunk = os.urandom(min(CHUNK_BYTES, remaining))
					file.write(chunk)
					remaining -= len(chunk)
	return source, total_size(source)


def run_copies(copybench, source, work, benchmark, total_bytes, label, output, runs):
	"""One CopyBench process per label: a warmup copy plus --runs measured copies."""
	destination_root = work / "destinations"
	destination_root.mkdir(parents=True, exist_ok=True)
	result = subprocess.run(
		[str(copybench), "--source", str(source), "--destination-root", str(destination_root),
		 "--runs", str(runs)],
		stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, timeout=COPYBENCH_TIMEOUT_SECONDS)
	log = output / f"{label}-copybench.log"
	log.write_text(result.stdout + "\n--- stderr ---\n" + result.stderr)
	if result.returncode != 0:
		print(f"CopyBench failed for label '{label}' (exit {result.returncode}); see {log}", file=sys.stderr)
		sys.exit(result.returncode)

	records = []
	for line in result.stdout.splitlines():
		line = line.strip()
		if line.startswith("{"):
			record = json.loads(line)
			record.update(benchmark=benchmark, label=label, bytes=total_bytes)
			record["mib_per_second"] = round(record["bytes"] / record["seconds"] / 1024 / 1024, 1)
			records.append(record)
	if len(records) != runs:
		print(f"Expected {runs} measured runs for label '{label}', got {len(records)}; see {log}", file=sys.stderr)
		sys.exit(1)

	for record in records:
		run_dir = output / label / f"run-{record['run']:02d}"
		run_dir.mkdir(parents=True, exist_ok=True)
		(run_dir / "timing.jsonl").write_text(json.dumps(record) + "\n")
	return records


def summarize(output):
	"""A min/median/max table over every label directory under output."""
	labels = sorted(directory.name for directory in output.iterdir()
					if directory.is_dir() and any(directory.glob("run-*/timing.jsonl")))
	lines = ["| Benchmark | Label | Runs | Min (s) | Median (s) | Max (s) | MiB/s (median) |",
			 "|---|---|---|---|---|---|---|"]
	for label in labels:
		records = [json.loads(line)
				   for path in sorted(output.glob(f"{label}/run-*/timing.jsonl"))
				   for line in path.read_text().splitlines()]
		seconds = sorted(record["seconds"] for record in records)
		median = statistics.median(seconds)
		throughput = records[0]["bytes"] / median / 1024 / 1024
		lines.append(f"| {records[0]['benchmark']} | {label} | {len(seconds)} | {seconds[0]:.3f} | "
					 f"{median:.3f} | {seconds[-1]:.3f} | {throughput:.1f} |")
	summary = "\n".join(lines) + "\n"
	print(summary, flush=True)
	(output / "summary.md").write_text(summary)


def main():
	parser = argparse.ArgumentParser(description=__doc__)
	parser.add_argument("--benchmark", choices=BENCHMARKS, required=True)
	parser.add_argument("--copybench", type=Path, help="Path to the built CopyBench executable (required unless --summarize)")
	parser.add_argument("--label", default="head", help="Column name for this set of runs, e.g. before/after")
	parser.add_argument("--output", type=Path, default=Path("/tmp/lf-bench/out"))
	parser.add_argument("--runs", type=int, default=RUNS)
	parser.add_argument("--summarize", action="store_true", help="Summarise an output directory instead of running")
	args = parser.parse_args()

	output = args.output
	if args.summarize:
		summarize(output)
		return

	if args.copybench is None or not args.copybench.exists():
		parser.error("--copybench must point to the built CopyBench executable unless --summarize is given.")

	work = output / "fixtures" / args.benchmark
	source, total_bytes = seed_fixture(args.benchmark, work)
	output.mkdir(parents=True, exist_ok=True)
	run_copies(args.copybench, source, work, args.benchmark, total_bytes, args.label, output, args.runs)
	summarize(output)


if __name__ == "__main__":
	main()
