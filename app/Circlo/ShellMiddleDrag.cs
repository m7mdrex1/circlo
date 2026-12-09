using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Threading;

namespace Circlo
{
    /// <summary>Lets Explorer own the file payload for a middle-button drag.</summary>
    internal sealed class ShellMiddleDrag(Dispatcher dispatcher)
    {
        private sealed class Press(Native.POINT origin, IntPtr window)
        {
            public Native.POINT Origin { get; } = origin;
            public IntPtr Window { get; } = window;
            public bool Moved { get; set; }
            public bool Started { get; set; }
        }

        private Press _press;
        public bool IsDragging => _press?.Started == true;

        public bool Begin(Native.POINT point)
        {
            var hwnd = ShellWindowAt(point);
            if (hwnd == IntPtr.Zero) return false;
            _press = new Press(point, hwnd);
            return true;
        }

        private static IntPtr ShellWindowAt(Native.POINT point)
        {
            var hwnd = Native.GetAncestor(Native.WindowFromPoint(point), Native.GA_ROOT);
            if (hwnd == IntPtr.Zero) return IntPtr.Zero;
            var name = new StringBuilder(64);
            Native.GetClassName(hwnd, name, name.Capacity);
            return name.ToString() is "CabinetWClass" or "ExploreWClass" or "Progman" or "WorkerW" ? hwnd : IntPtr.Zero;
        }

        public void Move(Native.POINT point, int xThreshold, int yThreshold)
        {
            var press = _press;
            if (press == null || press.Moved || (Math.Abs(point.X - press.Origin.X) < xThreshold
                && Math.Abs(point.Y - press.Origin.Y) < yThreshold)) return;
            press.Moved = true;
            dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => StartExplorerDrag(press)));
        }

        private async void StartExplorerDrag(Press press)
        {
            if (_press != press) return;
            bool file = await Task.Run(() => Native.ProcessNameOf(press.Window) == "explorer.exe" && IsFileItem(press.Origin));
            if (!file || _press != press || AppSettings.Current.WheelTrigger != WheelTrigger.MiddleClick
                || (Native.GetAsyncKeyState(1) & 0x8000) != 0 || ShellWindowAt(press.Origin) != press.Window
                || !Native.GetCursorPos(out var current)) return;

            // Feed Explorer its normal left drag. It supplies the file data, including multi-selection.
            press.Started = true;
            if (!MouseInput.BeginDrag(press.Origin, current)) press.Started = false;
        }

        private static bool IsFileItem(Native.POINT point)
        {
            try
            {
                var item = AutomationElement.FromPoint(new Point(point.X, point.Y));
                bool foundItem = false;
                for (int depth = 0; item != null && depth < 8; depth++, item = TreeWalker.RawViewWalker.GetParent(item))
                {
                    var info = item.Current;
                    if (info.ControlType == ControlType.ListItem || info.ControlType == ControlType.DataItem)
                        foundItem = true;
                    if (info.ClassName is "UIItemsView" or "DUIListView" or "SysListView32")
                        return foundItem;
                }
            }
            catch (ElementNotAvailableException) { }
            catch (COMException) { }
            return false;
        }

        public void LeftPressed()
        {
            if (!IsDragging) _press = null;
        }

        public void End(bool cancelled = false)
        {
            var press = _press;
            _press = null;
            if (press == null) return;
            if (press.Started)
                dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(MouseInput.EndDrag));
            else if (!cancelled && !press.Moved && Native.GetCursorPos(out var current)
                && ShellWindowAt(current) == press.Window)
                dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(MouseInput.ReplayMiddleClick));
        }

        public void Stop()
        {
            var press = _press;
            _press = null;
            if (press?.Started == true) MouseInput.EndDrag();
        }

        internal static class MouseInput
        {
            public static readonly IntPtr Tag = new(0x43495243);
            private const uint MoveAbsolute = 0xC001, NoCoalesce = 0x2000;
            private const uint LeftDown = 2, LeftUp = 4, MiddleDown = 32, MiddleUp = 64;

            [StructLayout(LayoutKind.Sequential)]
            private struct Input
            {
                public uint Type;
                public MouseData Mouse;
            }

            [StructLayout(LayoutKind.Sequential)]
            private struct MouseData
            {
                public int X, Y;
                public uint Data, Flags, Time;
                public IntPtr Extra;
            }

            [DllImport("user32.dll", SetLastError = true)]
            private static extern uint SendInput(uint count, Input[] inputs, int size);

            private static Input Button(uint flags) => new() { Mouse = new() { Flags = flags, Extra = Tag } };

            private static Input Move(Native.POINT point) => new()
            {
                Mouse = new()
                {
                    X = Normalize(point.X, Native.SM_XVIRTUALSCREEN, Native.SM_CXVIRTUALSCREEN),
                    Y = Normalize(point.Y, Native.SM_YVIRTUALSCREEN, Native.SM_CYVIRTUALSCREEN),
                    Flags = MoveAbsolute | NoCoalesce,
                    Extra = Tag
                }
            };

            private static int Normalize(int pixel, int origin, int length) =>
                Math.Clamp((int)((pixel - Native.GetSystemMetrics(origin) + 0.5) * 65536 / Native.GetSystemMetrics(length)), 0, 65535);

            private static uint Send(params Input[] input) => SendInput((uint)input.Length, input, Marshal.SizeOf<Input>());

            public static bool BeginDrag(Native.POINT origin, Native.POINT current)
            {
                // Explorer must see the press between two separate pointer updates.
                if (Send(Move(origin)) != 1) return false;
                bool down = Send(Button(LeftDown)) == 1;
                bool moved = Send(Move(current)) == 1;
                if (down && !moved) EndDrag();
                return down && moved;
            }

            public static void EndDrag() => Send(Button(LeftUp));
            public static void ReplayMiddleClick() => Send(Button(MiddleDown), Button(MiddleUp));
        }
    }
}
