using System;

namespace FrameMark
{
    internal sealed class TailSignature
    {
        public readonly byte[][] Samples;
        public TailSignature(byte[][] samples) { Samples = samples; }
    }

    internal static class TailMatcher
    {
        const int Width = 24, Height = 16, Bytes = Width * Height * 3;
        const int Step = 6; // 5 windows per second on the detector's 30 fps grid.

        // Reuse the detector's final 48 x 32 RGB frames. Start at the end so
        // a different body length or suggested cut does not shift the samples.
        public static TailSignature Capture(byte[] frames, int cut)
        {
            int count = frames.Length / (Bytes * 4);
            if (cut < 0 || count - cut < 2 * 30) return null;
            var samples = new byte[(count - cut) / Step][];
            int useful = 0;
            var sums = new int[Bytes];
            for (int n = 0; n < samples.Length; n++)
            {
                // Pool in both time and space to tolerate compression and
                // small differences in frame rate during animated transitions.
                Array.Clear(sums, 0, sums.Length);
                int start = (count - (n + 1) * Step) * Bytes * 4;
                for (int t = 0; t < Step; t++)
                {
                    int dest = 0, pos = start + t * Bytes * 4;
                    for (int y = 0; y < Height; y++, pos += Width * 6)
                        for (int x = 0; x < Width; x++, pos += 6)
                            for (int c = pos; c < pos + 3; c++)
                                sums[dest++] += frames[c] + frames[c+3] + frames[c+Width*6] + frames[c+Width*6+3];
                }
                var sample = new byte[Bytes];
                for (int i = 0; i < Bytes; i++)
                    sample[i] = (byte)((sums[i] + Step*2) / (Step*4));
                if (HasDetail(sample)) { samples[n] = sample; useful++; }
            }
            return useful * 3 >= samples.Length * 2 ? new TailSignature(samples) : null;
        }

        // Empty fades, solid screens and smooth gradients are not evidence.
        static bool HasDetail(byte[] sample)
        {
            int edges = 0;
            for (int y = 1; y < Height; y++)
                for (int x = 1; x < Width; x++)
                {
                    int p = (y*Width + x)*3;
                    int dx = 0, dy = 0;
                    for (int i = p; i < p+3; i++)
                    {
                        dx += Math.Abs(sample[i] - sample[i-3]);
                        dy += Math.Abs(sample[i] - sample[i-Width*3]);
                    }
                    if (Math.Max(dx,dy) > 60 && ++edges >= 24) return true;
                }
            return false;
        }

        public static bool Matches(TailResult a, TailResult b)
        {
            if (a == null || b == null || a.CutAt <= 0 || b.CutAt <= 0 ||
                a.Signature == null || b.Signature == null) return false;
            var left = a.Signature.Samples;
            var right = b.Signature.Samples;
            int length = Math.Min(left.Length, right.Length);
            int delta = Math.Abs(left.Length - right.Length);
            if (length < 10 || delta > 6 || delta * 4 > length) return false;
            if (!SimilarEnding(left, right)) return false;

            // Require a single consistent offset across the sequence. Do not
            // treat a shared final image or just a few similar shots as a match.
            int limit = Math.Min(4, length / 5);
            for (int d = 0; d <= limit; d++)
                if (Aligned(left,right,d,length) || (d != 0 && Aligned(right,left,d,length))) return true;
            return false;
        }

        // Alignment must not skip two different final cards following a
        // common intro. Ignore empty fades and allow for motion or a held frame.
        static bool SimilarEnding(byte[][] a, byte[][] b)
        {
            int seenA = 0;
            for (int i = 0; i < a.Length && seenA < 2; i++)
            {
                if (a[i] == null) continue;
                seenA++;
                int seenB = 0;
                for (int j = 0; j < b.Length && seenB < 2; j++)
                {
                    if (b[j] == null) continue;
                    seenB++;
                    int difference = 0;
                    for (int p = 0; p < Bytes; p++) difference += Math.Abs(a[i][p] - b[j][p]);
                    if (difference <= 16*Bytes) return true;
                }
            }
            return false;
        }

        static bool Aligned(byte[][] a, byte[][] b, int offset, int length)
        {
            int overlap = Math.Min(a.Length, b.Length - offset);
            int good = 0, error = 0;
            int[] residual = null;
            for (int n = 0; n < overlap; n++)
            {
                if ((good + overlap - n) * 10 < length * 7) return false;
                var left = a[n];
                var right = b[n + offset];
                if (left == null || right == null) continue;
                int difference = 0, changed = 0;
                for (int i = 0; i < Bytes; i++)
                {
                    int diff = Math.Abs(left[i] - right[i]);
                    difference += diff;
                    if (diff > 25) changed++;
                }
                if (difference <= 10 * Bytes && changed * 10 <= Bytes)
                {
                    good++;
                    error += difference;
                    // Small replacement text or an icon on the same template
                    // can be lost in a frame-wide average. A persistent local
                    // mismatch does not cancel out like compression noise.
                    if (residual == null) residual = new int[Bytes];
                    for (int i = 0; i < Bytes; i++) residual[i] += left[i] - right[i];
                }
            }
            if (good * 10 < length * 7 || good * 4 < overlap * 3 || error > 7 * good * Bytes) return false;
            int different = 0;
            for (int i = 0; i < Bytes; i++)
                if (Math.Abs(residual[i]) > 38 * good && ++different > 10) return false;
            return true;
        }
    }
}
