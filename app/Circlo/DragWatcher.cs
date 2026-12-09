using System;
using System.Windows.Threading;

namespace Circlo
{
    /// <summary>
    /// Watches the global mouse/keyboard for a file drag (left button held and moving) and opens the
    /// file wheel when the user presses the configured trigger: by default the middle mouse button
    /// (scroll-wheel click). While the wheel is open, scrolling or the trigger again switches mode.
    /// By default only drags that start in File Explorer or on the desktop count, so dragging inside
    /// other apps and games never shows the wheel.
    /// </summary>
    public class DragWatcher
    {
        private const int DragThreshold = 10;
        private IntPtr _mouseHook, _keyHook;
        private readonly Native.HookProc _mouseProc, _keyProc; // keep delegates alive
        private bool _down, _dragging, _swallowMiddleUp, _keyHeld;
        private Native.POINT _downPt;
        private IntPtr _downWindow;
        private bool? _fromExplorer;   // resolved lazily, only when a trigger is pressed
        private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;

        public DragWatcher() { _mouseProc = MouseProc; _keyProc = KeyProc; }

        public void Start()
        {
            var mod = Native.GetModuleHandle(null);
            _mouseHook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _mouseProc, mod, 0);
            _keyHook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _keyProc, mod, 0);
        }

        public void Stop()
        {
            if (_mouseHook != IntPtr.Zero) Native.UnhookWindowsHookEx(_mouseHook);
            if (_keyHook != IntPtr.Zero) Native.UnhookWindowsHookEx(_keyHook);
        }

        /// <summary>True when the current drag may open the wheel (started in Explorer / on the desktop if required).</summary>
        private bool DragAllowed()
        {
            var s = AppSettings.Current;
            if (!_dragging || s.WheelTrigger == WheelTrigger.Off) return false;
            if (!s.WheelOnlyFromExplorer) return true;
            _fromExplorer ??= Native.ProcessNameOf(_downWindow) == "explorer.exe";
            return _fromExplorer.Value;
        }

        /// <summary>First press opens the wheel; pressing again (or scrolling) switches to the next mode.</summary>
        private void OpenOrCycle(int direction = 1) =>
            _ui.BeginInvoke(new Action(() => { if (WheelWindow.IsOpen) WheelWindow.Cycle(direction); else WheelWindow.Open(WheelMode.Convert); }));

        private unsafe IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                var info = *(Native.MSLLHOOKSTRUCT*)lParam;
                switch (wParam.ToInt32())
                {
                    case Native.WM_LBUTTONDOWN:
                        _down = true; _dragging = false; _downPt = info.pt;
                        _downWindow = Native.WindowFromPoint(info.pt); _fromExplorer = null;
                        break;
                    case Native.WM_MOUSEMOVE:
                        if (_down && !_dragging && (Math.Abs(info.pt.X - _downPt.X) > DragThreshold || Math.Abs(info.pt.Y - _downPt.Y) > DragThreshold))
                            _dragging = true;
                        break;
                    case Native.WM_LBUTTONUP:
                        bool wasDragging = _dragging;
                        _down = _dragging = false;
                        if (wasDragging) _ui.BeginInvoke(new Action(WheelWindow.CloseSoon));
                        break;
                    case Native.WM_MBUTTONDOWN:
                        if (AppSettings.Current.WheelTrigger == WheelTrigger.MiddleClick && DragAllowed())
                        {
                            OpenOrCycle();
                            _swallowMiddleUp = true;
                            return (IntPtr)1; // don't let the click reach the window under the cursor
                        }
                        break;
                    case Native.WM_MBUTTONUP:
                        if (_swallowMiddleUp) { _swallowMiddleUp = false; return (IntPtr)1; }
                        break;
                    case Native.WM_MOUSEWHEEL:
                        if (_dragging && WheelWindow.IsOpen)
                        {
                            short delta = (short)((info.mouseData >> 16) & 0xFFFF);
                            OpenOrCycle(delta < 0 ? 1 : -1);
                            return (IntPtr)1; // scrolling switches the wheel's mode instead of scrolling the window
                        }
                        break;
                }
            }
            return Native.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        private unsafe IntPtr KeyProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            var trigger = AppSettings.Current.WheelTrigger;
            if (nCode >= 0 && trigger is WheelTrigger.Shift or WheelTrigger.Ctrl or WheelTrigger.Alt)
            {
                int msg = wParam.ToInt32();
                var info = *(Native.KBDLLHOOKSTRUCT*)lParam;
                bool match = trigger switch
                {
                    WheelTrigger.Shift => info.vkCode is 0xA0 or 0xA1 or 0x10,
                    WheelTrigger.Ctrl => info.vkCode is 0xA2 or 0xA3 or 0x11,
                    _ => info.vkCode is 0xA4 or 0xA5 or 0x12
                };
                if (match && (msg == Native.WM_KEYDOWN || msg == Native.WM_SYSKEYDOWN))
                {
                    // A held key auto-repeats; only the first press counts.
                    if (!_keyHeld && DragAllowed()) OpenOrCycle();
                    _keyHeld = true;
                }
                else if (match) _keyHeld = false;
            }
            return Native.CallNextHookEx(_keyHook, nCode, wParam, lParam);
        }
    }
}
