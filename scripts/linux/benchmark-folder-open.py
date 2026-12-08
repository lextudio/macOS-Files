#!/usr/bin/env python3
# Copyright (c) Files Community
# Licensed under the MIT License.

"""Headless folder-open, sort-change and startup benchmarks; run with python3, after building
Files.App. Requires Pillow and tesseract with its English language data. Delegates all app,
input and capture work to scripts/linux/headless-run.sh, like benchmark-grouped.py.

Benchmarks (see docs/linux-port/investigations/folder-open-benchmarks.md):
  folder-open-10k / folder-open-100k  seed N files, navigate to the folder, report the time to
                                      the first frame showing seeded filenames (OCR), the settled
                                      listing and the folder-enumeration trace records.
  sort-change-10k                     click the Details column headers and report the settled
                                      repaint plus the traced sort-change scope.
  filter-10k                          type a filter into the filter header that narrows 10k →
                                      ~1k → ~10 items and clear it; each debounced apply is
                                      measured to the settled repaint plus the traced
                                      filter-change scope.
  fresh-files-idle                    seed 1,000 files with mtime = now, open the folder in Details
                                      view, then count changed frames and app CPU over two 30 s idle
                                      windows (labels seconds-granular, then minute-granular).
  startup                             launch, report first window paint, Home UI visible and the
                                      settled frame, all via frame hashing from a fixed baseline.

Coordinates below assume the default 1280x800 window of a fresh sandbox on the 1600x1000 Xvfb
display, as in the select-all benchmark workflow.
"""

import argparse
import hashlib
import io
import json
import os
from pathlib import Path
import re
import statistics
import subprocess
import sys
import time


COUNTS = {"folder-open-10k": 10000, "folder-open-100k": 100000, "sort-change-10k": 10000, "filter-10k": 10000, "fresh-files-idle": 10000}
FOLDERS = {"folder-open-10k": "bench10k", "folder-open-100k": "bench100k", "sort-change-10k": "bench10k", "filter-10k": "bench10k", "fresh-files-idle": "benchfresh"}
RUNS = {"folder-open-10k": 3, "folder-open-100k": 2, "sort-change-10k": 3, "startup": 3, "filter-10k": 3, "fresh-files-idle": 3}
CYCLES = {"folder-open-10k": 3, "folder-open-100k": 2, "sort-change-10k": 1}
LAUNCH_SECONDS = {"folder-open-10k": 12, "folder-open-100k": 12, "sort-change-10k": 12, "startup": 1, "filter-10k": 12, "fresh-files-idle": 12}
TIMEOUTS = {"folder-open-10k": 420, "folder-open-100k": 900, "sort-change-10k": 300, "startup": 120, "filter-10k": 300, "fresh-files-idle": 480}
NAV_DEADLINE = {"folder-open-10k": 150, "folder-open-100k": 300, "sort-change-10k": 120, "filter-10k": 120, "fresh-files-idle": 150}
IDLE_WINDOW_SECONDS = 30
# The quiet window starts once the relative labels have crossed into minute granularity (60 s after
# the fresh mtimes) plus slack, so per-second ticking has stopped and the steady state is measured.
QUIET_WINDOW_AFTER_SECONDS = 95

# filter-10k: Ctrl+Shift+F opens the filter header and its AutoSuggestBox keeps the keyboard focus,
# so stages are typed with no clicking. Names are file-00000…file-09999, each stem once with one of
# four extensions, so `file-00` matches ~1,000 items, `file-000` ~100, `file-0000` ~10 and clearing
# restores 10,000.
FILTER_STAGES = (("file-00", 1000), ("0", 100), ("0", 10), ("", 10000))

# The focused filter text box's caret blinks forever, so a whole-frame hash never stands still
# after Ctrl+Shift+F and the stage watches would burn their deadline. The filter stages therefore
# hash only the region below the header and the column headers (~y 240 with the header visible):
# it excludes the caret but keeps the Details rows and the status bar, which still change on every
# apply. The status bar sits at the window bottom in both layouts, so the count check reuses the
# unshifted COUNT_CROP (the header shifts the shell content, not the window frame).
LIST_REGION = (0, 240, 1280, 800)

