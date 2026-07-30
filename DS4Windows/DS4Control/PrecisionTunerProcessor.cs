/*
DS4Windows – Precision Tuner Processor
Ported from DS4Prada (Game_BO6_Ultimate) logic.
Applies per-tick stick manipulations to a DS4State using values
stored in PrecisionTunerSettings.
*/

using System;
using System.Numerics;
using DS4Windows;          // DS4State lives here

namespace DS4WinWPF.DS4Forms
{
    /// <summary>
    /// Stateful per-device processor.  One instance lives on ProfileEditor
    /// (or wherever settings live).  Call <see cref="ProcessState"/> every
    /// tick after MapCustom has already run.
    /// </summary>
    public class PrecisionTunerProcessor
    {
        // ── center value used by DS4Windows (Prada used 127.5f) ─────────────
        private const float CENTER = 128f;

        // ── Recoil scaling factor (Prada used 1.275) ────────────────────────
        private const float RECOIL_SCALE = 1.275f;

        // ── RS Shake (Aim Boost) state ───────────────────────────────────────
        private float _theta;
        private int   _lastPattern = -1;
        private float _patternBlend;
        private Vector2 _lastPatternVec;
        private Vector2 _curPatternVec;

        // Precomputed sin/cos lookup (720 entries = 0.5° resolution)
        private readonly float[] _sin = new float[720];
        private readonly float[] _cos = new float[720];

        // ── Frame timer ──────────────────────────────────────────────────────
        private readonly System.Diagnostics.Stopwatch _frameTimer = new();
        private double _dt = 0.016;
        private double _time;

        // ── RNG ──────────────────────────────────────────────────────────────
        private readonly Random _rnd = new();

        // ── PadoraV1 (aim assist / sticky aim) state ────────────────────────
        private Vector2 _padoraEMA;

        // ── Slide Cancel state ───────────────────────────────────────────────
        private bool  _slideCancelPrevSprintActive;
        private bool  _slideCancelPending;
        private float _slideCancelTimer;
        private float _slideCancelTapHoldTimer;
        private const float SLIDE_CANCEL_TAP_HOLD_SECONDS = 0.06f; // 60ms — long enough to register as a real press

        // ── Auto Sprint state ────────────────────────────────────────────────
        private float _sprintTimer;
        private bool  _sprintActive;

        // ── Rapid Fire state ─────────────────────────────────────────────────
        private float _rapidFireTimer;
        private bool  _rapidFireOn;

        // ── Bunny Hop state ──────────────────────────────────────────────────
        private float _bunnyHopTimer;
        private bool  _bunnyHopOn;

        // ── Hold Breath state (0 = idle, 1 = waiting to hold, 2 = holding) ──
        private int   _breathPhase;
        private float _breathTimer;

        // ── YY Macro state (0 = idle, 1 = forcing release, 2 = forcing press,
        //    3 = forcing release again before handing control back) ─────────
        private bool  _yyPrevButton;
        private int   _yyPhase;
        private float _yyTimer;

        public PrecisionTunerProcessor()
        {
            // Precompute lookup table
            for (int i = 0; i < 720; i++)
            {
                float angle = i * MathF.PI / 360f;
                _sin[i] = MathF.Sin(angle);
                _cos[i] = MathF.Cos(angle);
            }
            _frameTimer.Start();
        }

