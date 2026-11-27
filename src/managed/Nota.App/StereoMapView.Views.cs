// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Egor Khindikaynen (Nota). See LICENSES/ for license terms.
//
// Local change (personal build): two easier ways to read the Stereo Map, picked by tabs in its
// header (Stage · Lanes · Classic).
//   · Stage — the mix as a band on a stage seen from above, the listener at the front. Left to
//     right is pan; towards you is louder (fader dB, on a perspective floor that narrows at the
//     back). Each track is a bubble in its colour that grows with its live level, with a
//     translucent band under it for how wide its sound really is (measured balance ± width).
//     Drag a bubble sideways to pan, towards/away from you for volume.
//   · Lanes — one row per track: where its sound sits left to right and how wide (a bar), its
//     pan (a handle you drag sideways) and a small level meter. No overlapping labels.
//   · Classic — the original pan × fader chart.

using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Nota.Application;

namespace Nota.App;

public sealed partial class StereoMapView
{
    private enum MapMode { Stage, Lanes, Classic }

    private static MapMode s_mode = MapMode.Stage;   // remembered while the app runs
    private MapMode _mode = s_mode;

    // ---- header tabs ----------------------------------------------------------------------

    private readonly List<(MapMode mode, Rect rect)> _tabRects = new();

    private void DrawModeTabs(DrawingContext ctx, Rect b)
    {
        _tabRects.Clear();
        var modes = new[] { (MapMode.Stage, "Stage"), (MapMode.Lanes, "Lanes"), (MapMode.Classic, "Classic") };
        const double h = 20, padX = 10;
        var fts = new List<FormattedText>();
        double total = 0;
        foreach (var (_, label) in modes)
        {
            var ft = new NotaFormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, NotaFonts.SansSemiBold, 10, NotaPalette.TextPrimary);
            fts.Add(ft);
            total += ft.Width + 2 * padX;
        }
        double x = b.Width - 12 - total, y = (HeaderH - h) / 2;
        var group = new Rect(x - 2, y - 2, total + 4, h + 4);
        ctx.DrawRectangle(NotaPalette.BgSunken, new Pen(NotaPalette.BorderDefault, 1), group, NotaRadius.ValueBarValue, NotaRadius.ValueBarValue);
        for (int i = 0; i < modes.Length; i++)
        {
            var (mode, label) = modes[i];
            double w = fts[i].Width + 2 * padX;
            var r = new Rect(x, y, w, h);
            bool on = mode == _mode;
            if (on) ctx.DrawRectangle(NotaPalette.SurfaceRaised, null, r, NotaRadius.ValueBarValue, NotaRadius.ValueBarValue);
            DrawText(ctx, label, NotaFonts.SansSemiBold, 10, on ? NotaPalette.TextPrimary : NotaPalette.TextTertiary, new Point(r.Center.X, r.Center.Y), vCenter: true, hCenter: true);
            _tabRects.Add((mode, r));
            x += w;
        }
    }

    private MapMode? TabAt(Point pos)
    {
        foreach (var (mode, r) in _tabRects) if (r.Contains(pos)) return mode;
        return null;
    }

    private double HitRadius(Rect p, in Item it) => _mode switch
    {
        MapMode.Stage => StageR(p, it),
        MapMode.Lanes => LaneH / 2,
        _ => HandleR,
    };

    // ---- Stage ------------------------------------------------------------------------------

    private const double DbBack = -36, DbFront = 3.5;

    // 0 = the back of the stage (quiet), 1 = the front (loud), on the fader's dB.
    private static double Depth(double gain)
    {
        if (gain <= 1e-5) return 0;
        double db = 20 * Math.Log10(gain);
        return Math.Clamp((db - DbBack) / (DbFront - DbBack), 0, 1);
    }

    private static double FromDepth(double t)
    {
        double db = DbBack + Math.Clamp(t, 0, 1) * (DbFront - DbBack);
        return Math.Min(FaderScale.Max, Math.Pow(10, db / 20));
    }

    private static double StageY(Rect p, double t) => p.Top + t * p.Height;
    // The floor narrows towards the back (perspective).
    private static double StageHalfW(Rect p, double t) => p.Width / 2 * (0.5 + 0.5 * Math.Clamp(t, 0, 1));
    private static Point StageAt(Rect p, double pan, double gain)
    {
        double t = Depth(gain);
        return new Point(p.Center.X + Math.Clamp(pan, -1, 1) * StageHalfW(p, t), StageY(p, t));
    }

    private static double LevelFrac(in Item it) => it.Has && !it.M.Silent && !it.Muted ? Math.Clamp((it.M.LevelDb + 60) / 60, 0, 1) : 0;

    // Bigger near the front; grows with the live level.
    private static double StageR(Rect p, in Item it)
    {
        double t = Depth(it.Volume);
        return 6 + 5 * t + 9 * LevelFrac(it) * (0.6 + 0.4 * t);
    }

    private void RenderStage(DrawingContext ctx, Rect p)
    {
        double cx = p.Center.X;
        // Floor.
        var floor = new StreamGeometry();
        using (var g = floor.Open())
        {
            g.BeginFigure(new Point(cx - StageHalfW(p, 0), p.Top), true);
            g.LineTo(new Point(cx + StageHalfW(p, 0), p.Top));
            g.LineTo(new Point(cx + StageHalfW(p, 1), p.Bottom));
            g.LineTo(new Point(cx - StageHalfW(p, 1), p.Bottom));
            g.EndFigure(true);
        }
        ctx.DrawGeometry(NotaPalette.SurfaceInset, new Pen(NotaPalette.BorderStrong, 1), floor);

        // Depth lines (loudness) and pan lines converging to the back.
        var weak = new Pen(NotaPalette.GridBeat, 1);
        var strong = new Pen(NotaPalette.GridBar, 1);
        foreach (var (db, label) in new[] { (-24.0, "−24 dB"), (-12.0, "−12 dB"), (-6.0, "−6 dB"), (0.0, "0 dB") })
        {
            double t = Depth(Math.Pow(10, db / 20));
            double y = Math.Round(StageY(p, t)) + 0.5, hw = StageHalfW(p, t);
            ctx.DrawLine(db == 0 ? strong : weak, new Point(cx - hw, y), new Point(cx + hw, y));
            DrawText(ctx, label, NotaFonts.Measure, 8, NotaPalette.TextTertiary, new Point(cx - hw - 6, y), vCenter: true, rightAlign: true);
        }
        foreach (var pan in new[] { -1.0, -0.5, 0.0, 0.5, 1.0 })
        {
            var back = new Point(cx + pan * StageHalfW(p, 0), p.Top);
            var front = new Point(cx + pan * StageHalfW(p, 1), p.Bottom);
            ctx.DrawLine(pan == 0 ? strong : weak, back, front);
        }
        DrawText(ctx, "BACK · QUIETER", NotaFonts.SansBold, 7.5, NotaPalette.TextTertiary, new Point(cx, p.Top - 9), vCenter: true, hCenter: true);
        DrawText(ctx, "Left", NotaFonts.SansSemiBold, 9, NotaPalette.TextSecondary, new Point(cx - StageHalfW(p, 1), p.Bottom + 10), vCenter: true, hCenter: true);
        DrawText(ctx, "Centre", NotaFonts.SansSemiBold, 9, NotaPalette.TextSecondary, new Point(cx, p.Bottom + 10), vCenter: true, hCenter: true);
        DrawText(ctx, "Right", NotaFonts.SansSemiBold, 9, NotaPalette.TextSecondary, new Point(cx + StageHalfW(p, 1), p.Bottom + 10), vCenter: true, hCenter: true);
        DrawText(ctx, "FRONT · LOUDER  ▲ you", NotaFonts.SansBold, 7.5, NotaPalette.TextTertiary, new Point(cx + StageHalfW(p, 1) * 0.5, p.Bottom + 10), vCenter: true, hCenter: true);

        // Tracks from back to front, so a nearer one sits over a farther one.
        int sel = SelectedTrackId?.Invoke() ?? -1;
        var order = new List<int>();
        for (int i = 0; i < _items.Count; i++) if (!_items[i].Master) order.Add(i);
        order.Sort((a, b) => _items[a].Id == sel ? 1 : _items[b].Id == sel ? -1 : Depth(_items[a].Volume).CompareTo(Depth(_items[b].Volume)));

        foreach (int i in order)
        {
            var it = _items[i];
            if (!it.Has || it.M.Silent || it.Muted || it.Color is not SolidColorBrush tint) continue;
            double t = Depth(it.Volume), hw = StageHalfW(p, t), y = StageY(p, t);
            double half = Math.Max(4, it.M.Width * hw);
            double bx = cx + Math.Clamp(it.M.Balance, -1, 1) * hw;
            double r = StageR(p, it);
            byte alpha = (byte)(Math.Round((0.12 + 0.25 * LevelFrac(it)) * (it.Dimmed ? 0.35 : 1) * 255 / 8) * 8);
            var outline = it.M.Correlation < PhaseAlarm ? NotaPalette.Danger : tint;
            ctx.DrawRectangle(NotaPalette.Wash(tint, alpha), new Pen(NotaPalette.Wash(outline, 0x80), 1), new Rect(bx - half, y - r * 0.6, 2 * half, r * 1.2), r * 0.6, r * 0.6);
        }

        var placed = _placedLabels;
        placed.Clear();
        for (int k = order.Count - 1; k >= 0; k--)   // labels: nearest first win the space
        {
            var it = _items[order[k]];
            var c = StageAt(p, it.Pan, it.Volume);
            double r = StageR(p, it);
            var brush = it.Muted || it.Dimmed ? NotaPalette.TextDisabled : it.Id == sel ? NotaPalette.TextPrimary : NotaPalette.TextSecondary;
            var ft = Label(it.Id, it.Name, brush);
            var lr = new Rect(c.X - Math.Min(LabelMaxW, ft.Width) / 2, c.Y + r + 2, Math.Min(LabelMaxW, ft.Width), ft.Height);
            bool hit = false;
            foreach (var q in placed) if (q.Intersects(lr)) { hit = true; break; }
            if (!hit) { placed.Add(lr); using (ctx.PushClip(lr)) ctx.DrawText(ft, lr.TopLeft); }
        }
        foreach (int i in order)
        {
            var it = _items[i];
            var c = StageAt(p, it.Pan, it.Volume);
            double r = StageR(p, it);
            bool dim = it.Muted || it.Dimmed;
            if (it.Id == sel) ctx.DrawEllipse(null, new Pen(NotaPalette.Accent, 2), c, r + 3, r + 3);
            var ring = it.Has && !it.M.Silent && !dim && it.M.Correlation < PhaseAlarm ? NotaPalette.Danger : NotaPalette.BgSunken;
            if (it.Muted) ctx.DrawEllipse(null, new Pen(NotaPalette.TextDisabled, 1.5), c, r, r);
            else ctx.DrawEllipse(dim ? NotaPalette.SurfaceHover : it.Color, new Pen(ring, 2), c, r, r);
        }
    }

    // ---- Lanes ------------------------------------------------------------------------------

    private const double LaneH = 22, LaneNameW = 132, LaneMeterW = 86, LaneAxisH = 20;
    private double _laneScroll;

    private Rect LaneWell()
    {
        var b = Bounds;
        return new Rect(Inset, HeaderH + Inset, b.Width - 2 * Inset, b.Height - HeaderH - BottomH - 2 * Inset);
    }

    // The bars' area (pan −1 … +1 across), below the axis labels.
    private Rect LaneRect(Rect _)
    {
        var w = LaneWell();
        double top = w.Top + LaneAxisH;
        return new Rect(w.Left + LaneNameW, top, Math.Max(40, w.Width - LaneNameW - LaneMeterW - 12), Math.Max(1, w.Bottom - top - 4));
    }

    private double MaxLaneScroll(Rect lane) => Math.Max(0, _items.Count * LaneH - lane.Height);

    private Point LaneAt(Rect p, in Item it)
    {
        var lane = LaneRect(p);
        int id = it.Id;
        int row = _items.FindIndex(x => x.Id == id);
        double y = lane.Top + row * LaneH + LaneH / 2 - Math.Min(_laneScroll, MaxLaneScroll(lane));
        return new Point(lane.Left + (Math.Clamp(it.Pan, -1, 1) + 1) / 2 * lane.Width, y);
    }

    private void RenderLanes(DrawingContext ctx, Rect p)
    {
        var lane = LaneRect(p);
        var well = LaneWell();
        _laneScroll = Math.Min(_laneScroll, MaxLaneScroll(lane));
        int sel = SelectedTrackId?.Invoke() ?? -1;
        double X(double pan) => lane.Left + (Math.Clamp(pan, -1, 1) + 1) / 2 * lane.Width;

        // Axis.
        foreach (var (pan, label) in new[] { (-1.0, "L100"), (-0.5, "L50"), (0.0, "C"), (0.5, "R50"), (1.0, "R100") })
            DrawText(ctx, label, NotaFonts.Measure, 8, NotaPalette.TextTertiary, new Point(X(pan), well.Top + LaneAxisH / 2), vCenter: true, hCenter: true);
        DrawText(ctx, "LEVEL", NotaFonts.SansBold, 7.5, NotaPalette.TextTertiary, new Point(lane.Right + 12, well.Top + LaneAxisH / 2), vCenter: true);
        DrawText(ctx, "TRACK", NotaFonts.SansBold, 7.5, NotaPalette.TextTertiary, new Point(well.Left + 12, well.Top + LaneAxisH / 2), vCenter: true);

        var rows = new Rect(well.Left, lane.Top, well.Width, lane.Height);
        using (ctx.PushClip(rows))
        {
            var weak = new Pen(NotaPalette.GridBeat, 1);
            foreach (var pan in new[] { -0.5, 0.5 }) ctx.DrawLine(weak, new Point(Math.Round(X(pan)) + 0.5, lane.Top), new Point(Math.Round(X(pan)) + 0.5, lane.Bottom));
            ctx.DrawLine(new Pen(NotaPalette.GridBar, 1), new Point(Math.Round(X(0)) + 0.5, lane.Top), new Point(Math.Round(X(0)) + 0.5, lane.Bottom));

            for (int i = 0; i < _items.Count; i++)
            {
                var it = _items[i];
                double top = lane.Top + i * LaneH - _laneScroll;
                if (top + LaneH < lane.Top || top > lane.Bottom) continue;
                double cy = top + LaneH / 2;
                if (it.Id == sel) ctx.DrawRectangle(NotaPalette.LaneSelected, null, new Rect(well.Left + 1, top, well.Width - 2, LaneH));
                else if (i % 2 == 1) ctx.DrawRectangle(NotaPalette.GridRow, null, new Rect(well.Left + 1, top, well.Width - 2, LaneH));

                // Name.
                bool dim = it.Muted || it.Dimmed;
                ctx.DrawEllipse(dim ? NotaPalette.SurfaceHover : it.Color, null, new Point(well.Left + 16, cy), 4, 4);
                var nameBrush = dim ? NotaPalette.TextDisabled : it.Id == sel ? NotaPalette.TextPrimary : NotaPalette.TextSecondary;
                var ft = Label(it.Id, it.Name, nameBrush);
                var nr = new Rect(well.Left + 26, cy - ft.Height / 2, Math.Min(LaneNameW - 32, ft.Width), ft.Height);
                using (ctx.PushClip(nr)) ctx.DrawText(ft, nr.TopLeft);

                // The sound's image: balance ± width.
                if (it.Has && !it.M.Silent && !it.Muted && it.Color is SolidColorBrush tint)
                {
                    double l = X(it.M.Balance - it.M.Width), r = X(it.M.Balance + it.M.Width);
                    if (r - l < 6) { double m = (l + r) / 2; l = m - 3; r = m + 3; }
                    byte alpha = (byte)(Math.Round((0.25 + 0.45 * LevelFrac(it)) * (it.Dimmed ? 0.4 : 1) * 255 / 8) * 8);
                    var outline = it.M.Correlation < PhaseAlarm ? NotaPalette.Danger : tint;
                    ctx.DrawRectangle(NotaPalette.Wash(tint, alpha), new Pen(outline, 1), new Rect(l, cy - 5, r - l, 10), 5, 5);
                }

                // The pan handle (what you drag).
                if (!it.Master)
                {
                    double hx = X(it.Pan);
                    var hr = new Rect(hx - 3, top + 3, 6, LaneH - 6);
                    ctx.DrawRectangle(dim ? NotaPalette.SurfaceHover : NotaPalette.VizInk, new Pen(it.Id == sel ? NotaPalette.Accent : NotaPalette.BgSunken, 1.5), hr, 3, 3);
                }

                // Level.
                var mr = new Rect(lane.Right + 12, cy - 3, LaneMeterW - 20, 6);
                ctx.DrawRectangle(NotaPalette.Well, null, mr, 3, 3);
                double lf = LevelFrac(it);
                if (lf > 0) ctx.DrawRectangle(MeterScale.Zone(MeterScale.NormDb(it.M.LevelDb)), null, new Rect(mr.Left, mr.Top, mr.Width * lf, mr.Height), 3, 3);
            }
        }
        if (MaxLaneScroll(lane) > 0)
            DrawText(ctx, "scroll for more", NotaFonts.Sans, 8, NotaPalette.TextTertiary, new Point(well.Right - 8, well.Bottom - 8), vCenter: true, rightAlign: true);
    }
}
