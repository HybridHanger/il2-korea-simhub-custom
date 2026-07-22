#!/usr/bin/env python3
"""
IL-2: Korea Telemetry UDP Diagnostic Tool
==========================================

A diagnostic utility for testing and debugging the IL-2: Korea motion telemetry
UDP stream. Supports two modes:

  SEND MODE (default):
    Sends synthetic test packets to localhost:24321, simulating IL-2: Korea
    telemetry output. Use this to verify your SimHub Custom UDP profile is
    correctly parsing incoming data.

  LISTEN MODE (--listen):
    Listens on port 24321 for incoming packets from IL-2: Korea and decodes
    them in real-time. Use this to verify the game is actually sending data
    and to inspect raw telemetry values.

Usage:
    python packet_test.py              # Send test packets
    python packet_test.py --listen     # Listen for game packets
    python packet_test.py --send -n 5  # Send 5 test packets
    python packet_test.py --listen -t 30  # Listen for 30 seconds

Packet Format (44 bytes, Little-Endian):
    Offset  Size  Type    Name       Description
    ------  ----  ------  ---------  ----------------------------------
      0      4    uint32  Packet_ID  Header magic (0x494C0100)
      4      4    uint32  Tick       Frame counter (1/50 sec units)
      8      4    float   Yaw        Heading (radians)
     12      4    float   Pitch      Pitch angle (radians)
     16      4    float   Roll       Bank angle (radians)
     20      4    float   Spin_X     Roll rate (rad/s)
     24      4    float   Spin_Y     Pitch rate (rad/s)
     28      4    float   Spin_Z     Yaw rate (rad/s)
     32      4    float   Acc_X      Reported surge component
     36      4    float   Acc_Y      Reported sway component
     40      4    float   Acc_Z      Reported heave component
"""

import argparse
import math
import signal
import socket
import struct
import sys
import time

# =============================================================================
# Constants
# =============================================================================

# Packet header magic: 0x494C0100 = "IL" + version 1.0
PACKET_HEADER_MAGIC = 0x494C0100

# Default UDP port (must match startup.cfg and SimHub profile)
DEFAULT_PORT = 24321

# Default target address for sending
DEFAULT_HOST = "127.0.0.1"

# Packet struct format: Little-Endian, 2x uint32 + 9x float = 44 bytes
# '<' = Little-Endian
# 'I' = unsigned 32-bit integer (uint32)
# 'f' = 32-bit float (IEEE 754 single precision)
PACKET_FORMAT = "<II9f"
PACKET_SIZE = struct.calcsize(PACKET_FORMAT)  # 44 bytes

# Field names for pretty-printing
FIELD_NAMES = [
    "Packet_ID", "Tick",
    "Yaw", "Pitch", "Roll",
    "Spin_X", "Spin_Y", "Spin_Z",
    "Acc_X", "Acc_Y", "Acc_Z",
]

FIELD_UNITS = [
    "hex", "ticks",
    "rad", "rad", "rad",
    "rad/s", "rad/s", "rad/s",
    "game units", "game units", "game units",
]

# =============================================================================
# Packet Construction
# =============================================================================

def build_test_packet(tick: int, time_seconds: float) -> bytes:
    """
    Construct a synthetic 44-byte IL-2: Korea telemetry packet.

    Generates smoothly varying sinusoidal values to simulate realistic
    aircraft motion for testing SimHub integration.

    Args:
        tick: Frame counter value (increments by 1 each frame)
        time_seconds: Elapsed time in seconds (for smooth oscillation)

    Returns:
        44-byte packed binary packet in Little-Endian format
    """
    # Simulate gentle flight maneuvers with sinusoidal motion
    yaw   = math.fmod(time_seconds * 0.1, 2 * math.pi)       # Slow heading change
    pitch = math.sin(time_seconds * 0.5) * 0.15               # ±8.6° gentle pitch
    roll  = math.sin(time_seconds * 0.3) * 0.35               # ±20° gentle banking

    # Angular velocities (derivatives of orientation)
    spin_x = math.cos(time_seconds * 0.3) * 0.35 * 0.3         # Roll rate
    spin_y = math.cos(time_seconds * 0.5) * 0.15 * 0.5         # Pitch rate
    spin_z = 0.1                                                # Constant yaw rate

    # Accelerations (body-frame)
    acc_x = math.sin(time_seconds * 0.7) * 2.0                # nominal surge component
    acc_y = math.sin(time_seconds * 0.3) * 1.5                # nominal sway component
    # Do not impose a gravity baseline: the game's acceleration-field contract
    # is still being calibrated and recorded captures do not sit near +9.81.
    acc_z = math.sin(time_seconds * 1.0) * 3.0                 # nominal heave component

    return struct.pack(
        PACKET_FORMAT,
        PACKET_HEADER_MAGIC,
        tick,
        yaw, pitch, roll,
        spin_x, spin_y, spin_z,
        acc_x, acc_y, acc_z,
    )


