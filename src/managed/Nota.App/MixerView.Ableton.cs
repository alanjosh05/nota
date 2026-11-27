// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Egor Khindikaynen (Nota). See LICENSES/ for license terms.
//
// Local change (personal build): the regular Mixer strip laid out like Ableton Live's mixer,
// with Logic's insert slots on top.
//   · a title bar filled with the track colour;
//   · Audio FX: one slot per effect on the track (Logic's insert slots). A click opens it — a
//     plug-in's own window, or the Devices panel with a built-in device selected; the empty
//     slot at the end opens the track's Devices panel. The section takes the strip's spare
//     height, so a maximised mixer shows a tall FX area over a meter of normal height (Ableton's
//     full-screen mixer), and it hides first when the mixer is short;
//   · sends as small knobs, staggered in two columns under a "Sends" label;
//   · a main section: on the left the peak box and the volume box at the top, and the pan knob,
//     M, S and Arm at the bottom; on the right a slim stereo meter that is also the volume
//     fader (MeterFader, the triangle handle on the meter's own dB scale).
// The compact layout is unchanged.

using System;
using System.Collections.Generic;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Nota.Application;
using Nota.Application.Editing;
using Nota.Application.Localization;
using Microsoft.Extensions.DependencyInjection;

namespace Nota.App;

public sealed partial class MixerView
{
    // Send knobs, synced from the engine each tick like _sendFaders.
    private readonly List<(int trackId, int bus, Knob knob)> _sendKnobs = new();

    private const double AbletonSendsH = 58;
    private const double StripW = 92;

    /// <summary>A Mixer FX slot was clicked: (track id, effect index), index -1 = the empty slot.</summary>
    public event Action<int, int>? FxSlotClicked;

    // ---- Audio FX slots ----------------------------------------------------

    private const double FxMin = 74, FxNatural = 150, FxSlotH = 17, FxHeadH = 16;

    private sealed class FxSection
    {
        public int TrackId;
        public Border Host = null!;
        public StackPanel Slots = null!;
        public string Signature = "";
    }

    private readonly List<FxSection> _fxSections = new();
    private bool _fxShown = true;
    private int _fxTick;

    private Control AbletonFx(int trackId)
    {
        var sec = new FxSection { TrackId = trackId, Slots = new StackPanel { Spacing = 2 } };
        var head = new TextBlock { Text = "Audio FX", FontSize = 8, FontWeight = FontWeight.SemiBold, Foreground = TextTertiary, Height = FxHeadH - 4, Margin = new Thickness(1, 0, 0, 4) };
        var scroll = new ScrollViewer { Content = sec.Slots, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var dock = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);
        dock.Children.Add(scroll);
        var grip = FxGrip();
        DockPanel.SetDock(grip, Dock.Bottom);
        dock.Children.Insert(0, grip);
        sec.Host = new Border { Height = FxNatural, BorderBrush = BorderInner, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(5, 4, 5, 0), Child = dock, IsVisible = _fxShown };
        FillFx(sec);
        _fxSections.Add(sec);
        return sec.Host;
    }

    // An empty FX area (the Cue strip), sized with the others.
    private Control FxSpacer()
    {
        var sec = new FxSection { TrackId = int.MinValue, Slots = new StackPanel() };
        sec.Host = new Border { Height = FxNatural, BorderBrush = BorderInner, BorderThickness = new Thickness(0, 0, 0, 1), IsVisible = _fxShown };
        _fxSections.Add(sec);
        return sec.Host;
    }

    // ---- the FX / fader split ------------------------------------------------------------

    private const double DefaultFaderShare = 0.68;
    private static ISettingsService SplitSettings => App.Services.GetRequiredService<ISettingsService>();

    /// <summary>The share of a strip's height below its FX slots: meter, sends, I/O, buttons.</summary>
    private static double FaderShare
    {
        get
        {
            double v = SplitSettings.Current.MixerFaderShare;
            return v > 0 ? Math.Clamp(v, 0.3, 0.92) : DefaultFaderShare;
        }
    }