SCREEN = "1600x1000"
SETTLE_SECONDS = 0.7
POLL_SECONDS = 0.1

# Calibrated against a fresh-sandbox Details view (1280x800 window): name cells of the first
# rows, the status-bar item count and the two column headers used to trigger sort changes.
NAME_CROP = (300, 180, 545, 745)
COUNT_CROP = (255, 755, 480, 795)
HOME_CROP = (0, 80, 420, 420)
NAME_HEADER = (320, 170)
DATE_MODIFIED_HEADER = (740, 170)


def grab_frame(box=None):
	"""One frame of the private display as a PIL image plus (captured, content hash). With
	`box`, only that region is hashed (see LIST_REGION for why the filter stages need this)."""
	raw = subprocess.run(
		["ffmpeg", "-nostdin", "-loglevel", "error", "-f", "x11grab", "-video_size", SCREEN,
		 "-i", os.environ["DISPLAY"], "-frames:v", "1", "-c:v", "png", "-f", "image2pipe", "-"],
		stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, check=True).stdout
	from PIL import Image
	image = Image.open(io.BytesIO(raw))
	image.load()
	region = image.crop(box) if box else image
	return image, time.monotonic(), hashlib.blake2b(region.tobytes(), digest_size=16).hexdigest()


def ocr_text(image, box, scale=3):
	crop = image.crop(box)
	if scale != 1:
		crop = crop.resize((crop.width * scale, crop.height * scale))
	buffer = io.BytesIO()
	crop.save(buffer, format="PNG")
	result = subprocess.run(["tesseract", "stdin", "stdout", "--psm", "11"],
							input=buffer.getvalue(), stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
							env=dict(os.environ, OMP_THREAD_LIMIT="1"))
	return result.stdout.decode(errors="replace") if result.returncode == 0 else ""


def xdotool(*args):
	subprocess.run(["xdotool", *args], check=True, stdin=subprocess.DEVNULL)


def find_app_pid():
	"""The headless app runs as `dotnet Files.dll`, spawned by `dbus-run-session -- dotnet Files.dll`,
	whose own cmdline also matches; anchor the pattern to the cmdline start so only the app matches.
	Returns None when it cannot be found (CPU metric skipped)."""
	result = subprocess.run(["pgrep", "-f", "^dotnet Files\\.dll"], stdin=subprocess.DEVNULL,
							stdout=subprocess.PIPE, stderr=subprocess.DEVNULL)
	pids = result.stdout.decode().split()
	return int(pids[0]) if pids else None


def app_cpu_seconds(pid):
	"""utime+stime of the app process in CPU seconds, from /proc; None if the process is gone."""
	if pid is None:
		return None
	try:
		with open(f"/proc/{pid}/stat") as handle:
			fields = handle.read().rsplit(") ", 1)[1].split()
		ticks = int(fields[11]) + int(fields[12])
		return ticks / os.sysconf("SC_CLK_TCK")
	except (OSError, ValueError, IndexError):
		return None


def wait_for_window(limit=45):
	"""The helper starts shortly after launch; wait for the Files window so the first ctrl+l
	cannot land on a still-loading shell."""
	end = time.monotonic() + limit
	while time.monotonic() < end:
		result = subprocess.run(["xdotool", "search", "--class", "Files"], stdin=subprocess.DEVNULL,
								stdout=subprocess.PIPE, stderr=subprocess.DEVNULL)
		if result.returncode == 0 and result.stdout.strip():
			time.sleep(3)
			return True
		time.sleep(1)
	return False


def navigate(path):
	xdotool("key", "ctrl+l")
	time.sleep(.2)
	xdotool("key", "ctrl+a")
	xdotool("type", "--clearmodifiers", "--delay", "1", str(path))
	time.sleep(.2)


