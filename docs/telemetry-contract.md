# Telemetry contract and calibration status

## Confirmed motion packet framing

The plugin accepts only 44-byte little-endian motion packets with header
`0x494C0100`. The packet contains a 50 Hz source tick followed by orientation,
angular-rate, and three acceleration fields. Other datagrams are counted in
`IgnoredDatagrams` instead of being decoded as the prefix of a motion packet.
`DroppedSourceFrames` counts gaps within the accepted derivative window, while
`SampleIntervalMs` shows the source-tick interval used for each derivative.

The separately configured `telemetrydevice` stream shares the UDP port but is
not decoded yet. Its extended fields are a future source for RPM, airspeed,
angle of attack, and weapon state after its framing has been captured and
validated.

## Acceleration semantics are not yet confirmed

The field offsets and repeatability are confirmed, but the physical units,
gravity inclusion, and final sign convention are not. The available gunfire
capture does not have an `AccZ` baseline near `+9.81`, so tactile processing
must not subtract a fixed gravity constant.

The plugin therefore exposes two groups of properties:

- Raw properties (`Acc*`, `Spin*`, and orientation) preserve the game values.
- Derived properties use only source-tick differences and adaptive baselines:
  `Jerk*`, `AngularAccel*`, `DynamicAcc*`, `DynamicSpin*`,
  `AccVibrationRms`, and `AngularVibrationRms`.

`Dynamic*` values remove changes slower than approximately 0.75 Hz. Vibration
RMS values use a 5 Hz high-pass residual and a 150 ms, time-based RMS envelope.
They are intended as tactile features, not motion-platform commands.

The 44-byte packet does not provide engine RPM or throttle, so engine amplitude
must not be inferred from acceleration. The installer maps IL-2's configured
all-engine throttle axis to SimHub's controller property and uses only that axis
for `Engine Vibration`. `AccVibrationRms` feeds the separate `Airframe Buffet`
effect. If no throttle axis is available, Engine Vibration uses a modest
receiving-only constant rather than reacting to flight-control motion.

## Calibration capture matrix

Record each state separately at `decimation = 1` and include a short verbal or
written timestamp marker:

1. Aircraft stationary, engine off.
2. Aircraft stationary at idle, cruise RPM, and maximum power.
3. Straight-and-level unaccelerated flight.
4. Positive- and negative-G maneuvers with known cockpit indications.
5. Constant-rate roll, pitch, and yaw inputs in smooth air.
6. Turbulence without deliberate control motion.
7. Stall approach, buffet onset, developed stall, and recovery.
8. Taxi, takeoff roll, touchdown, and hard landing.
9. Each weapon fired individually, combined, and with empty ammunition.

Deadzone candidates should come from the 99th percentile of the appropriate
quiet-state residual. Thresholds should then be checked against every other
capture to measure false activation and cross-talk.

## Motion-platform boundary

Motion integrations should consume validated raw telemetry through a
platform-specific motion cueing controller. Required stages include scaling,
high-pass onset cues, low-pass tilt coordination, washout, actuator-position
and velocity limits, neutral return, and independent emergency-stop handling.
The ShakeIt 0-100 formulas are designed only for four tactile transducers.
