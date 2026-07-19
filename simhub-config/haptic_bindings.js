// =============================================================================
// IL-2: Korea - SimHub Haptic Effect Binding Formulas
// =============================================================================
//
// Each section below contains a standalone JavaScript formula designed to be
// pasted into SimHub's binding/formula editor (check "Use JavaScript" mode).
//
// PROPERTY SOURCES:
//   If using the C# plugin:     IL2Korea.AccX, IL2Korea.Yaw, etc.
//   If using .simdef method:    ExternalSim.Acc_X, ExternalSim.Yaw, etc.
//
// The formulas below use the C# plugin namespace (IL2Korea.*).
// Replace "IL2Korea." with "ExternalSim." if using the .simdef approach.
//
// OUTPUT RANGE: All haptic formulas output 0-100 (percentage intensity).
// MOTION FORMULAS output degrees scaled to platform range.
// =============================================================================


// ============================================================================
// (a) ENGINE VIBRATION / VERTICAL SUSPENSION
// Source: Acc_Z (Heave) - vertical acceleration
// Target: Bass shaker vertical channel, seat rumble
//
// The heave axis contains both the constant 1G gravity component and dynamic
// forces. We subtract 9.81 to isolate dynamic forces, apply a deadzone to
// filter sensor noise, then scale to 0-100.
// ============================================================================

// --- Paste this into SimHub JavaScript formula editor ---
if (!$prop('IL2Korea.IsReceiving')) return 0; // Don't rumble if game isn't sending data

var raw = $prop('IL2Korea.AccZ');
var dynamic = Math.abs(raw - 9.81);     // Remove 1G gravity bias
var deadzone = 0.5;                      // m/s² - ignore below this threshold
var scaleFactor = 10.0;                  // Adjust: higher = less sensitive
if (dynamic < deadzone) {
    return 0;
}
var output = ((dynamic - deadzone) / scaleFactor) * 100;
return Math.min(Math.max(output, 0), 100);  // Clamp to 0-100


// ============================================================================
// (b) ACCELERATION / DECELERATION TACTILE
// Source: Acc_X (Surge) - forward/backward acceleration
// Target: Front/rear bass shakers or seat-back tactile
//
// Split into two separate channels:
//   - Acceleration (positive Acc_X) -> forward push sensation
//   - Deceleration (negative Acc_X) -> braking sensation
// ============================================================================

// --- ACCELERATION CHANNEL (forward force) ---
var surge = $prop('IL2Korea.AccX');
var scaleFactor = 5.0;                   // m/s² for full intensity
if (surge <= 0) return 0;
var output = (surge / scaleFactor) * 100;
return Math.min(Math.max(output, 0), 100);

// --- DECELERATION CHANNEL (braking force) ---
var surge = $prop('IL2Korea.AccX');
var scaleFactor = 5.0;
if (surge >= 0) return 0;
var output = (Math.abs(surge) / scaleFactor) * 100;
return Math.min(Math.max(output, 0), 100);


// ============================================================================
// (c) LATERAL G-FORCE
// Source: Acc_Y (Sway) - lateral (left/right) acceleration
// Target: Left/right bass shakers or side bolster haptics
//
// Split into left and right channels for directional feedback.
// ============================================================================

// --- LEFT LATERAL CHANNEL (leftward force, negative Acc_Y) ---
var sway = $prop('IL2Korea.AccY');
var deadzone = 0.3;                      // m/s²
var scaleFactor = 8.0;                   // m/s² for full intensity
if (sway >= -deadzone) return 0;
var magnitude = Math.abs(sway) - deadzone;
var output = (magnitude / scaleFactor) * 100;
return Math.min(Math.max(output, 0), 100);

// --- RIGHT LATERAL CHANNEL (rightward force, positive Acc_Y) ---
var sway = $prop('IL2Korea.AccY');
var deadzone = 0.3;
var scaleFactor = 8.0;
if (sway <= deadzone) return 0;
var magnitude = sway - deadzone;
var output = (magnitude / scaleFactor) * 100;
return Math.min(Math.max(output, 0), 100);


// ============================================================================
// (d) MOTION PLATFORM - ROLL AXIS
// Source: Roll (radians)
// Target: Motion platform roll actuators
//
// Converts radians to degrees and scales for typical motion platform range
// of ±30 degrees. Output is centered at 50 (level), with 0 = full left
// and 100 = full right.
// ============================================================================