        // ════════════════════════════════════════════════════════════════════
        // Public entry point — call after MapCustom each tick
        // ════════════════════════════════════════════════════════════════════
        public void ProcessState(DS4State state, PrecisionTunerSettings s)
        {
            // ── Update delta time ────────────────────────────────────────────
            _dt = _frameTimer.Elapsed.TotalSeconds;
            if (_dt <= 0 || _dt > 0.2) _dt = 0.016;
            _time += _dt;
            _frameTimer.Restart();

            // ── Determine ADS / Fire flags ───────────────────────────────────
            bool ads  = state.L2 > 10;
            bool fire = state.R2 > 10;

            // Capture the REAL physical L3 state right here, before Auto
            // Sprint (or anything else) has a chance to write a synthetic
            // L3 = true onto this same DS4State object. Slide Cancel needs
            // the player's actual button press, fully independent of what
            // Auto Sprint does later in this same tick — these are two
            // separate settings and Slide Cancel must not be affected by
            // whether Auto Sprint happens to be enabled.
            bool realL3 = state.L3;

            // ── Hair Trigger ─────────────────────────────────────────────────
            if (s.HairTriggerEnabled)
            {
                byte thr = (byte)s.HairTriggerThreshold;
                state.L2 = (byte)(state.L2 > thr ? 255 : 0);
                state.R2 = (byte)(state.R2 > thr ? 255 : 0);
            }

            // ── RS Shake (Aim Boost) ─────────────────────────────────────────
            float rsX = state.RX;
            float rsY = state.RY;
            float lsX = state.LX;
            float lsY = state.LY;

            if (s.RSShakeEnabled && ShouldActivate(s.RSShakeActivation, ads, fire))
            {
                (float bx, float by) = GenerateAimBoost(s);
                rsX += bx;
                rsY += by;
            }

            // ── Hipfire Assist — only when NOT ads ───────────────────────────
            if (s.HipfireEnabled && !ads && s.HipfireStrength > 0)
            {
                ApplyHipfireAssist(ref rsX, ref rsY, fire, s);
            }

            // ── LS Shake (Strafe) ─────────────────────────────────────────────
            if (s.LSShakeEnabled && ShouldRecoil(s.LSShakeActivation, ads, fire))
            {
                ApplyLSShake(ref lsX, ref lsY, s);
            }

            // ── Anti-Recoil ──────────────────────────────────────────────────
            Vector2 recoil = Vector2.Zero;
            if (s.RecoilEnabled && ShouldRecoil(s.RecoilActivation, ads, fire))
            {
                recoil = GetRecoil(s);
            }

            // ── PadoraV1 (aim assist / sticky aim) ───────────────────────────
            if (s.PadoraV1Enabled && ShouldActivate(s.PadoraV1Activation, ads, fire))
            {
                ApplyPadoraV1(ref rsX, ref rsY, s);
            }

            // ── Clamp and write back ─────────────────────────────────────────
            state.RX = ClampByte(rsX + recoil.X);
            state.RY = ClampByte(rsY + recoil.Y);
            state.LX = ClampByte(lsX);
            state.LY = ClampByte(lsY);

            // ── Button-macro features (independent of stick math above) ─────
            if (s.AutoSprintEnabled)    ApplyAutoSprint(state, s);
            if (s.SlideCancelEnabled)   ApplySlideCancel(state, s, realL3);
            if (s.RapidFireEnabled)     ApplyRapidFire(state, s, ads, fire);
            if (s.BunnyHopEnabled)      ApplyBunnyHop(state, s, ads, fire);
            if (s.BreathEnabled)        ApplyHoldBreath(state, s, ads);
            if (s.YYEnabled)            ApplyYYMacro(state, s);
        }

        // ════════════════════════════════════════════════════════════════════
        // Anti-Recoil
        // ════════════════════════════════════════════════════════════════════
        private static Vector2 GetRecoil(PrecisionTunerSettings s)
        {
            return new Vector2(
                (float)s.HorizontalRecoil * RECOIL_SCALE,
                (float)s.VerticalRecoil   * RECOIL_SCALE);
        }

        // ════════════════════════════════════════════════════════════════════
        // LS Shake
        // ════════════════════════════════════════════════════════════════════
        private void ApplyLSShake(ref float lsX, ref float lsY, PrecisionTunerSettings s)
        {
            float mag = (float)(s.LSShakeStrength * s.LSShakeRadius);
            if (mag < 0.1f) return;

            float dx, dy;
            switch (s.LSShakePattern)
            {
                case 0: // Micro Jitter
                    dx = ((float)_rnd.NextDouble() - 0.5f) * 2f * mag;
                    dy = ((float)_rnd.NextDouble() - 0.5f) * 2f * mag;
                    break;
                default: // Horizontal sine
                    dx = MathF.Sin((float)_time * (float)s.LSShakeSpeed) * mag;
                    dy = MathF.Cos((float)_time * (float)s.LSShakeSpeed * 0.7f) * mag * 0.3f;
                    break;
            }
            lsX += dx;
            lsY += dy;
        }