class FrameWatch:
	"""Hash-polls the display from a pre-action baseline frame. first_paint is the first frame
	that differs from the baseline, checked_at the first frame passing `check` (OCR), and
	settled the last frame change before SETTLE_SECONDS of stillness, reported only once the
	stillness held for `confirm` seconds."""

	def __init__(self, deadline, confirm, check=None, box=None):
		self.deadline = deadline
		self.confirm = confirm
		self.check = check
		self.box = box
		self.first_paint = None
		self.checked_at = None
		self.checked_frame = None
		self.settled = None
		self.settled_frame = None

	@property
	def ok(self):
		return self.settled is not None

	def run(self, start, baseline_hash):
		deadline = start + self.deadline
		last_hash = baseline_hash
		last_change = None
		still_since = None
		while time.monotonic() < deadline:
			image, captured, digest = grab_frame(self.box)
			if digest == last_hash:
				if last_change is not None and captured - last_change >= SETTLE_SECONDS:
					if still_since is None:
						still_since = captured
					if captured - still_since >= self.confirm:
						self.settled = last_change - start
						self.settled_frame = image
						return
				time.sleep(POLL_SECONDS)
				continue
			last_hash = digest
			last_change = captured
			still_since = None
			if self.first_paint is None:
				self.first_paint = captured - start
			if self.check is not None and self.checked_at is None:
				if self.check(image) is not None:
					self.checked_at = captured - start
					self.checked_frame = image
			time.sleep(POLL_SECONDS)


class IdleWatch:
	"""Counts the frames that change over a quiet window, from a baseline frame, sampling the app's
	own CPU (utime+stime from /proc) alongside. changed_frames is the number of distinct frames seen;
	last_change_s the elapsed time of the final change (None when the display never changed); cpu_pct
	the app's share of one core over the window."""

	def __init__(self, window, pid=None):
		self.window = window
		self.pid = pid
		self.changed_frames = 0
		self.last_change_s = None
		self.cpu_pct = None

	def run(self, start, baseline_hash):
		last_hash = baseline_hash
		cpu_first = cpu_last = app_cpu_seconds(self.pid)
		while time.monotonic() - start < self.window:
			_, captured, digest = grab_frame()
			if digest != last_hash:
				last_hash = digest
				self.changed_frames += 1
				self.last_change_s = round(captured - start, 2)
			cpu = app_cpu_seconds(self.pid)
			if cpu is not None:
				cpu_last = cpu
				if cpu_first is None:
					cpu_first = cpu
			time.sleep(POLL_SECONDS)
		elapsed = time.monotonic() - start
		if cpu_first is not None and cpu_last is not None and elapsed > 0:
			self.cpu_pct = round(100.0 * (cpu_last - cpu_first) / elapsed, 2)


def append_record(path, record):
	with open(path, "a") as handle:
		handle.write(json.dumps(record) + "\n")
	print(json.dumps(record), flush=True)


def measure_folder_open(jsonl, target, empty, count, cycles, deadline, run):
	def check(image):
		text = ocr_text(image, NAME_CROP)
		return True if "file-000" in re.sub(r"\s+", "", text) else None

	if not wait_for_window():
		append_record(jsonl, {"error": "Files window did not appear"})
		return
	for cycle in range(int(cycles)):
		navigate(empty)
		xdotool("key", "Return")
		time.sleep(2)
		navigate(target)
		_, _, baseline = grab_frame()
		start = time.monotonic()
		xdotool("key", "Return")
		watch = FrameWatch(deadline=int(deadline), confirm=5, check=check)
		watch.run(start, baseline)
		count_ok = None
		if watch.settled_frame is not None:
			count_ok = verify_count(watch.settled_frame, int(count))
			watch.settled_frame.save(str(Path(jsonl).parent / f"run{int(run):02d}-cycle{cycle:02d}-settled.png"))
		if watch.checked_frame is not None:
			watch.checked_frame.save(str(Path(jsonl).parent / f"run{int(run):02d}-cycle{cycle:02d}-first-correct.png"))
		append_record(jsonl, {"run": int(run), "cycle": cycle,
							  "first_paint_s": watch.first_paint, "first_correct_s": watch.checked_at,
							  "settled_s": watch.settled, "count_ok": count_ok})


