using System;
using System.Drawing;
using System.Linq;

namespace TaskbarSelect
{
    internal static class FocusLightTests
    {
        internal static void Run(Action<bool, string> check)
        {
            var clock = new FocusIndicatorSurface.FlowClock();
            var motion = new FocusIndicatorMotion(() => true);
            clock.Show(340, .625);
            check(clock.Sample(340, FocusLightingMode.EnergyFlow, true) == .625 && clock.Active,
                "Energy flow adopts the existing thumbnail phase");
            check(clock.Sample(940, FocusLightingMode.EnergyFlow, true) == .725 &&
                clock.Sample(300, FocusLightingMode.EnergyFlow, true) == .725, "A stale timestamp cannot rewind Energy flow");
            check(clock.Sample(1000, FocusLightingMode.EnergyFlow, false) == 0 && !clock.Active,
                "Reduced motion clears the traveling light");
            clock.Hide();
            foreach (var mode in new[] { FocusLightingMode.Settle, FocusLightingMode.Corners }) {
                bool corners = mode == FocusLightingMode.Corners;
                int peak = corners ? 120 : 520, end = corners ? 540 : 930;
                motion.Hide(); motion.Show(0, true, mode); clock.Show(0);
                check(motion.Value(0) == (corners ? 1 : 0) && motion.Value(peak) == 1 && motion.Strength == 1 &&
                    motion.Value(end - 1) == 1 && motion.Active && motion.Value(end) == 1 && !motion.Active && motion.Strength == 0,
                    mode + " finishes once and rests");
                clock.Sample(end, mode, true);
                check(!clock.Active, mode + " does not schedule continuous frames");
                clock.Hide();
            }
            foreach (var mode in new[] { FocusLightingMode.Settle, FocusLightingMode.Corners }) {
                var still = new FocusIndicatorMotion(() => false);
                still.Show(0, true, mode);
                check(!still.Active && still.Value(0) == 1 && still.Strength == 0, mode + " respects disabled Windows animations");
                foreach (int finish in new[] { 0, 1 }) foreach (bool dark in new[] { false, true })
                    Pixels(check, mode, dark, finish);
            }
        }

        static int[] Edge(Bitmap image)
        {
            int[] samples = new int[2 * image.Width];
            for (int x = 0; x < image.Width; x++) {
                samples[x] = image.GetPixel(x, 6).ToArgb();
                samples[x + image.Width] = image.GetPixel(x, image.Height - 7).ToArgb();
            }
            return samples;
        }
        static void Pixels(Action<bool, string> check, FocusLightingMode mode, bool dark, int finish)
        {
            var target = new FocusIndicatorTarget { Frame = new Rectangle(50, 50, 540, 260),
                Monitors = new[] { new Rectangle(0, 0, 1000, 800) }, Corner = 8, Dpi = 96 };
            var visual = FocusIndicatorVisual.Create(target, FocusIndicatorMode.InsetEdge, "Forest Green", dark, false, (int)mode, finish);
            string label = mode + "/" + dark + "/" + finish;
            using (var renderer = new FocusIndicatorLightingRenderer(visual)) {
                var image = renderer.Render(1, 0, 0);
                int[] quiet = Edge(image);
                check(quiet.Any(x => x != 0) && image.GetPixel(image.Width / 2, image.Height / 2).A == 0,
                    "The resting frame has a visible edge and transparent interior " + label);
                bool isolated = true;
                foreach (double step in new[] { .16, .65, 1.0 }) {
                    double progress = mode == FocusLightingMode.Corners ? 1 : step;
                    var first = Edge(renderer.Render(progress, .21, .8));
                    var second = Edge(renderer.Render(progress, .86, .8));
                    isolated &= first.SequenceEqual(second);
                }
                check(isolated, "While the frame draws or settles its pixels ignore the moving light " + label);
                var bright = Edge(renderer.Render(1, 0, 1));
                check(!bright.SequenceEqual(quiet), "The initial light resolves into a quieter edge " + label);
                var next = renderer.Render(1, 0, 0);
                int[] lit = Edge(next);
                check(Object.ReferenceEquals(next, image) && lit.SequenceEqual(quiet),
                    "The settled effect reuses its surface and stays at rest " + label);
            }
        }
    }
}
