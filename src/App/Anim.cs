using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MemGuard.UI
{
    internal enum SurfaceKind { Card, Bg, Sidebar, Surface }

    /// <summary>Implemented by custom controls that cache surface / palette colours; re-applied on theme switch.</summary>
    internal interface IThemeAware
    {
        void ApplyTheme();
    }

    internal struct SpringFloat
    {
        public float Value;
        public float Target;
        public float Velocity;

        public void Snap(float v) { Value = v; Target = v; Velocity = 0f; }
        public void MoveTo(float target) { Target = target; Animator.Kick(); }

        /// <summary>Semi-implicit spring step. Returns true while still moving.</summary>
        public bool Update(float dt, float stiffness, float damping)
        {
            if (dt <= 0f) return true;
            float a = (Target - Value) * stiffness - Velocity * damping;
            Velocity += a * dt;
            Value += Velocity * dt;
            if (Math.Abs(Target - Value) < 0.0008f && Math.Abs(Velocity) < 0.008f)
            {
                Value = Target;
                Velocity = 0f;
                return false;
            }
            return true;
        }
    }

    internal static class Ease
    {
        public static float OutCubic(float t)
        {
            if (t <= 0f) return 0f; if (t >= 1f) return 1f;
            float u = 1f - t;
            return 1f - u * u * u;
        }

        public static float InOut(float t)
        {
            if (t <= 0f) return 0f; if (t >= 1f) return 1f;
            return t * t * (3f - 2f * t);
        }
    }

    /// <summary>
    /// Shared 15ms animation driver with automatic idle sleep. Controls/pages call Kick() while their
    /// springs are moving; once nothing has asked for frames for ~0.6s the timer stops completely, so an
    /// idle window burns no animation CPU. Setting MEMGUARD_REDUCE_MOTION=1 disables motion entirely.
    /// </summary>
    internal static class Animator
    {
        public static bool Reduced;
        // SPI_GETCLIENTAREAANIMATION: read Windows' animation preference without changing it.
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, ref int pvParam, uint fWinIni);

        public static float Time;
        private static System.Windows.Forms.Timer _timer;
        private static long _lastTicks;
        private static long _keepAwakeTicks;
        private static bool _running;

        public static event Action<float> Frame;

        public static void Init()
        {
            string rm = Environment.GetEnvironmentVariable("MEMGUARD_REDUCE_MOTION");
            bool envOff = false;
            if (!string.IsNullOrEmpty(rm))
            {
                string v = rm.Trim().ToLowerInvariant();
                envOff = !(v == "0" || v == "false" || v == "off" || v == "no");
            }
            bool osOff = false;
            try
            {
                int enabled = 1;
                if (SystemParametersInfo(0x1042, 0, ref enabled, 0) && enabled == 0) osOff = true;
            }
            catch (Exception) { }
            // Respect Windows' own "show animations" preference as well as the explicit opt-out env var.
            Reduced = envOff || osOff;
        }

        public static bool Running { get { return _running; } }

        /// <summary>Keeps the driver alive for at least the next ~0.65s (starts it if needed).</summary>
        public static void Kick()
        {
            if (Reduced) return;
            long now = DateTime.UtcNow.Ticks;
            long until = now + 6500000L;
            if (until > _keepAwakeTicks) _keepAwakeTicks = until;
            if (!_running)
            {
                if (_timer == null)
                {
                    _timer = new System.Windows.Forms.Timer();
                    _timer.Interval = 15;
                    _timer.Tick += OnTick;
                }
                _lastTicks = now;
                _running = true;
                try { _timer.Start(); } catch (Exception) { }
            }
        }

        public static void Stop()
        {
            _keepAwakeTicks = 0;
            if (_timer != null) { try { _timer.Stop(); } catch (Exception) { } }
            _running = false;
        }

        public static void Dispose()
        {
            Stop();
            if (_timer != null) { try { _timer.Dispose(); } catch (Exception) { } _timer = null; }
        }

        private static void OnTick(object sender, EventArgs e)
        {
            long now = DateTime.UtcNow.Ticks;
            float dt = (float)((now - _lastTicks) / 10000000.0);
            _lastTicks = now;
            if (dt < 0f) dt = 0f;
            if (dt > 0.05f) dt = 0.05f;
            Time += dt;
            Theme.BackdropTime += dt;
            if (Theme.Pulse > 0f)
            {
                Theme.Pulse -= dt * 4.4f;
                if (Theme.Pulse < 0f) Theme.Pulse = 0f;
            }
            Action<float> frame = Frame;
            if (frame != null)
            {
                Delegate[] list = frame.GetInvocationList();
                for (int i = 0; i < list.Length; i++)
                {
                    try { ((Action<float>)list[i])(dt); } catch (Exception) { }
                }
            }
            // Auto sleep: nobody asked for more frames recently -> stop the timer completely.
            if (DateTime.UtcNow.Ticks > _keepAwakeTicks)
            {
                _running = false;
                try { _timer.Stop(); } catch (Exception) { }
            }
        }
    }
}
