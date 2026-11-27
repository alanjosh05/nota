// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Egor Khindikaynen (Nota). See LICENSES/ for license terms.
//
// Local change (personal build): a Musical Typing window like Logic Pro's (⌘K or the toolbar's
// keyboard button). It shows the computer keyboard as a piano and plays through the same live
// input the typing keys already use, adding Logic's extra keys while it is open:
//   · A S D F G H J K L ; '  white keys, W E T Y U O P black keys (C up to F an octave higher);
//   · Z / X octave down / up, C / V velocity down / up;
//   · 1 / 2 pitch bend down / up while held; 3 modulation off, 4–7 more, 8 max;
//   · Tab sustain while held.
// Keys light while held (typed or from a MIDI keyboard); everything can be clicked too.

using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Nota.Application;

namespace Nota.App;

public sealed class MusicalTypingWindow : Window
{
    private readonly MusicalTypingView _view;

    public MusicalTypingWindow(MainWindow owner, MusicalTypingView view)
    {
        _view = view;
        Title = "Musical Typing";
        Width = 600; Height = 236;
        CanResize = false;
        ShowInTaskbar = false;
        Topmost = false;
        Background = NotaPalette.Panel;
        Content = view;
        // Keys typed while this window has focus play exactly as in the main window.
        AddHandler(KeyDownEvent, (_, e) => { owner.HandleTransportKeyTunnel(e); if (!e.Handled) owner.HandleKeyDown(e); }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, (_, e) => { owner.HandleTypingKeyUpTunnel(e); if (!e.Handled) owner.HandleKeyUp(e); }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    public void SetTrackName(string name) => Title = "Musical Typing – " + name;
}

/// <summary>The drawn panel of the Musical Typing window.</summary>
public sealed class MusicalTypingView : Control
{
    // What the panel reads and drives (all on the main window).
    public Func<int>? Octave;           // −4..+4 (0 = A plays C4)
    public Func<int>? Velocity;         // 1..127
    public Func<float>? Bend;           // −1..+1
    public Func<int>? ModStep;          // 3..8 (3 = off)
    public Func<bool>? Sustain;
    public Func<int[], int>? HeldNotes; // live held pitches
    public Action<int>? ShiftOctave, ShiftVelocity;
    public Action<int, bool>? PressNote;      // index 0..17 from the A key, down / up
    public Action<int, bool>? PressBend;      // −1 / +1, down / up
    public Action<int>? PickMod;              // 3..8
    public Action<bool>? PressSustain;

    public const int BasePitch = 60;
    // Logic's layout: the white keys A … ' and the black keys over them (index from C = A key).
    public static readonly (string Key, int Semi)[] Whites =
        { ("A", 0), ("S", 2), ("D", 4), ("F", 5), ("G", 7), ("H", 9), ("J", 11), ("K", 12), ("L", 14), (";", 16), ("'", 17) };
    public static readonly (string Key, int Semi, int AfterWhite)[] Blacks =
        { ("W", 1, 0), ("E", 3, 1), ("T", 6, 3), ("Y", 8, 4), ("U", 10, 5), ("O", 13, 7), ("P", 15, 8) };

    private readonly int[] _held = new int[128];
    private readonly HashSet<int> _lit = new();
    private readonly List<(Rect r, string what, int arg)> _hits = new();
    private (string what, int arg)? _mouseDown;
    private bool _frameRequested;

    public MusicalTypingView() { ClipToBounds = true; }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Frame();
    }

    private void Frame()
    {
        if (_frameRequested || TopLevel.GetTopLevel(this) is not { } top) return;
        _frameRequested = true;
        top.RequestAnimationFrame(_ =>
        {
            _frameRequested = false;
            if (TopLevel.GetTopLevel(this) is null) return;
            InvalidateVisual();
            Frame();
        });
    }

    private static readonly IBrush BendFill = new SolidColorBrush(Color.FromRgb(0x2F, 0x6F, 0xC4));
    private static readonly IBrush ModFill = new SolidColorBrush(Color.FromRgb(0x84, 0x3B, 0xC8));
    private static readonly IBrush SusFill = new SolidColorBrush(Color.FromRgb(0x3C, 0x9A, 0x4A));
    private static readonly IBrush OctFill = new SolidColorBrush(Color.FromRgb(0xC9, 0x95, 0x2B));
    private static readonly IBrush VelFill = new SolidColorBrush(Color.FromRgb(0xC9, 0x6A, 0x2B));
    private static readonly IBrush White = new SolidColorBrush(Color.FromRgb(0xF4, 0xF4, 0xF2));
    private static readonly IBrush Black = new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x16));
    private static readonly IBrush Ink = new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A));
    private static readonly IBrush Light = Brushes.White;

    private static string NoteName(int pitch)
    {
        string[] n = { "C", "C♯", "D", "D♯", "E", "F", "F♯", "G", "G♯", "A", "A♯", "B" };
        return n[((pitch % 12) + 12) % 12] + (pitch / 12 - 1).ToString(CultureInfo.InvariantCulture);
    }

    public override void Render(DrawingContext ctx)
    {
        _hits.Clear();
        var b = Bounds;
        ctx.DrawRectangle(NotaPalette.Panel, null, b);
        int oct = Octave?.Invoke() ?? 0;
        int basePitch = BasePitch + oct * 12;
        _lit.Clear();
        int n = HeldNotes?.Invoke(_held) ?? 0;
        for (int i = 0; i < Math.Min(n, _held.Length); i++) _lit.Add(_held[i]);

        // Top: the 88-key overview with the playable range, arrows to move it.
        double ox = 70, oy = 12, ow = b.Width - 140, oh = 16;
        Hit(ctx, new Rect(ox - 22, oy - 2, 18, oh + 4), "oct", -1, null, "‹", NotaPalette.TextSecondary, 13);
        Hit(ctx, new Rect(ox + ow + 4, oy - 2, 18, oh + 4), "oct", +1, null, "›", NotaPalette.TextSecondary, 13);
        const int lo = 21, hi = 108;
        int whitesTotal = 0;
        for (int p = lo; p <= hi; p++) if (!IsBlack(p)) whitesTotal++;
        double ww = ow / whitesTotal;
        int wi = 0;
        for (int p = lo; p <= hi; p++)
        {
            if (IsBlack(p)) continue;
            bool inRange = p >= basePitch && p <= basePitch + 17;
            var r = new Rect(ox + wi * ww, oy, ww - 0.5, oh);
            ctx.DrawRectangle(_lit.Contains(p) ? NotaPalette.Accent : inRange ? new SolidColorBrush(Color.FromRgb(0x9C, 0xC6, 0xF5)) : White, null, r);
            wi++;
        }
        wi = 0;
        for (int p = lo; p <= hi; p++)
        {
            if (IsBlack(p)) { var r = new Rect(ox + wi * ww - ww * 0.3, oy, ww * 0.6, oh * 0.6); ctx.DrawRectangle(_lit.Contains(p) ? NotaPalette.Accent : Black, null, r); }
            else wi++;
        }

        // Pitch bend 1 2, modulation 3–8.
        double y1 = 44, bh = 44, bw = 44, gap = 4;
        float bend = Bend?.Invoke() ?? 0;
        int mod = ModStep?.Invoke() ?? 3;
        Text(ctx, "Pitch Bend:", 11, NotaPalette.TextSecondary, new Point(10, y1 + 14));
        Text(ctx, ((int)Math.Round(bend * 8191)).ToString(CultureInfo.InvariantCulture), 11, NotaPalette.TextPrimary, new Point(82, y1 + 14));
        double x = 104;
        Box(ctx, new Rect(x, y1, bw, bh), "bend", -1, BendFill, "1", "−", bend < 0); x += bw + gap;
        Box(ctx, new Rect(x, y1, bw, bh), "bend", +1, BendFill, "2", "+", bend > 0); x += bw + gap;
        for (int k = 3; k <= 8; k++)
        {
            Box(ctx, new Rect(x, y1, bw, bh), "mod", k, ModFill, k.ToString(CultureInfo.InvariantCulture), k == 3 ? "off" : k == 8 ? "max" : "", mod == k);
            x += bw + gap;
        }
        Text(ctx, "Modulation", 11, NotaPalette.TextSecondary, new Point(x + 4, y1 + 14));

        // Sustain (Tab) and the keys.
        double ky = y1 + bh + 10, kh = 86;
        Box(ctx, new Rect(10, ky, 80, 44), "sus", 0, SusFill, "tab", "sustain", Sustain?.Invoke() == true);
        double kx = 104, kw = (b.Width - kx - 12) / Whites.Length;
        for (int i = 0; i < Whites.Length; i++)
        {
            var (key, semi) = Whites[i];
            int pitch = basePitch + semi;
            var r = new Rect(kx + i * kw, ky, kw - 2, kh);
            bool on = _lit.Contains(pitch);
            ctx.DrawRectangle(on ? NotaPalette.Accent : White, null, r, 4, 4);
            Text(ctx, key, 12, on ? Light : Ink, new Point(r.Left + 6, r.Bottom - 18));
            if (pitch % 12 == 0) Text(ctx, NoteName(pitch), 8.5, on ? Light : NotaPalette.TextTertiary, new Point(r.Left + 6, r.Bottom - 32));
            _hits.Add((r, "note", semi));
        }
        foreach (var (key, semi, after) in Blacks)
        {
            int pitch = basePitch + semi;
            double cx = kx + (after + 1) * kw - 1;
            var r = new Rect(cx - kw * 0.34, ky, kw * 0.68, kh * 0.56);
            bool on = _lit.Contains(pitch);
            ctx.DrawRectangle(on ? NotaPalette.Accent : Black, null, r, 3, 3);
            Text(ctx, key, 11, Light, new Point(r.Left + 5, r.Bottom - 17));
            _hits.Insert(0, (r, "note", semi));   // black keys are hit before the white ones under them
        }

        // Octave Z X, velocity C V.
        double y3 = ky + kh + 8, sb = 34, sh = 30;
        Text(ctx, "Octave:", 11, NotaPalette.TextSecondary, new Point(104, y3 + 9));
        Text(ctx, NoteName(basePitch), 11, NotaPalette.TextPrimary, new Point(152, y3 + 9));
        x = 186;
        Box(ctx, new Rect(x, y3, sb, sh), "oct", -1, OctFill, "Z", "−", false); x += sb + gap;
        Box(ctx, new Rect(x, y3, sb, sh), "oct", +1, OctFill, "X", "+", false); x += sb + gap + 8;
        Box(ctx, new Rect(x, y3, sb, sh), "vel", -10, VelFill, "C", "−", false); x += sb + gap;
        Box(ctx, new Rect(x, y3, sb, sh), "vel", +10, VelFill, "V", "+", false); x += sb + 12;
        Text(ctx, "Velocity:", 11, NotaPalette.TextSecondary, new Point(x, y3 + 9));
        Text(ctx, (Velocity?.Invoke() ?? 100).ToString(CultureInfo.InvariantCulture), 11, NotaPalette.TextPrimary, new Point(x + 56, y3 + 9));
    }

    private static bool IsBlack(int p) => (((p % 12) + 12) % 12) is 1 or 3 or 6 or 8 or 10;

    private void Box(DrawingContext ctx, Rect r, string what, int arg, IBrush fill, string key, string label, bool on)
    {
        ctx.DrawRectangle(fill, on ? new Pen(Brushes.White, 2) : null, r, 4, 4);
        if (!on) ctx.DrawRectangle(new SolidColorBrush(Colors.Black, 0.18), null, r, 4, 4);
        Text(ctx, key, 11, Light, new Point(r.Left + 5, r.Bottom - 16));
        if (label.Length > 0)
        {
            var ft = Fmt(label, 10, Light);
            ctx.DrawText(ft, new Point(r.Right - ft.Width - 5, r.Top + 3));
        }
        _hits.Add((r, what, arg));
    }

    private void Hit(DrawingContext ctx, Rect r, string what, int arg, IBrush? fill, string label, IBrush ink, double size)
    {
        if (fill is not null) ctx.DrawRectangle(fill, null, r, 3, 3);
        var ft = Fmt(label, size, ink);
        ctx.DrawText(ft, new Point(r.Center.X - ft.Width / 2, r.Center.Y - ft.Height / 2));
        _hits.Add((r, what, arg));
    }

    private static FormattedText Fmt(string s, double size, IBrush ink)
        => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, NotaFonts.SansSemiBold, size, ink);

    private static void Text(DrawingContext ctx, string s, double size, IBrush ink, Point at) => ctx.DrawText(Fmt(s, size, ink), at);

    // ---- mouse ----------------------------------------------------------------------------

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var p = e.GetPosition(this);
        foreach (var (r, what, arg) in _hits)
        {
            if (!r.Contains(p)) continue;
            e.Handled = true;
            switch (what)
            {
                case "note": PressNote?.Invoke(arg, true); _mouseDown = (what, arg); e.Pointer.Capture(this); break;
                case "bend": PressBend?.Invoke(arg, true); _mouseDown = (what, arg); e.Pointer.Capture(this); break;
                case "sus": PressSustain?.Invoke(!(Sustain?.Invoke() ?? false)); break;   // a click toggles
                case "mod": PickMod?.Invoke(arg); break;
                case "oct": ShiftOctave?.Invoke(arg); break;
                case "vel": ShiftVelocity?.Invoke(arg); break;
            }
            InvalidateVisual();
            return;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_mouseDown is not { } d) return;
        _mouseDown = null;
        e.Pointer.Capture(null);
        if (d.what == "note") PressNote?.Invoke(d.arg, false);
        else PressBend?.Invoke(d.arg, false);
        InvalidateVisual();
    }
}
