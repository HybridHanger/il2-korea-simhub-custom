import socket
import struct
import time
import csv
import select
import sys

UDP_IP = "127.0.0.1"
UDP_PORT = 24321

sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
try:
    sock.bind((UDP_IP, UDP_PORT))
    print(f"Listening on UDP {UDP_PORT}...")
except OSError:
    print("Port is busy! Please close SimHub first.")
    sys.exit(1)

print("Script will run for 15 seconds. Switch to IL-2 and shoot your guns!")

data_rows = []
start_time = time.time()

try:
    while time.time() - start_time < 15:
        ready = select.select([sock], [], [], 0.1)
        if ready[0]:
            data, addr = sock.recvfrom(1024)
            if len(data) == 44:
                # 2 uints, 9 floats = 44 bytes
                magic, tick, yaw, pitch, roll, spinX, spinY, spinZ, ax, ay, az = struct.unpack('<IIfffffffff', data)
                t = time.time() - start_time
                data_rows.append([t, tick, yaw, pitch, roll, spinX, spinY, spinZ, ax, ay, az])
except KeyboardInterrupt:
    pass

with open("gunfire_telemetry.csv", "w", newline='') as f:
    writer = csv.writer(f)
    writer.writerow(["Time", "Tick", "Yaw", "Pitch", "Roll", "SpinX", "SpinY", "SpinZ", "AccX", "AccY", "AccZ"])
    writer.writerows(data_rows)

print(f"\nSaved {len(data_rows)} frames to gunfire_telemetry.csv!")