def measure_filter(jsonl, target, run):
	if not wait_for_window():
		append_record(jsonl, {"error": "Files window did not appear"})
		return
	navigate(target)
	xdotool("key", "Return")
	watch = FrameWatch(deadline=NAV_DEADLINE["filter-10k"], confirm=5)
	watch.run(time.monotonic(), grab_frame()[2])
	if not watch.ok:
		append_record(jsonl, {"error": "initial load never settled"})
		return
	time.sleep(2)
	# Shows the filter header and focuses its text box in one step; no mouse click needed
	xdotool("key", "ctrl+shift+f")
	time.sleep(1)
	for index, (text, count) in enumerate(FILTER_STAGES):
		# Hash only the list region: the text box caret blinks forever and would never settle
		_, _, baseline = grab_frame(LIST_REGION)
		start = time.monotonic()
		if text:
			# Chars land inside the 250 ms filter debounce, so one stage is one apply
			xdotool("type", "--clearmodifiers", "--delay", "30", text)
		else:
			xdotool("key", "ctrl+a")
			xdotool("key", "Delete")
		watch = FrameWatch(deadline=90, confirm=3, box=LIST_REGION)
		watch.run(start, baseline)
		count_ok = None
		if watch.settled_frame is not None:
			count_ok = verify_count(watch.settled_frame, count, COUNT_CROP)
			watch.settled_frame.save(str(Path(jsonl).parent / f"run{int(run):02d}-stage{index:02d}-settled.png"))
		append_record(jsonl, {"run": int(run), "stage": index, "filter": text or "(clear)",
							  "first_paint_s": watch.first_paint, "settled_s": watch.settled,
							  "count_ok": count_ok})
		time.sleep(1)


def measure_sort(jsonl, target, run):
	if not wait_for_window():
		append_record(jsonl, {"error": "Files window did not appear"})
		return
	navigate(target)
	_, _, baseline = grab_frame()
	start = time.monotonic()
	xdotool("key", "Return")
	watch = FrameWatch(deadline=NAV_DEADLINE["sort-change-10k"], confirm=3)
	watch.run(start, baseline)
	if not watch.ok:
		append_record(jsonl, {"error": "initial load never settled"})
		return
	time.sleep(2)
	grab_frame()[0].save(str(Path(jsonl).parent / f"run{int(run):02d}-headers.png"))
	clicks = [("sort-option->date-modified", DATE_MODIFIED_HEADER),
			  ("sort-option->name", NAME_HEADER),
			  ("sort-direction-toggle", NAME_HEADER)]
	for index, (kind, point) in enumerate(clicks):
		xdotool("mousemove", str(point[0]), str(point[1]))
		time.sleep(.15)
		_, _, baseline = grab_frame()
		start = time.monotonic()
		xdotool("click", "1")
		xdotool("mousemove", "8", "8")  # park the cursor so no header tooltip renders
		watch = FrameWatch(deadline=90, confirm=3)
		watch.run(start, baseline)
		append_record(jsonl, {"run": int(run), "click": index, "kind": kind,
							  "first_paint_s": watch.first_paint, "settled_s": watch.settled,
							  "ok": watch.ok})
		time.sleep(1.5)


def measure_startup(jsonl, run):
	def check(image):
		text = ocr_text(image, HOME_CROP, scale=2)
		return True if re.search(r"\bhome\b", text, re.I) else None

	_, captured, baseline = grab_frame()
	watch = FrameWatch(deadline=90, confirm=6, check=check)
	watch.run(captured, baseline)
	if watch.checked_frame is not None:
		watch.checked_frame.save(str(Path(jsonl).parent / f"run{int(run):02d}-home.png"))
	if watch.settled_frame is not None:
		watch.settled_frame.save(str(Path(jsonl).parent / f"run{int(run):02d}-settled.png"))
	append_record(jsonl, {"run": int(run),
						  "first_paint_s": watch.first_paint, "home_visible_s": watch.checked_at,
						  "settled_s": watch.settled, "home_ocr_ok": watch.checked_frame is not None})