        // ════════════════════════════════════════════════════════════════════
        // Hipfire Assist
        // ════════════════════════════════════════════════════════════════════
        private void ApplyHipfireAssist(ref float rsX, ref float rsY, bool fire, PrecisionTunerSettings s)
        {
            float str = fire
                ? (float)s.HipfireStrength
                : (float)s.HipfireStrength * 0.6f;
            if (str < 0.1f) return;

            float dx = 0f, dy = 0f;
            float spd = (float)s.HipfireSpeed;

            switch (s.HipfirePattern)
            {
                case 0: // Micro Jitter
                    dx = ((float)_rnd.NextDouble() - 0.5f) * 2f * str;
                    dy = ((float)_rnd.NextDouble() - 0.5f) * 2f * str;
                    break;
                case 1: // Small Circle
                    dx = MathF.Cos((float)(_time * spd * 2.0 * Math.PI)) * str;
                    dy = MathF.Sin((float)(_time * spd * 2.0 * Math.PI)) * str;
                    break;
                case 2: // Horizontal Sweep
                    dx = MathF.Sin((float)_time * spd * 2f * MathF.PI) * str;
                    dy = MathF.Sin((float)_time * spd * 5f * MathF.PI) * str * 0.3f;
                    break;
                case 3: // Adaptive Box
                {
                    float t = (float)(_time * spd % 4.0);
                    if      (t < 1f) { dx = str * t;       dy = -str * 0.5f; }
                    else if (t < 2f) { dx = str;            dy = str * (t - 1f) - str * 0.5f; }
                    else if (t < 3f) { dx = str * (3f - t); dy = str * 0.5f; }
                    else             { dx = 0f;              dy = str * (4f - t) - str * 0.5f; }
                    break;
                }
                case 4: // Recoil Compensator
                    dx = ((float)_rnd.NextDouble() - 0.5f) * str;
                    dy = -str * 0.5f - (float)_rnd.NextDouble() * str * 0.5f;
                    break;
                default: // Blend
                {
                    float cx = MathF.Cos((float)(_time * spd * 2.0 * Math.PI)) * str * 0.5f;
                    float cy = MathF.Sin((float)(_time * spd * 2.0 * Math.PI)) * str * 0.5f;
                    float rx = ((float)_rnd.NextDouble() - 0.5f) * str;
                    float ry = ((float)_rnd.NextDouble() - 0.5f) * str;
                    dx = (cx + rx) * 0.5f;
                    dy = (cy + ry) * 0.5f;
                    break;
                }
            }
            rsX += dx;
            rsY += dy;
        }

