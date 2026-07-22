"""Capture validated IL-2 motion packets to a calibration CSV."""

import argparse
import csv
import pathlib
import socket
import struct
import sys
import time


EXPECTED_MAGIC = 0x494C0100
PACKET = struct.Struct("<IIfffffffff")
HEADERS = [
    "Time", "Tick", "Yaw", "Pitch", "Roll", "SpinX", "SpinY", "SpinZ",
    "AccX", "AccY", "AccZ",
]


def capture(bind_address, port, duration, output):
    rows = []
    ignored = 0
    invalid = 0
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    sock.settimeout(0.25)
    try:
        sock.bind((bind_address, port))
    except OSError as error:
        sock.close()
        raise OSError(
            f"Could not bind UDP {bind_address}:{port}: {error}. Stop SimHub or any other listener first."
        ) from error

    print(f"Listening on UDP {bind_address}:{port} for {duration:.1f}s...")
    print("Start the named calibration condition now; press Ctrl+C to stop early.")
    started = time.perf_counter()
    try:
        while time.perf_counter() - started < duration:
            try:
                data, _ = sock.recvfrom(65535)
            except socket.timeout:
                continue
            if len(data) != PACKET.size:
                ignored += 1
                continue
            fields = PACKET.unpack(data)
            if fields[0] != EXPECTED_MAGIC:
                invalid += 1
                continue
            rows.append([time.perf_counter() - started, *fields[1:]])
    except KeyboardInterrupt:
        pass
    finally:
        sock.close()

    output.parent.mkdir(parents=True, exist_ok=True)
    with output.open("w", encoding="utf-8", newline="") as handle:
        writer = csv.writer(handle)
        writer.writerow(HEADERS)
        writer.writerows(rows)
    print(f"Saved {len(rows)} frames to {output} (ignored={ignored}, invalid={invalid}).")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=pathlib.Path, help="destination CSV path")
    parser.add_argument("--duration", type=float, default=30.0, help="capture seconds (default: 30)")
    parser.add_argument("--bind", default="127.0.0.1", help="bind address (default: 127.0.0.1)")
    parser.add_argument("--port", type=int, default=24321, help="UDP port (default: 24321)")
    args = parser.parse_args()
    if args.duration <= 0:
        parser.error("--duration must be greater than zero")
    try:
        capture(args.bind, args.port, args.duration, args.output.resolve())
    except OSError as error:
        sys.exit(f"ERROR: {error}")


if __name__ == "__main__":
    main()