def measure_fresh_idle(jsonl, target, run):
	def check(image):
		text = ocr_text(image, NAME_CROP)
		return True if "file-000" in re.sub(r"\s+", "", text) else None

	if not wait_for_window():
		append_record(jsonl, {"error": "Files window did not appear"})
		return
	navigate(target)
	_, _, baseline = grab_frame()
	start = time.monotonic()
	xdotool("key", "Return")

	# Fresh labels tick every second, so the listing cannot reach the 700 ms stillness the settled
	# metric needs until after the minute boundary; wait only for the first OCR-verified frame
	deadline = start + int(NAV_DEADLINE["fresh-files-idle"])
	first_correct = None
	while time.monotonic() < deadline:
		image, captured, _ = grab_frame()
		if check(image) is not None:
			first_correct = round(captured - start, 2)
			break
		time.sleep(1)
	if first_correct is None:
		append_record(jsonl, {"error": "seeded filenames never appeared"})
		return
	pid = find_app_pid()

	# Churn window: while the labels are seconds-granular (until 60 s after seeding) visible rows
	# legitimately repaint once a second; hold a little past first paint so the bulk of the
	# realization is done, starting no later than mtime+25 s to stay inside the seconds regime
	delay = max(os.path.getmtime(target) + 25, time.time() + 5) - time.time()
	if delay > 0:
		time.sleep(delay)
	_, _, baseline = grab_frame()
	churn = IdleWatch(IDLE_WINDOW_SECONDS, pid)
	churn.run(time.monotonic(), baseline)

	# Quiet window: past the 60 s minute boundary the labels are minute-granular; starting at 95 s
	# makes the window cross the mtime+120 s boundary, so it shows the steady state (nothing else
	# repaints) plus the one legitimate minute flip, where per-second re-formatting of the whole
	# folder would otherwise show up as CPU
	delay = os.path.getmtime(target) + QUIET_WINDOW_AFTER_SECONDS - time.time()
	if delay > 0:
		time.sleep(delay)
	_, _, baseline = grab_frame()
	quiet = IdleWatch(IDLE_WINDOW_SECONDS, pid)
	quiet.run(time.monotonic(), baseline)

	grab_frame()[0].save(str(Path(jsonl).parent / f"run{int(run):02d}-final.png"))
	append_record(jsonl, {"run": int(run), "first_correct_s": first_correct,
						  "churn_changed_frames": churn.changed_frames, "churn_last_change_s": churn.last_change_s,
						  "churn_cpu_pct": churn.cpu_pct,
						  "quiet_changed_frames": quiet.changed_frames, "quiet_last_change_s": quiet.last_change_s,
						  "quiet_cpu_pct": quiet.cpu_pct})


def verify_count(image, count, crop=COUNT_CROP):
	digits = re.sub(r"\D", "", ocr_text(image, crop))
	return str(count) in digits if digits else None


def seed(home, count, folder, fresh=False):
	home = Path(home)
	if os.environ.get("FILES_HEADLESS") != "1" or home != Path(os.environ["HOME"]):
		raise RuntimeError("The fixture requires headless-run.sh's sandbox HOME")
	docs = home / "Documents"
	empty = docs / "empty"
	target = docs / folder
	empty.mkdir(parents=True)
	target.mkdir()
	extensions = ("txt", "csv", "md", "bin")
	# Month-old mtimes keep the other benchmarks' settled metric clean; fresh mtimes (mtime = now)
	# make the Details rows render ticking "N seconds ago" labels, which is the fresh-files-idle fixture.
	mtime = time.time() if fresh else time.time() - 30 * 86400
	for index in range(count):
		path = str(target / f"file-{index:05d}.{extensions[index % 4]}")
		os.close(os.open(path, os.O_CREAT | os.O_WRONLY, 0o644))
		os.utime(path, (mtime, mtime))
	entries = [
		{"FilePath": str(target), "Preferences": {"LayoutMode": 0, "IsAdaptiveLayoutOverridden": True}},
		{"FilePath": str(empty), "Preferences": {"LayoutMode": 0, "IsAdaptiveLayoutOverridden": True}},
	]
	data = home / ".local/share/files"
	data.mkdir(parents=True, exist_ok=True)
	(data / "layoutpreferences.json").write_text(json.dumps(entries))