def decode_packet(data: bytes) -> dict:
    """
    Decode a raw 44-byte IL-2 telemetry packet into a dictionary.

    Args:
        data: Raw bytes from UDP datagram (must be >= 44 bytes)

    Returns:
        Dictionary with field names as keys and parsed values

    Raises:
        struct.error: If the packet is too small or malformed
    """
    values = struct.unpack(PACKET_FORMAT, data[:PACKET_SIZE])
    return dict(zip(FIELD_NAMES, values))


def format_packet(fields: dict) -> str:
    """
    Format a decoded packet dictionary into a human-readable string.

    Args:
        fields: Dictionary from decode_packet()

    Returns:
        Multi-line formatted string with field names, values, and units
    """
    lines = []
    for name, unit in zip(FIELD_NAMES, FIELD_UNITS):
        value = fields[name]
        if name == "Packet_ID":
            lines.append(f"  {name:>12s}: 0x{value:08X}  ({unit})")
        elif unit == "ticks":
            lines.append(f"  {name:>12s}: {value:>10d}  ({unit})")
        elif unit == "rad":
            degrees = math.degrees(value)
            lines.append(f"  {name:>12s}: {value:>10.4f}  ({degrees:>8.2f}°)")
        else:
            lines.append(f"  {name:>12s}: {value:>10.4f}  ({unit})")
    return "\n".join(lines)


# =============================================================================
# Send Mode
# =============================================================================

def send_mode(host: str, port: int, count: int, interval: float):
    """
    Send synthetic test packets to SimHub.

    Args:
        host: Target IP address
        port: Target UDP port
        count: Number of packets to send (0 = infinite)
        interval: Delay between packets in seconds
    """
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)

    print(f"╔══════════════════════════════════════════════════════════════╗")
    print(f"║  IL-2: Korea Telemetry Test - SEND MODE                    ║")
    print(f"╠══════════════════════════════════════════════════════════════╣")
    print(f"║  Target:    {host}:{port:<39}║")
    print(f"║  Packets:   {'infinite' if count == 0 else str(count):<39}║")
    print(f"║  Interval:  {interval:.3f}s ({1/interval:.1f} Hz){' ' * (32 - len(f'{interval:.3f}s ({1/interval:.1f} Hz)'))}║")
    print(f"║  Pkt Size:  {PACKET_SIZE} bytes{' ' * (38 - len(f'{PACKET_SIZE} bytes'))}║")
    print(f"╠══════════════════════════════════════════════════════════════╣")
    print(f"║  Press Ctrl+C to stop                                      ║")
    print(f"╚══════════════════════════════════════════════════════════════╝")
    print()

    tick = 0
    start_time = time.monotonic()
    sent = 0

    try:
        while count == 0 or sent < count:
            elapsed = time.monotonic() - start_time
            packet = build_test_packet(tick, elapsed)
            sock.sendto(packet, (host, port))
            sent += 1

            # Decode and display what we sent
            fields = decode_packet(packet)
            print(f"[Packet #{sent:>6d} | t={elapsed:>8.3f}s]")
            print(format_packet(fields))
            print()

            tick += 1
            time.sleep(interval)

    except KeyboardInterrupt:
        print(f"\n--- Stopped after sending {sent} packets ---")
    finally:
        sock.close()


# =============================================================================
# Listen Mode
# =============================================================================

