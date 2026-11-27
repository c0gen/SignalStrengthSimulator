using System;
using System.Windows.Input;

namespace SignalStrength;

internal sealed class WheelZoomGesture
{
    private const int StepIntervalMs = 180;
    private const int GestureGapMs = 350;
    private int accumulated, direction, lastInput, lastStep;
    private bool stepped;

    internal int TakeStep(int delta, int timestamp)
    {
        if (delta == 0) return 0;
        int sign = Math.Sign(delta);
        if (unchecked((uint)(timestamp - lastInput)) > GestureGapMs) Reset();
        if (sign != direction) accumulated = 0;
        direction = sign;
        lastInput = timestamp;

        // Some precision touchpads emit small deltas, others send full detents in a burst.
        // Discard momentum during the cooldown so lifting off never leaves a queue of zooms.
        if (stepped && unchecked((uint)(timestamp - lastStep)) < StepIntervalMs) return 0;
        int notch = Mouse.MouseWheelDeltaForOneLine;
        accumulated += Math.Clamp(delta, -notch, notch);
        if (Math.Abs(accumulated) < notch) return 0;
        accumulated -= sign * notch;
        stepped = true;
        lastStep = timestamp;
        return sign;
    }

    internal void Reset()
    {
        accumulated = direction = 0;
        stepped = false;
    }
}