def run_benchmark(benchmark, output, runs):
	repo = Path(__file__).resolve().parents[2]
	script = Path(__file__).resolve()
	output.mkdir(parents=True, exist_ok=True)
	count = str(COUNTS.get(benchmark, 0))
	folder = FOLDERS.get(benchmark, "bench10k")
	fresh = "1" if benchmark == "fresh-files-idle" else "0"
	fixture = output / "seed.sh"
	fixture.write_text("#!/usr/bin/env python3\nimport os,sys\nos.execv(" + repr(sys.executable) +
					   ", [" + repr(sys.executable) + ", " + repr(str(script)) + ", 'seed', sys.argv[1], " +
					   repr(count) + ", " + repr(folder) + ", " + repr(fresh) + "])\n")
	fixture.chmod(0o755)
	failures = 0
	for run in range(1, runs + 1):
		rundir = output / f"run-{run:02d}"
		rundir.mkdir(parents=True, exist_ok=True)
		jsonl = rundir / "timing.jsonl"
		target = rundir / "home" / "Documents" / folder
		if benchmark == "startup":
			helper = ["measure", "startup", str(jsonl), str(run)]
		elif benchmark == "filter-10k":
			helper = ["measure", "filter", str(jsonl), str(target), str(run)]
		elif benchmark == "fresh-files-idle":
			helper = ["measure", "fresh-idle", str(jsonl), str(target), str(run)]
		elif benchmark.startswith("folder-open"):
			helper = ["measure", "folder-open", str(jsonl), str(target),
					  str(rundir / "home" / "Documents" / "empty"), str(COUNTS[benchmark]),
					  str(CYCLES[benchmark]), str(NAV_DEADLINE[benchmark]), str(run)]
		else:
			helper = ["measure", "sort", str(jsonl), str(target), str(run)]
		actions = rundir / "actions.txt"
		actions.write_text("exec " + "\t".join(["nice", "-n", "19", sys.executable, str(script), *helper]) +
						   "\nsleep 1\nshot final\n")
		environment = dict(os.environ, FILES_TRACE="1", FILES_SANDBOX_SEED=str(fixture))
		environment.pop("FILES_REAL_HOME", None)
		print(f"[bench] {benchmark} run {run}: launching (timeout {TIMEOUTS[benchmark]}s)", flush=True)
		result = subprocess.run(["nice", "-n", "19", "timeout", f"{TIMEOUTS[benchmark]}s",
								 str(repo / "scripts/linux/headless-run.sh"), "-s", str(LAUNCH_SECONDS[benchmark]),
								 "-o", str(rundir), "-a", str(actions)], cwd=repo, env=environment)
		records = read_jsonl(jsonl)
		failed = result.returncode != 0 or any("error" in record for record in records)
		print(f"[bench] {benchmark} run {run}: {'FAILED' if failed else 'ok'} "
			  f"(headless exit {result.returncode}, {len(records)} records)", flush=True)
		failures += failed
	return failures


TRACE_PATTERN = re.compile(r"\[files-trace\] id=(\d+) parent=(-?\d+) operation=(\S+) ms=([0-9.]+) thread=(\d+) ui=(\S+) outcome=(\S+)")


def read_jsonl(path):
	records = []
	try:
		with open(path) as handle:
			for line in handle:
				line = line.strip()
				if line:
					records.append(json.loads(line))
	except FileNotFoundError:
		pass
	return records


def parse_traces(paths):
	operations = {}
	for path in paths:
		try:
			with open(path, errors="replace") as handle:
				for line in handle:
					match = TRACE_PATTERN.search(line)
					if match:
						operations.setdefault(match[3], []).append(float(match[4]))
		except FileNotFoundError:
			pass
	return operations


def row(label, values, digits=1):
	if not values:
		return f"| {label} | 0 | — | — | — |"
	return (f"| {label} | {len(values)} | {min(values):.{digits}f} | "
			f"{statistics.median(values):.{digits}f} | {max(values):.{digits}f} |")


def seconds(records, key):
	return [record[key] for record in records if record.get(key) is not None]


