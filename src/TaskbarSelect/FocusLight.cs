using System;

namespace TaskbarSelect
{
    // All distances here are DIPs. Only one pass is constructed per frame.
    internal struct FocusLightPass
    {
        readonly double lead, end, peak, taper, intensity;
        readonly FocusLightingMode mode;
        readonly bool drawing;

        internal FocusLightPass(FocusLightingMode mode, double half, double progress, double strength)
        {
            this.mode = mode;
            drawing = progress < 1 || strength > 0;
            double length = mode == FocusLightingMode.Settle ? 145 : 56;
            end = Math.Min(length, half * .45);
            peak = end * (mode == FocusLightingMode.Settle ? 17.0 / 145 : 8.0 / 56);
            taper = end - peak;
            // Ease the tips together so their peaks coincide at bottom center.
            double tip = half * progress;
            lead = tip + peak * Smooth(1 - (half - tip) / Math.Min(40, half * .3));
            intensity = drawing ? strength * Smooth(tip / Math.Min(12, half * .2)) : 0;
        }

        internal double Weight(double distance, double along)
        {
            if (mode == FocusLightingMode.Corners) return along * (.15 + .62 * intensity);
            if (!drawing) return 0;
            double behind = lead - distance;
            if (behind <= 0 || behind >= end) return 0;
            return intensity * (behind <= peak ? Smooth(behind / peak) : Smooth((end - behind) / taper));
        }

        internal static double Smooth(double t)
        { return t <= 0 ? 0 : t >= 1 ? 1 : t * t * (3 - 2 * t); }
    }
}