    // A grip under each strip's FX slots: drag it up or down to move the split for every strip;
    // a double-click goes back to 68%.
    private Control FxGrip()
    {
        var line = new Border { Height = 2, Width = 22, CornerRadius = new CornerRadius(1), Background = NotaPalette.Seam, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var grip = new Border { Height = 8, Background = Brushes.Transparent, Child = line, Cursor = new Cursor(StandardCursorType.SizeNorthSouth) };
        ToolTip.SetTip(grip, "Drag to resize the FX area · double-click resets");
        double startY = 0, startShare = 0, strip = 1;
        bool dragging = false;
        grip.PointerEntered += (_, _) => line.Background = NotaPalette.Accent;
        grip.PointerExited += (_, _) => { if (!dragging) line.Background = NotaPalette.Seam; };
        grip.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed) return;
            e.Handled = true;
            if (e.ClickCount == 2) { SetFaderShare(0, save: true); return; }
            dragging = true;
            startY = e.GetPosition(this).Y;
            startShare = FaderShare;
            strip = Math.Max(1, _stripsScroller.Bounds.Height - RowPad);
            e.Pointer.Capture(grip);
        };
        grip.PointerMoved += (_, e) =>
        {
            if (!dragging) return;
            double dy = e.GetPosition(this).Y - startY;
            SetFaderShare(Math.Clamp(startShare - dy / strip, 0.3, 0.92), save: false);
        };
        grip.PointerReleased += (_, e) =>
        {
            if (!dragging) return;
            dragging = false;
            line.Background = NotaPalette.Seam;
            e.Pointer.Capture(null);
            SetFaderShare(FaderShare, save: true);
        };
        return grip;
    }

    private void SetFaderShare(double share, bool save)
    {
        var settings = SplitSettings;
        settings.Current.MixerFaderShare = share;
        if (save) settings.Save();
        FitHeight();
    }

    private string FxSignature(int trackId)
    {
        int n = _engine.TrackDeviceCount(trackId);
        var sb = new StringBuilder();
        sb.Append(n);
        for (int i = 0; i < n; i++) sb.Append('|').Append(_engine.DeviceName(trackId, i)).Append(_engine.DeviceBypassed(trackId, i) ? '0' : '1');
        return sb.ToString();
    }

    private void FillFx(FxSection sec)
    {
        int id = sec.TrackId;
        sec.Slots.Children.Clear();
        int n = _engine.TrackDeviceCount(id);
        for (int i = 0; i < n; i++)
            sec.Slots.Children.Add(FxSlot(id, i, _engine.DeviceName(id, i), _engine.DeviceBypassed(id, i), _engine.TrackDeviceBuiltinKind(id, i) < 0));
        sec.Slots.Children.Add(FxSlot(id, -1, "", false, false));   // the empty slot: open the chain
        sec.Signature = FxSignature(id);
    }

    // One insert slot: Logic's filled name plate; dim when bypassed; empty (outlined) at the end.
    private Border FxSlot(int trackId, int index, string name, bool bypassed, bool plugin)
    {
        bool empty = index < 0;
        string shown = name.StartsWith("Nota ", StringComparison.Ordinal) ? name.Substring(5) : name;
        var text = new TextBlock
        {
            Text = empty ? "" : shown, FontSize = 8.5, FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
        };
        var fill = NotaPalette.Wash(NotaPalette.Steel, 0x55);
        var hover = NotaPalette.Wash(NotaPalette.Steel, 0x80);
        var b = new Border
        {
            Height = FxSlotH, CornerRadius = NotaRadius.Field, BorderThickness = new Thickness(1), Padding = new Thickness(3, 0),
            Child = text, Cursor = new Cursor(StandardCursorType.Hand),
        };
        void Paint(bool over)
        {
            if (empty)
            {
                b.Background = over ? NotaPalette.SurfaceHover : NotaPalette.SurfaceInset;
                b.BorderBrush = NotaPalette.Seam;
                return;
            }
            b.Background = bypassed ? NotaPalette.SurfaceInset : over ? hover : fill;
            b.BorderBrush = bypassed ? NotaPalette.Seam : NotaPalette.Steel;
            text.Foreground = bypassed ? NotaPalette.TextDisabled : NotaPalette.TextHeading;
        }
        Paint(false);
        ToolTip.SetTip(b, empty ? "Open this track's devices" : (plugin ? $"{name} — click to open its window" : $"{name} — click to show it in Devices") + (bypassed ? " (off)" : ""));
        b.PointerEntered += (_, _) => Paint(true);
        b.PointerExited += (_, _) => Paint(false);
        b.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(b).Properties.IsLeftButtonPressed) return;
            e.Handled = true;
            FxSlotClicked?.Invoke(trackId, index);
        };
        return b;
    }

    // Every ~half second: a strip whose effects changed (added, removed, renamed, bypassed)
    // rebuilds its slots. Cheap: names are read only for the strips on screen.
    private void SyncFx()
    {
        if (++_fxTick < 15) return;
        _fxTick = 0;
        foreach (var sec in _fxSections)
        {
            if (sec.TrackId == int.MinValue || !sec.Host.IsEffectivelyVisible) continue;
            if (FxSignature(sec.TrackId) != sec.Signature) FillFx(sec);
        }
    }

    // ---- title, sends --------------------------------------------------------

    // Ableton's title bar: the whole header in the track colour, the name in readable ink.
    private static (IBrush Fill, IBrush Ink) TitleColours(IBrush color)
    {
        if (color is SolidColorBrush s) return (s, NotaPalette.InkOn(s));
        return (color, NotaPalette.TextPrimary);
    }

    // Sends: knob A on the left, knob B lower on the right under the "Sends" label.
    private Control AbletonSends(int id, int returns)
    {
        Control Cell(int bus)
        {
            string letter = ((char)('A' + bus)).ToString();
            var stack = new StackPanel { Spacing = 0, HorizontalAlignment = HorizontalAlignment.Center };
            if (bus < returns)
            {
                var knob = new Knob(_engine.GetTrackSend(id, bus), 1.0) { Inline = true, Accent = true, Default = 0, Format = v => NotaNum.Pct(v) };
                int b = bus;
                SendControl.Attach(knob, _engine, id, b);
                ValueEntry.Attach(knob, Loc.F("common.send", (char)('A' + b)));
                ToolTip.SetTip(knob, Loc.F("common.send", (char)('A' + b)));
                _sendKnobs.Add((id, b, knob));
                stack.Children.Add(knob);
            }
            else
            {
                stack.Children.Add(new Border { Width = Knob.SizeInline, Height = Knob.SizeInline, CornerRadius = new CornerRadius(Knob.SizeInline / 2), BorderBrush = NotaPalette.TrackOff, BorderThickness = new Thickness(2) });
            }
            stack.Children.Add(new TextBlock { Text = letter, FontSize = 8, FontWeight = FontWeight.SemiBold, Foreground = TextSecondary, HorizontalAlignment = HorizontalAlignment.Center });
            return stack;
        }

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
        var left = Cell(0);
        left.VerticalAlignment = VerticalAlignment.Top;
        grid.Children.Add(left);
        var right = new StackPanel { Spacing = 0, VerticalAlignment = VerticalAlignment.Top };
        right.Children.Add(new TextBlock { Text = "Sends", FontSize = 8.5, FontWeight = FontWeight.SemiBold, Foreground = TextPrimary, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 1) });
        right.Children.Add(Cell(1));
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        return new Border { Height = AbletonSendsH, BorderBrush = BorderInner, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(4, 3), Child = grid };
    }

    // ---- peak box, volume box, main section --------------------------------

    // Ableton's peak box: the loudest peak since the last click, in dB; red once it clips.
    private sealed class PeakBox
    {
        public readonly Border Box;
        private readonly TextBlock _text;
        private double _held = double.NegativeInfinity;

        public PeakBox()
        {
            _text = new TextBlock { Text = "−inf", FontSize = 8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = NotaPalette.TextSecondary };
            _text.BindResource(TextBlock.FontFamilyProperty, "Font.Measure");
            Box = new Border
            {
                Height = 15, CornerRadius = new CornerRadius(7.5), Background = NotaPalette.SurfaceInset, BorderBrush = NotaPalette.Seam,
                BorderThickness = new Thickness(1), Child = _text, Cursor = new Cursor(StandardCursorType.Hand),
            };
            ToolTip.SetTip(Box, "Peak level — click to reset");
            Box.PointerPressed += (_, e) => { e.Handled = true; _held = double.NegativeInfinity; Paint(); };
        }

        public void Push(NotaMeter m)
        {
            float p = Math.Max(m.PeakL, m.PeakR);
            if (p <= 1e-5f) return;
            double db = AudioMath.LinToDb(p);
            if (db <= _held + 0.05) return;
            _held = db;
            Paint();
        }

        private void Paint()
        {
            bool clip = _held >= 0;
            _text.Text = double.IsNegativeInfinity(_held) ? "−inf" : _held.ToString(_held >= 0 ? "+0.0" : "0.0").Replace('-', '−');
            Box.Background = clip ? NotaPalette.MeterOver : NotaPalette.SurfaceInset;
            _text.Foreground = clip ? NotaPalette.InkOn(NotaPalette.MeterOver) : NotaPalette.TextSecondary;
        }
    }

    // The volume box under the peak box: the dB field in a rounded well.
    private static Control VolumeBox(Control dbNum)
    {
        if (dbNum is Layoutable l) { l.HorizontalAlignment = HorizontalAlignment.Stretch; }
        if (dbNum is DragNumber dn) dn.Width = double.NaN;
        return new Border
        {
            Height = 17, CornerRadius = NotaRadius.Field, Background = NotaPalette.SurfaceInset, BorderBrush = NotaPalette.Seam,
            BorderThickness = new Thickness(1), Child = dbNum, Padding = new Thickness(1, 0),
        };
    }

    // The main section for a track, a return or the master (id < 0), wired like FaderRow/CompactLevel.
    private Control AbletonMain(int id, float vol, Control pan, Control? buttons)
    {
        var fader = new MeterFader(vol, slim: true) { HorizontalAlignment = HorizontalAlignment.Right };
        var dbNum = DbField(vol);
        ToolTip.SetTip(dbNum, Loc.T("mixer.set_the_gain_drag_or"));
        void SetVolume(double v) { if (id < 0) SetMasterVolume?.Invoke((float)v); else _engine.SetTrackVolume(id, (float)v); }
        if (id < 0) { _masterMeterFader = fader; _masterDb = dbNum; }
        else { var sync = SyncOf(id); sync.MeterFader = fader; sync.Db = dbNum; }
        var undo = new MixGesture(_engine, id < 0 ? MixTarget.Master : MixTarget.Volume(id));
        fader.GestureBegin += undo.Begin;
        dbNum.GestureBegin += undo.Begin;
        Action<double> setVol = SetVolume;
        fader.ValueChanged += v => { undo.Change(v, setVol); dbNum.Value = LinToDb(v); };
        dbNum.ValueChanged += d => { double v = DbToLin(d); undo.Change(v, setVol); fader.SetValueExternal(v); };
        if (id > 0)
        {
            fader.GestureBegin += () => _engine.BeginAutomationWrite(id, AutomationTarget.Volume, -1, -1, "");
            fader.GestureEnd   += () => _engine.EndAutomationWrite(id, AutomationTarget.Volume, -1, -1, "");
        }
        fader.GestureEnd += undo.End;
        dbNum.GestureEnd += undo.End;
        MidiLearn.Bind(fader, id > 0 ? MidiTarget.TrackVolume(id) : MidiTarget.MasterVolume, id > 0 ? "Track Volume" : "Master Volume");
        ValueEntry.Attach(fader, fader.EntryField(Loc.T("common.volume"), v => NotaNum.GainDb(v, signed: true), 1.0));

        var peak = new PeakBox();
        _meters.Add((id, fader, m => { fader.Push(m); peak.Push(m); }));

        var left = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 3, 0) };
        var top = new StackPanel { Spacing = 3, Children = { peak.Box, VolumeBox(dbNum) } };
        DockPanel.SetDock(top, Dock.Top);
        left.Children.Add(top);
        var bottom = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
        pan.HorizontalAlignment = HorizontalAlignment.Center;
        bottom.Children.Add(pan);
        if (buttons is not null) bottom.Children.Add(buttons);
        DockPanel.SetDock(bottom, Dock.Bottom);
        left.Children.Add(bottom);

        var grid = new Grid { Height = _faderH, ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(5, 8) };
        grid.Children.Add(left);
        Grid.SetColumn(fader, 1);
        grid.Children.Add(fader);
        _faderGrids.Add(grid);
        return grid;
    }

    // The pan knob alone (Ableton shows the knob only), wired as PanRow.
    private Control AbletonPan(int id, float pan, bool isGroup = false, bool master = false)
    {
        var knob = new PanKnob(pan);
        if (master) _masterPan = knob;
        else if (id > 0) SyncOf(id).Pan = knob;
        var undo = new MixGesture(_engine, MixTarget.Pan(id));
        knob.GestureBegin += undo.Begin;
        Action<double> setPan = p => _engine.SetTrackPan(id, (float)p);
        knob.PanChanged += p => undo.Change(p, setPan);
        ValueEntry.Attach(knob, knob.EntryField(Loc.T("common.pan"), NotaNum.Pan));
        ToolTip.SetTip(knob, Loc.T("common.pan"));
        if (id > 0)
        {
            knob.GestureBegin += () => _engine.BeginAutomationWrite(id, AutomationTarget.Pan, -1, -1, "");
            knob.GestureEnd   += () => _engine.EndAutomationWrite(id, AutomationTarget.Pan, -1, -1, "");
            if (!master) MidiLearn.Bind(knob, MidiTarget.TrackPan(id), "Track Pan");
        }
        knob.GestureEnd += undo.End;
        if (!isGroup) return knob;
        var bal = Tag("BAL", 7, 0.84, 11, Loc.T("mixer.groups_keep_a_unity_centre"));
        bal.IsVisible = _engine.PanLaw == PanLaw.Stereo;
        bal.HorizontalAlignment = HorizontalAlignment.Center;
        _balBadges.Add(bal);
        return new StackPanel { Spacing = 2, Children = { knob, bal } };
    }

    // M, S, (Cue), Arm, (Link) stacked as in Ableton's narrow strips.
    private Control AbletonButtons(int id, NotaTrackInfo ti, bool isReturn)
    {
        var stack = new StackPanel { Spacing = 3, HorizontalAlignment = HorizontalAlignment.Center };
        var sync = SyncOf(id);
        var mute = Toggle("M", false, ti.Muted != 0, v => _engine.SetTrackMute(id, v), out sync.Mute);
        var solo = Toggle("S", false, ti.Soloed != 0, v => _engine.SetTrackSolo(id, v), out sync.Solo);
        MidiLearn.Bind(mute, MidiTarget.TrackMute(id), "Mute");
        MidiLearn.Bind(solo, MidiTarget.TrackSolo(id), "Solo");
        void Size(Border k) { k.Width = 26; k.HorizontalAlignment = HorizontalAlignment.Center; stack.Children.Add(k); }
        Size(mute);
        Size(solo);
        if (_builtCueShown) Size(CueToggle(id, out sync.Cue));
        if (!isReturn) Size(ArmToggle(ti.Armed != 0, (v, additive) => TrackArming.Set(_engine, id, v, additive), out sync.Arm));
        if (ti.IsGroup) { Size(LinkKey(id, out var linkSync)); sync.Link = linkSync; }
        else sync.Link = null;
        return stack;
    }

    // Each tick: send knobs follow the engine (Sends card, Session mixer, automation), and the FX
    // slots follow the track's chain.
    private void SyncSendKnobs()
    {
        foreach (var (id, bus, knob) in _sendKnobs)
        {
            if (knob.Dragging) continue;
            double v = _engine.GetTrackSend(id, bus);
            if (Math.Abs(knob.Value - v) > 1e-3) knob.Value = v;
        }
        SyncFx();
    }
}
