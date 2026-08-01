# Telemetry contract and calibration status

## Confirmed motion packet framing

The plugin accepts only 44-byte little-endian motion packets with header
`0x494C0100`. The packet contains a 50 Hz source tick followed by orientation,
angular-rate, and three acceleration fields. Other datagrams are counted in
`IgnoredDatagrams` instead of being decoded as the prefix of a motion packet.
`DroppedSourceFrames` counts gaps within the accepted derivative window, while
`SampleIntervalMs` shows the source-tick interval used for each derivative.

## Confirmed telemetry packet framing

The separately configured `telemetrydevice` stream shares the UDP port and is
decoded according to IL-2's `Il2_TeleOutput` revision 1.2 specification. Its
packet ID is `0x54000101`; a declared packet size and indicator/event counts
bound every variable-length section. Malformed sizes, counts, unknown
truncation, and non-finite engine values are rejected and counted in
`InvalidTelemetryPackets`.

The plugin currently publishes these documented engine indicators:

- `EngineRpmAverage` and `EngineRpmMax` from indicator 0 (`ENG_RPM`).
- `EngineShakeFrequency` from indicator 2 (`ENG_SHAKE_FRQ`).
- `EngineShakeAmplitude` from indicator 3 (`ENG_SHAKE_AMP`, documented range
  0–1).
- `EngineCount`, `TelemetryTick`, and `IsTelemetryReceiving` for state and
  diagnostics.

Multiple-engine amplitudes are combined by root-sum-square and clamped to the
documented 0–1 range, while frequency takes the highest active value. A running
engine therefore keeps its full contribution when another engine has stopped.
Missing indicators clear immediately, and the entire telemetry state clears
after a two-second stream timeout, so stale values cannot leave a transducer
running. The documented `GUN_FIRE` event raises `GunFired` and increments the
cumulative `GunFireEvents` diagnostic. `GunFired_Inferred` remains as a
backward-compatible alias.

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

The 44-byte motion packet does not provide engine state, so engine amplitude is
not inferred from acceleration. Live testing found that the tested aircraft
initially reported zero RPM and a nearly constant shake amplitude (0.005)
across throttle changes, but a later live session confirmed usable RPM and also
showed that shake amplitude remained nonzero after fuel cutoff. The installed
`Engine Vibration` formula therefore uses the configured all-engine throttle
axis for commanded intensity and learns whether the current session has ever
produced any positive RPM above a small floating-point noise floor. No physical
RPM unit or minimum-idle assumption is made. Once observed, a square-root
envelope of current RPM versus the session's peak RPM fades vibration during
spool-down and reaches zero with the engine stopped. The shake deadzone remains
the compatibility gate for aircraft without RPM. If the throttle binding cannot
be resolved, the base profile uses a smooth amplitude-only fallback.
`AccVibrationRms` feeds the separate `Airframe Buffet` effect, so
control-induced motion cannot modulate the engine effect.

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
