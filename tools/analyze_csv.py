"""Summarize an IL-2 motion capture for telemetry calibration."""

import argparse
import csv
import math
import statistics
import sys


REQUIRED_COLUMNS = {
    "Time", "Tick", "Yaw", "Pitch", "Roll",
    "SpinX", "SpinY", "SpinZ", "AccX", "AccY", "AccZ",
}


def percentile(values, probability):
    ordered = sorted(values)
    if not ordered:
        return math.nan
    position = (len(ordered) - 1) * probability
    lower = int(math.floor(position))
    upper = int(math.ceil(position))
    if lower == upper:
        return ordered[lower]
    fraction = position - lower
    return ordered[lower] * (1 - fraction) + ordered[upper] * fraction


def load_capture(path):
    with open(path, "r", encoding="utf-8", newline="") as handle:
        reader = csv.DictReader(handle)
        missing = REQUIRED_COLUMNS.difference(reader.fieldnames or [])
        if missing:
            raise ValueError(f"Missing columns: {', '.join(sorted(missing))}")
        rows = [
            {name: float(value) for name, value in row.items() if name in REQUIRED_COLUMNS}
            for row in reader
        ]
    if len(rows) < 2:
        raise ValueError("Capture must contain at least two samples.")
    return rows


def derivatives(rows, column):
    result = []
    for previous, current in zip(rows, rows[1:]):
        tick_delta = int(current["Tick"] - previous["Tick"]) & 0xFFFFFFFF
        if 0 < tick_delta <= 5:
            result.append((current[column] - previous[column]) * 50.0 / tick_delta)
    return result


def summarize(path, quiet_seconds, gun_threshold):
    rows = load_capture(path)
    duration = rows[-1]["Time"] - rows[0]["Time"]
    rate = (len(rows) - 1) / duration if duration > 0 else math.nan
    print(f"Samples: {len(rows)} over {duration:.3f}s ({rate:.2f} Hz arrival average)")

    quiet_end = rows[0]["Time"] + quiet_seconds
    quiet = [row for row in rows if row["Time"] <= quiet_end]
    print(f"Quiet calibration window: {len(quiet)} samples / {quiet_seconds:.2f}s")
    for column in ("AccX", "AccY", "AccZ", "SpinX", "SpinY", "SpinZ"):
        values = [row[column] for row in rows]
        quiet_values = [row[column] for row in quiet]
        baseline = statistics.median(quiet_values)
        deviations = [abs(value - baseline) for value in quiet_values]
        print(
            f"{column:>5}: min={min(values): .6f} median={statistics.median(values): .6f} "
            f"max={max(values): .6f} | quiet median={baseline: .6f} "
            f"abs-dev p95={percentile(deviations, .95):.6f} "
            f"p99={percentile(deviations, .99):.6f}"
        )

    jerk_x = derivatives(rows, "AccX")
    recoil_edges = [value for value in jerk_x if value < gun_threshold]
    print(
        f"JerkX: min={min(jerk_x):.3f}, max={max(jerk_x):.3f}, "
        f"edges below {gun_threshold:.1f}={len(recoil_edges)}"
    )


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("capture", help="CSV created by log_telemetry.py")
    parser.add_argument(
        "--quiet-seconds", type=float, default=3.0,
        help="initial baseline window in seconds (default: 3.0)",
    )
    parser.add_argument(
        "--gun-jerk-threshold", type=float, default=-150.0,
        help="experimental negative JerkX recoil threshold (default: -150)",
    )
    args = parser.parse_args()
    try:
        summarize(args.capture, args.quiet_seconds, args.gun_jerk_threshold)
    except (OSError, ValueError) as error:
        sys.exit(f"ERROR: {error}")


if __name__ == "__main__":
    main()