        // ════════════════════════════════════════════════════════════════════
        // RS Shake / Aim Boost  (12 patterns)
        // ════════════════════════════════════════════════════════════════════
        private (float x, float y) GenerateAimBoost(PrecisionTunerSettings s)
        {
            int pattern = s.RSShakePattern;

            if (pattern != _lastPattern)
            {
                _patternBlend   = 0f;
                _lastPattern    = pattern;
                _lastPatternVec = _curPatternVec;
            }

            float spd  = (float)s.RSShakeSpeed;
            float spd2 = 2f + MathF.Max(0f, spd - 5f) * 1.04f;
            _theta += MathF.PI * 2f * spd2 * (float)_dt;
            if (_theta > MathF.PI * 2f) _theta -= MathF.PI * 2f;

            float t3   = _theta / (MathF.PI * 2f);
            int   idx  = (int)(t3 * 720f) % 720;
            float sinV = _sin[idx];
            float cosV = _cos[idx];

            float nx = 0f, ny = 0f;

            switch (pattern)
            {
                case 0:  nx = cosV;              ny = sinV;              break; // Circular
                case 1:  nx = cosV * 1.5f;       ny = sinV * 0.7f;      break; // Ellipse
                case 2:
                {
                    float r2 = 0.4f + 0.6f * t3;
                    nx = cosV * r2; ny = sinV * r2;                      break; // Spiral
                }
                case 3:  nx = MathF.Sign(cosV) * 0.9f; ny = MathF.Sign(sinV) * 0.9f; break; // Square
                case 4:  nx = (float)(_rnd.NextDouble() * 2 - 1);
                         ny = (float)(_rnd.NextDouble() * 2 - 1);        break; // Random
                case 5:  nx = sinV; ny = sinV * cosV;                    break; // Figure-8
                case 6:  nx = cosV; ny = sinV * cosV;                    break; // Infinity
                case 7:
                {
                    float r7 = 0.7f + 0.3f * sinV;
                    nx = cosV * r7; ny = sinV * r7;                      break; // Pulse
                }
                case 8:
                {
                    float r8 = 1f + 0.3f * _sin[idx * 2 % 720];
                    nx = cosV * r8; ny = sinV * r8 * 0.6f;              break; // Eclipse
                }
                case 9:
                    nx = cosV + 0.3f * _cos[idx * 3 % 720];
                    ny = sinV + 0.3f * _sin[idx * 3 % 720];             break; // Helix
                case 10: nx = t3 * 2f - 1f; ny = sinV * 0.5f;          break; // Wave
                default:
                    nx = MathF.Sign(sinV) * (1f - MathF.Abs(cosV));
                    ny = MathF.Sign(cosV) * (1f - MathF.Abs(sinV));     break; // Diamond
            }

            // Normalise
            float len = MathF.Sqrt(nx * nx + ny * ny);
            if (len > 0.001f) { nx /= len; ny /= len; }

            // Add micro noise
            nx += ((float)_rnd.NextDouble() - 0.5f) * 0.08f;
            ny += ((float)_rnd.NextDouble() - 0.5f) * 0.08f;

            // Scale by radius × strength
            float rad = (float)s.RSShakeRadius;
            float str = (float)s.RSShakeStrength;
            nx *= rad * str;
            ny *= rad * str;

            // Blend from old pattern
            if (_patternBlend < 1f)
            {
                _patternBlend = MathF.Min(1f, _patternBlend + (float)_dt * 3f);
                nx = _lastPatternVec.X + (nx - _lastPatternVec.X) * _patternBlend;
                ny = _lastPatternVec.Y + (ny - _lastPatternVec.Y) * _patternBlend;
            }

            _curPatternVec = new Vector2(nx, ny);
            return (nx, ny);
        }

        // ════════════════════════════════════════════════════════════════════
        // PadoraV1 — aim assist / sticky aim
        //
        // No target-detection is possible at this level (this operates on
        // raw controller signal, not screen pixels), so this implements the
        // signal-level equivalent of "aim assist" tools in this class:
        // smoothing out the RS stick's effective position (higher
        // AimAssistSmoothness = more inertia = quick flicks settle in more
        // gently) and pulling the raw input toward that smoothed value by
        // StickyAimStrength (the "sticky" feel), then scaling the whole
        // result by AimAssistMultiplier for overall assist intensity.
        // ════════════════════════════════════════════════════════════════════
        private void ApplyPadoraV1(ref float rsX, ref float rsY, PrecisionTunerSettings s)
        {
            float dx = rsX - CENTER;
            float dy = rsY - CENTER;

            float sm = MathF.Min(0.99f, MathF.Max(0f, (float)s.AimAssistSmoothness));
            _padoraEMA.X = _padoraEMA.X * sm + dx * (1f - sm);
            _padoraEMA.Y = _padoraEMA.Y * sm + dy * (1f - sm);

            // StickyAimStrength ranges 0.1-3.0 in the UI; normalize to a
            // 0..1-ish blend weight so it behaves as "how much of the
            // smoothing to actually apply" rather than overshooting wildly.
            float stick = MathF.Min(1f, (float)s.StickyAimStrength / 3f);
            float outX = dx + (_padoraEMA.X - dx) * stick;
            float outY = dy + (_padoraEMA.Y - dy) * stick;

            rsX = CENTER + outX * (float)s.AimAssistMultiplier;
            rsY = CENTER + outY * (float)s.AimAssistMultiplier;
        }

