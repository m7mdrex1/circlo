using System;
using System.Windows.Threading;

namespace Circlo
{
    /// <summary>Opens the file wheel for a Windows drag without taking focus from the drag source.</summary>
    public sealed class DragWatcher
    {
        private IntPtr _mouseHook, _keyHook;
        private readonly Native.HookProc _mouseProc, _keyProc;
        private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
        private readonly ShellMiddleDrag _middleDrag;
        private bool _ignorePhysicalLeftUp;
        private readonly WheelGesture _gesture = new(
            Math.Max(1, Native.GetSystemMetrics(Native.SM_CXDRAG) / 2),
            Math.Max(1, Native.GetSystemMetrics(Native.SM_CYDRAG) / 2));
        private bool _swallowMiddleUp;
        private uint _heldKey;
        private IntPtr _downWindow;
        private bool? _fromExplorer;

        public DragWatcher()
        {
            _mouseProc = MouseProc;
            _keyProc = KeyProc;
            _middleDrag = new ShellMiddleDrag(_ui);
        }

        public bool Start()
        {
            var mod = Native.GetModuleHandle(null);
            _mouseHook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _mouseProc, mod, 0);
            _keyHook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _keyProc, mod, 0);
            return _mouseHook != IntPtr.Zero;
        }

        public void Stop()
        {
            _middleDrag.Stop();
            if (_mouseHook != IntPtr.Zero) Native.UnhookWindowsHookEx(_mouseHook);
            if (_keyHook != IntPtr.Zero) Native.UnhookWindowsHookEx(_keyHook);
        }

        private bool SourceAllowed()
        {
            if (!AppSettings.Current.WheelOnlyFromExplorer) return true;
            return _fromExplorer ??= Native.ProcessNameOf(_downWindow) == "explorer.exe";
        }

        private void QueueWheel(Native.POINT origin, int direction = 1)
        {
            int drag = _gesture.Id;
            _ui.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (!_gesture.Dragging || drag != _gesture.Id) return;
                WheelWindow.ShowForDrag(drag, origin, direction);
            }));
        }

        private unsafe IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                var info = *(Native.MSLLHOOKSTRUCT*)lParam;
                var trigger = AppSettings.Current.WheelTrigger;
                int message = wParam.ToInt32();
                bool ownInput = info.extra == ShellMiddleDrag.MouseInput.Tag;
                if (ownInput && message is Native.WM_MBUTTONDOWN or Native.WM_MBUTTONUP)
                    return Native.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
                switch (message)
                {
                    case Native.WM_LBUTTONDOWN:
                        if (!ownInput && _middleDrag.IsDragging)
                        {
                            _ignorePhysicalLeftUp = true;
                            return (IntPtr)1;
                        }
                        if (!ownInput) _middleDrag.LeftPressed();
                        _downWindow = Native.WindowFromPoint(info.pt);
                        _fromExplorer = null;
                        _gesture.Begin(info.pt, trigger == WheelTrigger.MiddleClick);
                        break;
                    case Native.WM_MOUSEMOVE:
                        if (!ownInput) _middleDrag.Move(info.pt, _gesture.HorizontalThreshold, _gesture.VerticalThreshold);
                        if (_gesture.Move(info.pt) && trigger == WheelTrigger.MiddleClick && SourceAllowed())
                            QueueWheel(info.pt);
                        break;
                    case Native.WM_LBUTTONUP:
                        if (!ownInput && _ignorePhysicalLeftUp)
                        {
                            _ignorePhysicalLeftUp = false;
                            return (IntPtr)1;
                        }
                        EndDrag();
                        break;
                    case Native.WM_MBUTTONDOWN:
                        bool canArm = trigger == WheelTrigger.MiddleClick && _gesture.LeftDown && SourceAllowed();
                        if (canArm) _gesture.Move(info.pt);
                        if (_gesture.MiddleDown(canArm)) QueueWheel(info.pt);
                        if (canArm || (trigger == WheelTrigger.MiddleClick && !_gesture.LeftDown && _middleDrag.Begin(info.pt)))
                        {
                            _swallowMiddleUp = true;
                            return (IntPtr)1;
                        }
                        break;
                    case Native.WM_MBUTTONUP:
                        _middleDrag.End();
                        _gesture.MiddleUp();
                        if (_swallowMiddleUp) { _swallowMiddleUp = false; return (IntPtr)1; }
                        break;
                    case Native.WM_MOUSEWHEEL:
                        if (_gesture.Dragging && WheelWindow.IsOpenFor(_gesture.Id))
                        {
                            short delta = (short)(info.mouseData >> 16);
                            if (delta != 0) QueueWheel(info.pt, delta < 0 ? 1 : -1);
                            return (IntPtr)1;
                        }
                        break;
                }
            }
            return Native.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        private void EndDrag()
        {
            int drag = _gesture.Id;
            if (_gesture.End())
                _ui.BeginInvoke(DispatcherPriority.Input, new Action(() => WheelWindow.CloseSoon(drag)));
        }

        private unsafe IntPtr KeyProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                int msg = wParam.ToInt32();
                var info = *(Native.KBDLLHOOKSTRUCT*)lParam;
                bool down = msg is Native.WM_KEYDOWN or Native.WM_SYSKEYDOWN;
                if (down && info.vkCode == 0x1B)
                {
                    _middleDrag.End(cancelled: true);
                    if (_gesture.LeftDown) EndDrag();
                }
                else if (down && info.vkCode != _heldKey && MatchesTrigger(info.vkCode, AppSettings.Current.WheelTrigger))
                {
                    _heldKey = info.vkCode;
                    if (_gesture.Dragging && SourceAllowed() && Native.GetCursorPos(out var p)) QueueWheel(p);
                }
                else if ((msg is Native.WM_KEYUP or Native.WM_SYSKEYUP) && info.vkCode == _heldKey)
                    _heldKey = 0;
            }
            return Native.CallNextHookEx(_keyHook, nCode, wParam, lParam);
        }

        private static bool MatchesTrigger(uint key, WheelTrigger trigger) => trigger switch
        {
            WheelTrigger.Shift => key is 0xA0 or 0xA1 or 0x10,
            WheelTrigger.Ctrl => key is 0xA2 or 0xA3 or 0x11,
            WheelTrigger.Alt => key is 0xA4 or 0xA5 or 0x12,
            _ => false
        };
    }

    internal sealed class WheelGesture(int horizontalThreshold, int verticalThreshold)
    {
        private Native.POINT _start;
        private bool _middleHeld, _armed;
        public int Id { get; private set; }
        public bool LeftDown { get; private set; }
        public bool Dragging { get; private set; }
        public int HorizontalThreshold => horizontalThreshold;
        public int VerticalThreshold => verticalThreshold;

        public void Begin(Native.POINT point, bool middleEnabled)
        {
            Id++;
            _start = point;
            LeftDown = true;
            Dragging = false;
            _armed = middleEnabled && _middleHeld;
        }

        public bool Move(Native.POINT point)
        {
            if (!LeftDown || Dragging || (Math.Abs(point.X - _start.X) < horizontalThreshold
                && Math.Abs(point.Y - _start.Y) < verticalThreshold)) return false;
            Dragging = true;
            return _armed;
        }

        public bool MiddleDown(bool canArm)
        {
            _middleHeld = true;
            if (!canArm) return false;
            _armed = true;
            return Dragging;
        }

        public void MiddleUp() => _middleHeld = false;

        public bool End()
        {
            bool dragging = Dragging;
            LeftDown = Dragging = _armed = false;
            return dragging;
        }
    }
}