def listen_mode(port: int, timeout: float):
    """
    Listen for incoming IL-2: Korea telemetry packets and decode them.

    Args:
        port: UDP port to listen on
        timeout: Maximum listen duration in seconds (0 = infinite)
    """
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    sock.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    sock.bind(("0.0.0.0", port))
    sock.settimeout(2.0)  # 2-second receive timeout for clean shutdown

    print(f"╔══════════════════════════════════════════════════════════════╗")
    print(f"║  IL-2: Korea Telemetry Test - LISTEN MODE                  ║")
    print(f"╠══════════════════════════════════════════════════════════════╣")
    print(f"║  Listening: 0.0.0.0:{port:<39}║")
    print(f"║  Timeout:   {'infinite' if timeout == 0 else f'{timeout:.0f}s':<39}║")
    print(f"║  Expected:  Header 0x{PACKET_HEADER_MAGIC:08X}, {PACKET_SIZE} bytes{' ' * 15}║")
    print(f"╠══════════════════════════════════════════════════════════════╣")
    print(f"║  Press Ctrl+C to stop                                      ║")
    print(f"╚══════════════════════════════════════════════════════════════╝")
    print()
    print("Waiting for packets...")
    print()

    received = 0
    invalid = 0
    start_time = time.monotonic()

    try:
        while True:
            # Check timeout
            if timeout > 0 and (time.monotonic() - start_time) > timeout:
                print(f"\n--- Timeout reached ({timeout:.0f}s) ---")
                break

            try:
                data, addr = sock.recvfrom(4096)
            except socket.timeout:
                continue

            received += 1
            elapsed = time.monotonic() - start_time

            # Size check
            if len(data) < PACKET_SIZE:
                invalid += 1
                print(f"[#{received:>6d} | {addr[0]}:{addr[1]} | t={elapsed:.3f}s] "
                      f"⚠ UNDERSIZED: {len(data)} bytes (expected >= {PACKET_SIZE})")
                continue

            # Decode the packet
            try:
                fields = decode_packet(data)
            except struct.error as e:
                invalid += 1
                print(f"[#{received:>6d} | {addr[0]}:{addr[1]} | t={elapsed:.3f}s] "
                      f"⚠ DECODE ERROR: {e}")
                continue

            # Validate header
            if fields["Packet_ID"] != PACKET_HEADER_MAGIC:
                invalid += 1
                print(f"[#{received:>6d} | {addr[0]}:{addr[1]} | t={elapsed:.3f}s] "
                      f"⚠ BAD HEADER: 0x{fields['Packet_ID']:08X} "
                      f"(expected 0x{PACKET_HEADER_MAGIC:08X})")
                continue

            # Valid packet - display it
            print(f"[#{received:>6d} | {addr[0]}:{addr[1]} | t={elapsed:.3f}s | "
                  f"size={len(data)}B]")
            print(format_packet(fields))

            # Show extra bytes if packet is larger than expected
            if len(data) > PACKET_SIZE:
                extra = len(data) - PACKET_SIZE
                print(f"  {'(extra)':>12s}: +{extra} bytes beyond expected {PACKET_SIZE}")
                print(f"  {'(hex tail)':>12s}: {data[PACKET_SIZE:PACKET_SIZE+32].hex(' ')}")

            print()

    except KeyboardInterrupt:
        print(f"\n--- Stopped ---")
    finally:
        elapsed = time.monotonic() - start_time
        print(f"--- {received} packets received ({invalid} invalid) "
              f"in {elapsed:.1f}s ---")
        if received - invalid > 0 and elapsed > 0:
            rate = (received - invalid) / elapsed
            print(f"--- Average rate: {rate:.1f} packets/sec ---")
        sock.close()


# =============================================================================
# CLI Entry Point
# =============================================================================

def main():
    parser = argparse.ArgumentParser(
        description="IL-2: Korea Telemetry UDP Diagnostic Tool",
        formatter_class=argparse.RawDescriptionHelpFormatter,
        epilog="""
Examples:
  %(prog)s                    Send test packets at 50Hz (default)
  %(prog)s --send -n 10       Send exactly 10 test packets
  %(prog)s --send -r 25       Send at 25 Hz
  %(prog)s --listen            Listen and decode incoming packets
  %(prog)s --listen -t 60      Listen for 60 seconds then stop
  %(prog)s --listen -p 20888   Listen on a different port
        """,
    )

    # Mode selection
    mode_group = parser.add_mutually_exclusive_group()
    mode_group.add_argument(
        "--send", action="store_true", default=True,
        help="Send synthetic test packets (default mode)",
    )
    mode_group.add_argument(
        "--listen", action="store_true",
        help="Listen for incoming game packets and decode them",
    )

    # Common options
    parser.add_argument(
        "-p", "--port", type=int, default=DEFAULT_PORT,
        help=f"UDP port (default: {DEFAULT_PORT})",
    )

    # Send-mode options
    send_group = parser.add_argument_group("Send options")
    send_group.add_argument(
        "--host", default=DEFAULT_HOST,
        help=f"Target host for sending (default: {DEFAULT_HOST})",
    )
    send_group.add_argument(
        "-n", "--count", type=int, default=0,
        help="Number of packets to send (0 = infinite, default: 0)",
    )
    send_group.add_argument(
        "-r", "--rate", type=float, default=50.0,
        help="Send rate in Hz (default: 50.0)",
    )

    # Listen-mode options
    listen_group = parser.add_argument_group("Listen options")
    listen_group.add_argument(
        "-t", "--timeout", type=float, default=0,
        help="Listen timeout in seconds (0 = infinite, default: 0)",
    )

    args = parser.parse_args()

    # Handle Ctrl+C gracefully
    signal.signal(signal.SIGINT, signal.default_int_handler)

    if args.listen:
        listen_mode(port=args.port, timeout=args.timeout)
    else:
        interval = 1.0 / args.rate if args.rate > 0 else 0.02
        send_mode(host=args.host, port=args.port, count=args.count, interval=interval)


if __name__ == "__main__":
    main()