        // ════════════════════════════════════════════════════════════════════
        // Slide Cancel — auto-taps the configured button (Circle/R3) a short
        // delay after the player presses Cross (jump), which is the standard
        // input pattern for canceling a slide's end-lag in most shooters.
        // ════════════════════════════════════════════════════════════════════
        // Slide Cancel triggers off the PLAYER'S actual physical L3 press and
        // release — fully independent of Auto Sprint. Auto Sprint and Slide
        // Cancel are two separate settings; Slide Cancel does not care
        // whether Auto Sprint is enabled or what it's doing to the output
        // state. We read the real controller input directly.
        //
        // Second bug fixed here: the injected button press was only being
        // set true for a single process tick, then immediately overwritten
        // back to the real controller's Circle/R3 state on the very next
        // tick (DS4State is rebuilt fresh from the physical controller every
        // poll). At typical 250Hz+ polling that's a sub-4ms blip — far too
        // short for a game (or even Gamepad Viewer) to reliably register as
        // a real press. Now the injected press is held for a fixed duration
        // (60ms) across multiple ticks so it's actually visible as a press.
        private void ApplySlideCancel(DS4State state, PrecisionTunerSettings s, bool realL3)
        {
            bool sprintEndedThisTick = !realL3 && _slideCancelPrevSprintActive;
            _slideCancelPrevSprintActive = realL3;

            if (sprintEndedThisTick)
            {
                _slideCancelPending = true;
                _slideCancelTimer = (float)s.SlideCancelDelay;
            }

            if (_slideCancelPending)
            {
                _slideCancelTimer -= (float)_dt;
                if (_slideCancelTimer <= 0f)
                {
                    _slideCancelPending = false;
                    _slideCancelTapHoldTimer = SLIDE_CANCEL_TAP_HOLD_SECONDS;
                }
            }

            // Hold the injected press across multiple ticks so it's long
            // enough for games/viewers to actually register it, instead of
            // a single-tick blip that gets overwritten immediately.
            if (_slideCancelTapHoldTimer > 0f)
            {
                if (s.SlideCancelButton == 1) state.R3 = true;
                else state.Circle = true;

                _slideCancelTapHoldTimer -= (float)_dt;
            }
        }

        // ════════════════════════════════════════════════════════════════════
        // Auto Sprint — holds L3 (the common sprint-hold button) once the
        // left stick has been pushed in the configured direction for longer
        // than SprintDelay, so the player doesn't have to manually hold L3
        // in games that use hold-to-sprint.
        // ════════════════════════════════════════════════════════════════════
        private void ApplyAutoSprint(DS4State state, PrecisionTunerSettings s)
        {
            const float threshold = 40f; // how far off-center counts as "pushed"
            float dy = state.LY - CENTER;

            bool movingRightDirection = s.SprintDirection switch
            {
                0 => dy < -threshold,                        // Forward only
                1 => dy > threshold,                         // Backward only
                2 => MathF.Abs(dy) > threshold,               // Both directions
                _ => false,
            };

            if (movingRightDirection)
            {
                _sprintTimer += (float)_dt;
                if (_sprintTimer * 1000f >= (float)s.SprintDelay)
                {
                    _sprintActive = true;
                }
            }
            else
            {
                _sprintTimer = 0f;
                _sprintActive = false;
            }

            if (_sprintActive)
            {
                state.L3 = true;
            }
        }

        // ════════════════════════════════════════════════════════════════════
        // Rapid Fire — pulses R2 on/off while the player holds it down (and
        // the activation condition is met), faster than a human can
        // physically pull the trigger, for semi-auto weapons.
        // ════════════════════════════════════════════════════════════════════
        private void ApplyRapidFire(DS4State state, PrecisionTunerSettings s, bool ads, bool fire)
        {
            if (!fire || !ShouldRecoil(s.RapidFireActivation, ads, fire))
            {
                _rapidFireTimer = 0f;
                _rapidFireOn = false;
                return;
            }

            _rapidFireTimer += (float)_dt;
            float interval = (float)s.RapidFireDelay / 1000f;
            if (_rapidFireTimer >= interval)
            {
                _rapidFireTimer -= interval;
                _rapidFireOn = !_rapidFireOn;
            }

            state.R2Btn = _rapidFireOn;
            state.R2 = _rapidFireOn ? (byte)255 : (byte)0;
        }

        // ════════════════════════════════════════════════════════════════════
        // Bunny Hop — auto-repeats Cross (jump) while the trigger condition
        // holds, so the player doesn't have to mash jump to chain hops.
        // Activation 0 = while the player is already holding Cross
        // themselves, 1 = while ADS, 2 = while ADS+Fire (matches the other
        // features' activation conventions).
        // ════════════════════════════════════════════════════════════════════
        private void ApplyBunnyHop(DS4State state, PrecisionTunerSettings s, bool ads, bool fire)
        {
            bool active = s.BunnyHopActivation switch
            {
                0 => state.Cross,
                1 => ads,
                2 => ads && fire,
                _ => false,
            };

            if (!active)
            {
                _bunnyHopTimer = 0f;
                _bunnyHopOn = false;
                return;
            }

            _bunnyHopTimer += (float)_dt;
            float interval = (float)s.BunnyHopDelay / 1000f;
            if (_bunnyHopTimer >= interval)
            {
                _bunnyHopTimer -= interval;
                _bunnyHopOn = !_bunnyHopOn;
            }

            state.Cross = _bunnyHopOn;
        }

