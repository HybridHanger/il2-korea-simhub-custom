import csv

filename = r"C:\Users\mikeev\gunfire_telemetry.csv"

with open(filename, 'r') as f:
    reader = csv.DictReader(f)
    data = list(reader)
    
for i, d in enumerate(data):
    if 4.25 < float(d["Time"]) < 4.40:
        print(f"Time: {float(d['Time']):.3f}s | AccX: {float(d['AccX']):.5f} | dAx: {abs(float(data[i]['AccX']) - float(data[i-1]['AccX'])):.5f}")