var rollRad = $prop('IL2Korea.Roll');
var rollDeg = rollRad * (180.0 / Math.PI); // Convert to degrees
var platformRange = 30.0;                   // ±30° platform limit

// Scale to 0-100 range (50 = level)
var normalized = (rollDeg / platformRange) * 50 + 50;
return Math.min(Math.max(normalized, 0), 100);


// ============================================================================
// (e) MOTION PLATFORM - PITCH AXIS
// Source: Pitch (radians)
// Target: Motion platform pitch actuators
//
// Converts radians to degrees. Nose-up = value > 50, nose-down = value < 50.
// ============================================================================

var pitchRad = $prop('IL2Korea.Pitch');
var pitchDeg = pitchRad * (180.0 / Math.PI);
var platformRange = 25.0;                   // ±25° platform limit (pitch)

var normalized = (pitchDeg / platformRange) * 50 + 50;
return Math.min(Math.max(normalized, 0), 100);


// ============================================================================
// (f) MOTION PLATFORM - YAW AXIS
// Source: Yaw (radians)
// Target: Motion platform yaw actuators (traction loss / rotation table)
//
// Yaw is continuous (0 to 2π) so we use the yaw RATE (Spin_Z) instead for
// motion platforms, since absolute heading is not useful for yaw washout.
// ============================================================================

var yawRate = $prop('IL2Korea.SpinZ');
var yawRateDeg = yawRate * (180.0 / Math.PI);
var platformRange = 15.0;                   // ±15° yaw platform limit

// Scale to 0-100 (50 = no yaw rotation)
var normalized = (yawRateDeg / platformRange) * 50 + 50;
return Math.min(Math.max(normalized, 0), 100);


// ============================================================================
// (g) STALL BUFFET EFFECT
// Source: Acc_Z (Heave) high-frequency oscillation
// Target: Seat shaker / rumble motor at high frequency
//
// Approximates a high-pass filter by computing the absolute difference
// between the current and previous Acc_Z value. Large rapid changes in
// vertical acceleration indicate turbulence or aerodynamic buffet.
//
// NOTE: SimHub's JavaScript engine provides $prop() for current values.
// For delta calculation, we store the previous value using a root property.
// In practice, you may need to use a custom NCalc accumulator or plugin
// property for true frame-to-frame delta.
// ============================================================================

// Simple approach using the raw Acc_Z magnitude oscillation component
if (!$prop('IL2Korea.IsReceiving')) return 0;

var accZ = $prop('IL2Korea.AccZ');
var baseG = 9.81;                          // 1G baseline

// Buffet intensity = how far from expected G-load
// During a stall, accZ fluctuates rapidly around low values
var deviation = Math.abs(accZ - baseG);
var buffetThreshold = 3.0;                 // m/s² - onset threshold
var scaleFactor = 15.0;                    // m/s² for full intensity

if (deviation < buffetThreshold) return 0;
var intensity = ((deviation - buffetThreshold) / scaleFactor) * 100;
return Math.min(Math.max(intensity, 0), 100);


// ============================================================================
// (h) TOTAL G-FORCE INTENSITY (COMBINED)
// Source: All three acceleration axes
// Target: Overall intensity indicator, seat vibration master gain
//
// Calculates the total acceleration magnitude:
//   G_total = sqrt(Acc_X² + Acc_Y² + Acc_Z²)
//
// Then subtracts 1G (gravity) and normalizes to 0-100.
// At rest: ~0. Under 5G maneuver: ~100.
// ============================================================================

var ax = $prop('IL2Korea.AccX');
var ay = $prop('IL2Korea.AccY');
var az = $prop('IL2Korea.AccZ');

var totalAccel = Math.sqrt(ax * ax + ay * ay + az * az);
var gForce = totalAccel / 9.81;            // Convert to G-units

// Subtract 1G baseline, scale so 5G = 100%
var dynamicG = Math.abs(gForce - 1.0);
var maxG = 5.0;                            // G-force for 100% intensity
var output = (dynamicG / maxG) * 100;
return Math.min(Math.max(output, 0), 100);