        // ════════════════════════════════════════════════════════════════════
        // Hold Breath — auto-holds R3 (RS click, the common "hold breath"
        // button for steadying sniper sway) BreathDelay after ADS starts, for
        // BreathDuration, then cycles again while still ADS'd.
        // ════════════════════════════════════════════════════════════════════
        private void ApplyHoldBreath(DS4State state, PrecisionTunerSettings s, bool ads)
        {
            if (!ads)
            {
                _breathPhase = 0;
                _breathTimer = 0f;
                return;
            }

            _breathTimer += (float)_dt * 1000f; // work in ms to match the settings' units

            switch (_breathPhase)
            {
                case 0: // just started ADS - begin the delay countdown
                    _breathPhase = 1;
                    _breathTimer = 0f;
                    break;
                case 1: // waiting to start holding breath
                    if (_breathTimer >= (float)s.BreathDelay)
                    {
                        _breathPhase = 2;
                        _breathTimer = 0f;
                    }
                    break;
                case 2: // holding breath
                    state.R3 = true;
                    if (_breathTimer >= (float)s.BreathDuration)
                    {
                        _breathPhase = 1; // still ADS'd - cycle again
                        _breathTimer = 0f;
                    }
                    break;
            }
        }

        // ════════════════════════════════════════════════════════════════════
        // YY Macro — the classic COD "double-tap Y to fast-swap weapons"
        // trick. Detects a fresh press of the configured button and forces
        // a scripted release→press→release sequence (YYDelayMs between each
        // phase) on top of it, faking the second tap the player didn't
        // physically do.
        // ════════════════════════════════════════════════════════════════════
        private void ApplyYYMacro(DS4State state, PrecisionTunerSettings s)
        {
            bool buttonNow = s.YYButton switch
            {
                1 => state.L3,
                2 => state.R3,
                _ => state.Triangle, // Y / Triangle
            };

            if (buttonNow && !_yyPrevButton && _yyPhase == 0)
            {
                _yyPhase = 1;
                _yyTimer = 0f;
            }
            _yyPrevButton = buttonNow;

            if (_yyPhase == 0) return;

            float interval = (float)s.YYDelayMs / 1000f;
            _yyTimer += (float)_dt;

            bool forcedValue;
            switch (_yyPhase)
            {
                case 1: forcedValue = false; break; // force-release
                case 2: forcedValue = true;  break; // force-press (the faked second tap)
                default: forcedValue = false; break; // force-release again, then hand back control
            }

            switch (s.YYButton)
            {
                case 1: state.L3 = forcedValue; break;
                case 2: state.R3 = forcedValue; break;
                default: state.Triangle = forcedValue; break;
            }

            if (_yyTimer >= interval)
            {
                _yyTimer = 0f;
                _yyPhase++;
                if (_yyPhase > 3) _yyPhase = 0; // macro complete, hand control back to the player
            }
        }

        // ════════════════════════════════════════════════════════════════════
        // Activation helpers
        // ════════════════════════════════════════════════════════════════════
        // Activation modes: 0 = Always, 1 = ADS, 2 = ADS+Fire
        private static bool ShouldActivate(int mode, bool ads, bool fire)
            => mode switch { 0 => true, 1 => ads, 2 => ads && fire, _ => false };

        // Recoil/LS shake modes: 0 = ADS, 1 = ADS+Fire
        private static bool ShouldRecoil(int mode, bool ads, bool fire)
            => mode switch { 0 => ads, 1 => ads && fire, _ => false };

        // ════════════════════════════════════════════════════════════════════
        // Util
        // ════════════════════════════════════════════════════════════════════
        private static byte ClampByte(float v)
            => v < 0f ? (byte)0 : v > 255f ? (byte)255 : (byte)v;
    }
}
