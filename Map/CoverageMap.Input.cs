using System;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;

namespace SignalStrength;

public sealed partial class CoverageMap
{
    private readonly MapPanGesture pointer = new();
    private readonly WheelZoomGesture wheel = new();
    private bool keyboardTarget;

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        ShowKeyboardTarget(true);
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        ShowKeyboardTarget(false);
    }

    private void ShowKeyboardTarget(bool visible)
    {
        if (keyboardTarget == visible) return;
        keyboardTarget = visible;
        InvalidateVisual();
    }

    internal void PickAt(Point pixel)
    {
        if (TryGetLocation(pixel, out double lat, out double lon))
            PointPicked?.Invoke(lat, lon);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (IsMouseCaptured) ReleaseMouseCapture();
        ShowKeyboardTarget(false);
        int step = wheel.TakeStep(e.Delta, e.Timestamp);
        if (step != 0) ZoomAt(step, e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        wheel.Reset();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        wheel.Reset();
        Focus();
        ShowKeyboardTarget(false);
        if (CaptureMouse()) pointer.Begin(e.GetPosition(this), new Point(centerX, centerY));
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed) PanIfDragged(e.GetPosition(this));
    }

    private void PanIfDragged(Point pixel)
    {
        if (!pointer.TryPan(pixel, World, out Point center)) return;
        Cursor = Cursors.SizeAll;
        MoveTo(center.X, center.Y);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!IsMouseCaptured) return;
        Point pixel = e.GetPosition(this);
        // A fast drag can release before WPF delivers an intermediate move.
        PanIfDragged(pixel);
        bool pick = pointer.Finish();
        ReleaseMouseCapture();
        if (pick && PresentationSource.FromVisual(this)?.RootVisual is UIElement root &&
            ReferenceEquals(root.InputHitTest(TranslatePoint(pixel, root)), this))
            PickAt(pixel);
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        pointer.Cancel();
        Cursor = Cursors.Cross;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (IsMouseCaptured) ReleaseMouseCapture();
        switch (e.Key)
        {
            case Key.Left: MoveTo(centerX - 100 / World, centerY); break;
            case Key.Right: MoveTo(centerX + 100 / World, centerY); break;
            case Key.Up: MoveTo(centerX, centerY - 100 / World); break;
            case Key.Down: MoveTo(centerX, centerY + 100 / World); break;
            case Key.Add: case Key.OemPlus: ZoomBy(1); break;
            case Key.Subtract: case Key.OemMinus: ZoomBy(-1); break;
            case Key.Home: if (hasTx) SetView(txLat, txLon, 9); break;
            case Key.Enter:
                if (!e.IsRepeat) PickAt(new Point(ActualWidth / 2, ActualHeight / 2));
                break;
            default: base.OnKeyDown(e); return;
        }
        ShowKeyboardTarget(IsKeyboardFocused);
        e.Handled = true;
    }
}

internal sealed class MapPanGesture
{
    private Point? press;
    private Point startCenter, lastPosition;
    private bool dragged;

    internal void Begin(Point pixel, Point center)
    {
        press = lastPosition = pixel;
        startCenter = center;
        dragged = false;
    }

    internal bool TryPan(Point pixel, double worldSize, out Point center)
    {
        center = default;
        if (press is not Point origin || pixel == lastPosition) return false;
        Vector delta = pixel - origin;
        if (!dragged && Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return false;
        dragged = true;
        lastPosition = pixel;
        center = startCenter - delta / worldSize;
        return true;
    }

    internal bool Finish()
    {
        bool pick = press.HasValue && !dragged;
        Cancel();
        return pick;
    }

    internal void Cancel() => press = null;
}