def summarize(output, benchmark):
	output = Path(output)
	run_dirs = sorted(output.glob("run-*"))
	records = [record for run_dir in run_dirs for record in read_jsonl(run_dir / "timing.jsonl")]
	traces = parse_traces([run_dir / "app.log" for run_dir in run_dirs])
	errors = [record["error"] for record in records if "error" in record]
	lines = [f"### {benchmark}", "", METHOD_NOTES[benchmark], ""]
	if errors:
		lines.append(f"Failed runs: {len(errors)} ({'; '.join(errors[:3])})")
		lines.append("")
	lines += ["| metric | n | min | median | max |", "| --- | ---: | ---: | ---: | ---: |"]

	def add_rows(label, subset):
		lines.append(row(f"{label} — first paint (s)", seconds(subset, "first_paint_s"), 2))
		lines.append(row(f"{label} — first correct paint (s)", seconds(subset, "first_correct_s"), 2))
		lines.append(row(f"{label} — listing settled (s)", seconds(subset, "settled_s"), 2))

	if benchmark.startswith("folder-open"):
		cold = [r for r in records if r.get("cycle") == 0 and r.get("run") == 1]
		warm = [r for r in records if "cycle" in r and (r.get("cycle") != 0 or r.get("run") != 1)]
		add_rows("cold", cold)
		add_rows("warm", warm)
		counts = [r for r in records if r.get("count_ok") is not None]
		lines.append(f"\nStatus-bar count OCR matched the seeded count in {sum(1 for r in counts if r['count_ok'])} of {len(counts)} settled navigations.")
		operations = ("folder-enumeration", "folder-enumeration-batch")
	elif benchmark == "fresh-files-idle":
		lines.append(row("churn — changed frames", seconds(records, "churn_changed_frames"), 0))
		lines.append(row("churn — last change (s)", seconds(records, "churn_last_change_s"), 1))
		lines.append(row("churn — app CPU (%)", seconds(records, "churn_cpu_pct"), 1))
		lines.append(row("quiet — changed frames", seconds(records, "quiet_changed_frames"), 0))
		lines.append(row("quiet — last change (s)", seconds(records, "quiet_last_change_s"), 1))
		lines.append(row("quiet — app CPU (%)", seconds(records, "quiet_cpu_pct"), 1))
		operations = ()
	elif benchmark == "sort-change-10k":
		clicks = [r for r in records if "kind" in r]
		for kind in dict.fromkeys(r["kind"] for r in clicks):
			subset = [r for r in clicks if r["kind"] == kind]
			lines.append(row(f"{kind} — first paint (s)", seconds(subset, "first_paint_s"), 2))
			lines.append(row(f"{kind} — settled (s)", seconds(subset, "settled_s"), 2))
		operations = ("sort-change",)
	elif benchmark == "filter-10k":
		stages = [r for r in records if "stage" in r]
		for stage in dict.fromkeys(r["stage"] for r in stages):
			subset = [r for r in stages if r["stage"] == stage]
			label = f"stage {stage} ({subset[0].get('filter', '?')})" if subset else f"stage {stage}"
			lines.append(row(f"{label} — first paint (s)", seconds(subset, "first_paint_s"), 2))
			lines.append(row(f"{label} — settled (s)", seconds(subset, "settled_s"), 2))
		counts = [r for r in records if r.get("count_ok") is not None]
		lines.append(f"\nStatus-bar count OCR matched the filtered count in {sum(1 for r in counts if r['count_ok'])} of {len(counts)} settled stages.")
		operations = ("filter-change",)
	else:
		lines.append(row("first window paint (s)", seconds(records, "first_paint_s"), 2))
		lines.append(row("Home UI visible (s)", seconds(records, "home_visible_s"), 2))
		lines.append(row("settled (s)", seconds(records, "settled_s"), 2))
		homes = [r for r in records if r.get("home_ocr_ok")]
		lines.append(f"\nHome OCR verification passed in {len(homes)} of {len([r for r in records if 'run' in r])} runs.")
		operations = tuple(sorted(op for op in traces if op.startswith("startup.")))

	for operation in operations:
		lines.append(row(f"{operation} (ms)", traces.get(operation, [])))

	summary = "\n".join(lines) + "\n"
	print(summary, flush=True)
	(output / "summary.md").write_text(summary)
	total = sum(len(values) for operation, values in traces.items() if not operation.startswith("startup.") or benchmark == "startup")
	print(f"::notice::{benchmark}: {len(records)} frame records and {total} matching trace records "
		  f"across {len(run_dirs)} runs (Xvfb, Details view)", flush=True)


