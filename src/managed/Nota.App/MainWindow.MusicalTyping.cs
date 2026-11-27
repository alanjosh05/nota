// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Egor Khindikaynen (Nota). See LICENSES/ for license terms.
//
// Local change (personal build): the Musical Typing window (see MusicalTypingWindow.cs).
// ⌘K or the toolbar's keyboard button shows / hides it. While it is open the typing keys gain
// Logic's extras: L ; ' (and O P) extend the piano to F above, 1/2 bend, 3–8 modulation, Tab
// sustain. Notes go through the same live input as the typing keys (the armed track).

using System;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Nota.Application;

namespace Nota.App;

public partial class MainWindow
{
    private MusicalTypingWindow? _typingWin;
    private DispatcherTimer? _typingTitleTimer;
    private bool _typingUpHooked;
    private float _typingBend;
    private int _typingMod = 3;
    private bool _typingSustain;
    private int _typingMousePitch = -1;

    // The extra keys while the window is open: (key, semitone from the A key's C).
    private static readonly (Key Key, int Semi)[] TypingExtraNotes =
        { (Key.L, 14), (Key.O, 13), (Key.P, 15), (Key.OemSemicolon, 16), (Key.OemQuotes, 17) };
    private static readonly float[] TypingModValues = { 0f, 0.25f, 0.4f, 0.55f, 0.75f, 1f };   // keys 3..8

    private void OnToggleTypingButton(object? sender, RoutedEventArgs e)
    {
        ToggleMusicalTyping();
        TypingToggle.IsChecked = _typingWin is not null;
    }

    internal void ToggleMusicalTyping()
    {
        if (_typingWin is not null) { _typingWin.Close(); return; }
        if (!_typingUpHooked)
        {
            AddHandler(KeyUpEvent, (_, e) => HandleTypingKeyUpTunnel(e), RoutingStrategies.Tunnel);
            _typingUpHooked = true;
        }
        var view = new MusicalTypingView
        {
            Octave = () => _typingOctave,
            Velocity = () => _typingVelocity,
            Bend = () => _typingBend,
            ModStep = () => _typingMod,
            Sustain = () => _typingSustain,
            HeldNotes = buf => Engine.LiveHeldNotes(buf),
            ShiftOctave = ShiftTypingOctave,
            ShiftVelocity = ShiftTypingVelocity,
            PressNote = (semi, down) =>
            {
                if (down)
                {
                    _typingMousePitch = Math.Clamp(MusicalTypingView.BasePitch + _typingOctave * 12 + semi, 0, 127);
                    Engine.NoteOn(_typingMousePitch, _typingVelocity / 127f);
                }
                else if (_typingMousePitch >= 0) { Engine.NoteOff(_typingMousePitch); _typingMousePitch = -1; }
            },
            PressBend = (dir, down) => SetTypingBend(down ? dir : 0),
            PickMod = SetTypingMod,
            PressSustain = SetTypingSustain,
        };
        var win = new MusicalTypingWindow(this, view);
        void Retitle() => win.SetTrackName(TypingTargetName());
        Retitle();
        _typingTitleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _typingTitleTimer.Tick += (_, _) => Retitle();
        _typingTitleTimer.Start();
        win.Closed += (_, _) =>
        {
            _typingTitleTimer?.Stop();
            _typingTitleTimer = null;
            if (_typingMousePitch >= 0) { Engine.NoteOff(_typingMousePitch); _typingMousePitch = -1; }
            SetTypingBend(0);
            SetTypingSustain(false);
            _typingWin = null;
            TypingToggle.IsChecked = false;
        };
        _typingWin = win;
        TypingToggle.IsChecked = true;
        win.Show(this);
        Activate();   // keep typing in the main window; the panel just shows what is played
    }

    // The armed track(s) the typed notes reach.
    private string TypingTargetName()
    {
        string? first = null;
        int count = 0;
        for (int i = 0; i < Engine.TrackCount; i++)
        {
            if (!Engine.TryGetTrackInfo(i, out var t) || t.Armed == 0) continue;
            count++;
            first ??= TrackNames.Of(Engine, t);
        }
        return count == 0 ? "no track armed" : count == 1 ? first! : $"{first} +{count - 1}";
    }

    private void SetTypingBend(float v)
    {
        if (Math.Abs(_typingBend - v) < 1e-4f) return;
        _typingBend = v;
        Engine.SendController(MidiController.PitchWheel, v);
    }

    private void SetTypingMod(int step)
    {
        _typingMod = Math.Clamp(step, 3, 8);
        Engine.SendController(MidiController.ModWheel, TypingModValues[_typingMod - 3]);
    }

    private void SetTypingSustain(bool on)
    {
        if (_typingSustain == on) return;
        _typingSustain = on;
        Engine.SendController(MidiController.Sustain, on ? 1f : 0f);
    }

    private static bool TypingBare(KeyEventArgs e)
        => (e.KeyModifiers & (KeyModifiers.Meta | KeyModifiers.Control | KeyModifiers.Alt)) == 0
           && e.Source is not (Avalonia.Controls.TextBox or Avalonia.Controls.NumericUpDown);

    // Tunnel key-down, before anything else: ⌘K, and the window's extra keys while it is open.
    private bool TypingKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.K && e.KeyModifiers == KeyModifiers.Meta)
        {
            if (_heldKeys.Add(e.Key)) ToggleMusicalTyping();
            e.Handled = true;
            return true;
        }
        if (_typingWin is null || !TypingBare(e)) return false;
        if (e.Key == Key.Tab) { SetTypingSustain(true); e.Handled = true; return true; }
        if (e.Key is Key.D1 or Key.D2) { SetTypingBend(e.Key == Key.D1 ? -1 : 1); e.Handled = true; return true; }
        if (e.Key is >= Key.D3 and <= Key.D8) { SetTypingMod(e.Key - Key.D0); e.Handled = true; return true; }
        foreach (var (key, semi) in TypingExtraNotes)
        {
            if (e.Key != key) continue;
            if (_heldKeys.Add(e.Key))
            {
                int pitch = Math.Clamp(MusicalTypingView.BasePitch + semi + _typingOctave * 12, 0, 127);
                _heldNotePitch[e.Key] = pitch;
                Engine.NoteOn(pitch, _typingVelocity / 127f);
            }
            e.Handled = true;
            return true;
        }
        return false;
    }

    internal void HandleTypingKeyUpTunnel(KeyEventArgs e)
    {
        if (e.Key == Key.Tab && _typingSustain) { SetTypingSustain(false); e.Handled = true; }
        else if (e.Key is Key.D1 or Key.D2 && _typingBend != 0) { SetTypingBend(0); e.Handled = true; }
        if (e.Handled) _heldKeys.Remove(e.Key);
    }
}
