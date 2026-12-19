using System;
using System.Collections.Generic;
using System.Linq;
using Btd6Mcp.Core.Contract;

namespace Btd6Mcp.Core.Helpers;

/// <summary>
/// World Position to image pixel: <c>px = M[0]·x + M[1]·y + M[2]</c>, <c>py = M[3]·x + M[4]·y + M[5]</c>,
/// with the image's origin at the top-left.
/// </summary>
/// <param name="ResidualPx">Root-mean-square error of the kept samples, in pixels.</param>
public sealed record AffineResult(double[] WorldToPixel, double ResidualPx, int Used);

/// <summary>
/// Least-squares affine fit from sample pairs (ADR 0008). Sample pixels are Unity screen points
/// (bottom-left origin) and are flipped to the image's top-left origin with the image height. With
/// five or more samples the worst one is dropped and the fit repeated.
/// </summary>
public static class AffineFit
{
    public static AffineResult? Fit(IReadOnlyList<SamplePair> samples, int imageHeight)
    {
        var pts = samples.Select(s => (X: s.World.X, Y: s.World.Y, Px: s.Px, Py: imageHeight - s.Py)).ToList();
        var m = Solve(pts);
        if (m is null) return null;
        if (pts.Count >= 5)
        {
            var worst = pts.Select((p, i) => (i, e: Err(m, p))).OrderByDescending(t => t.e).First().i;
            var kept = pts.Where((_, i) => i != worst).ToList();
            var m2 = Solve(kept);
            if (m2 is not null) { m = m2; pts = kept; }
        }
        var rms = Math.Sqrt(pts.Average(p => Err(m, p) * Err(m, p)));
        return new AffineResult(m.Select(v => Clean(Math.Round(v, 6))).ToArray(), Clean(Math.Round(rms, 3)), pts.Count);
    }

    /// <summary>No negative zero on the wire.</summary>
    private static double Clean(double v) => v == 0 ? 0 : v;

    private static double Err(double[] m, (double X, double Y, double Px, double Py) p)
    {
        var dx = m[0] * p.X + m[1] * p.Y + m[2] - p.Px;
        var dy = m[3] * p.X + m[4] * p.Y + m[5] - p.Py;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static double[]? Solve(List<(double X, double Y, double Px, double Py)> pts)
    {
        if (pts.Count < 3) return null;
        // Normal equations A^T A [a b c] = A^T px, rows [x y 1].
        double sxx = 0, sxy = 0, sx = 0, syy = 0, sy = 0, n = pts.Count;
        double bx0 = 0, bx1 = 0, bx2 = 0, by0 = 0, by1 = 0, by2 = 0;
        foreach (var p in pts)
        {
            sxx += p.X * p.X; sxy += p.X * p.Y; sx += p.X; syy += p.Y * p.Y; sy += p.Y;
            bx0 += p.X * p.Px; bx1 += p.Y * p.Px; bx2 += p.Px;
            by0 += p.X * p.Py; by1 += p.Y * p.Py; by2 += p.Py;
        }
        var a = new[,] { { sxx, sxy, sx }, { sxy, syy, sy }, { sx, sy, n } };
        var u = Solve3(a, new[] { bx0, bx1, bx2 });
        var v = Solve3(a, new[] { by0, by1, by2 });
        return u is null || v is null ? null : new[] { u[0], u[1], u[2], v[0], v[1], v[2] };
    }

    private static double[]? Solve3(double[,] a, double[] b)
    {
        double Det(double[,] m) =>
            m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1])
          - m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0])
          + m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);
        var d = Det(a);
        if (Math.Abs(d) < 1e-9) return null; // collinear samples
        var r = new double[3];
        for (var c = 0; c < 3; c++)
        {
            var m = (double[,])a.Clone();
            for (var row = 0; row < 3; row++) m[row, c] = b[row];
            r[c] = Det(m) / d;
        }
        return r;
    }
}