METHOD_NOTES = {
	"folder-open-10k": "10,000 seeded files (`file-00000.txt`…), Details view, navigation typed into the address bar; "
					   "the clock starts at Return. Frames are ffmpeg x11grab grabs of the private display, hashed per "
					   "frame; first correct paint is the first frame whose OCR shows seeded filenames, listing settled "
					   "is the last frame change before 700 ms of stillness (held for 5 s). Trace records come from "
					   "`FILES_TRACE=1` app.log.",
	"folder-open-100k": "Same method as folder-open-10k with 100,000 seeded files and two runs.",
	"sort-change-10k": "10,000 seeded files, Details view. After the initial load settles, three header clicks are "
					   "measured to the settled repaint (700 ms stillness, held 3 s): sort option → Date modified, "
					   "option → Name, then a direction toggle on Name. The traced `sort-change` scope covers "
					   "`OrderFilesAndFoldersAsync` plus applying the result.",
	"filter-10k": "10,000 seeded files, Details view. Ctrl+Shift+F shows and focuses the filter header's text box; "
				  "four debounced filter applies are measured to the settled repaint (700 ms stillness, held 3 s): "
				  "typing `file-00` (10,000 → ~1,000 items), appending `0` twice (`file-000`, ~100 items, then "
				  "`file-0000`, ~10 items), then clearing the box (back to 10,000). Each stage's keystrokes land "
				  "inside the 250 ms filter debounce, so a stage is exactly one apply. The stage frames are "
				  "hashed below the filter header (the focused text box's caret blinks forever, so the whole "
				  "frame never settles); the traced `filter-change` scope covers one debounced apply (the "
				  "diff computation plus the UI publish).",
	"fresh-files-idle": "10,000 freshly seeded files (mtime = now), Details view. The wait after opening is only for the "
					   "first OCR-verified frame (fresh labels tick every second, so stillness only comes after the minute "
					   "boundary). Two 30 s idle windows are then measured by frame hashing, with the app process's own CPU "
					   "(utime+stime from /proc, matched by anchored cmdline so the dbus-run-session wrapper is not "
					   "sampled) alongside: churn starts at mtime+25 s at the latest (labels seconds-granular, rows "
					   "legitimately repaint each second), quiet starts at mtime+95 s and crosses the mtime+120 s minute "
					   "boundary — the steady state where nothing but the one legitimate minute flip should repaint, "
					   "and where per-second re-formatting of the whole folder would show up as CPU.",
	"startup": "Fresh launch per run; frames are hashed from a fixed baseline right after launch (+~1 s helper start, "
			   "the app-relative view is the `startup.*` traces). first window paint is the first changed frame, Home "
			   "UI visible the first frame whose OCR shows Home, settled the last change before 700 ms of stillness.",
}


def main():
	argv = sys.argv[1:]
	if len(argv) >= 2 and argv[0] == "seed":
		seed(argv[1], int(argv[2]), argv[3], len(argv) > 4 and argv[4] == "1")
		return
	if len(argv) >= 2 and argv[0] == "measure":
		mode = argv[1]
		if mode == "folder-open":
			measure_folder_open(*argv[2:])
		elif mode == "sort":
			measure_sort(*argv[2:])
		elif mode == "filter":
			measure_filter(*argv[2:])
		elif mode == "fresh-idle":
			measure_fresh_idle(*argv[2:])
		elif mode == "startup":
			measure_startup(*argv[2:])
		else:
			raise SystemExit(f"unknown measure mode: {mode}")
		return
	parser = argparse.ArgumentParser(description=__doc__)
	parser.add_argument("--benchmark", choices=(*RUNS,), required=True)
	parser.add_argument("--output", type=Path, default=Path("/tmp/files-folder-bench"))
	parser.add_argument("--runs", type=int, help="Override the default number of runs")
	parser.add_argument("--summarize", action="store_true", help="Summarise an output directory instead of running")
	args = parser.parse_args(argv)
	BENCHMARK = args.benchmark
	if args.summarize:
		summarize(args.output, args.benchmark)
		return
	failures = run_benchmark(args.benchmark, args.output, args.runs or RUNS[args.benchmark])
	summarize(args.output, args.benchmark)
	raise SystemExit(1 if failures else 0)


if __name__ == "__main__":
	main()
