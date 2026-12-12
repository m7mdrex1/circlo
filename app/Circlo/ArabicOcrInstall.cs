using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Threading.Tasks;

namespace Circlo
{
    internal enum ArabicOcrState { Ready, AwaitingApproval, Installing, Installed, ReopenCirclo, RestartWindows, Cancelled, Failed }

    internal static class ArabicOcrInstall
    {
        internal const string WorkerArgument = "--install-arabic-ocr";
        private const int Cancelled = 1223, RestartRequired = 3010;

        public static ArabicOcrState State { get; private set; }
        public static bool IsBusy => State is ArabicOcrState.AwaitingApproval or ArabicOcrState.Installing;
        public static event Action Changed;

        public static void Refresh()
        {
            if (!IsBusy && State != ArabicOcrState.RestartWindows && IsAvailable())
                SetState(ArabicOcrState.Installed);
        }

        public static async Task InstallAsync()
        {
            if (IsBusy || State is ArabicOcrState.Installed or ArabicOcrState.ReopenCirclo or ArabicOcrState.RestartWindows) return;
            if (IsAvailable()) { SetState(ArabicOcrState.Installed); return; }

            SetState(ArabicOcrState.AwaitingApproval);
            try
            {
                using var worker = await Task.Run(() => Process.Start(new ProcessStartInfo(Environment.ProcessPath, WorkerArgument)
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden
                }));
                if (worker == null) { SetState(ArabicOcrState.Failed); return; }
                SetState(ArabicOcrState.Installing);
                await worker.WaitForExitAsync();
                SetState(worker.ExitCode switch
                {
                    0 => IsAvailable() ? ArabicOcrState.Installed : ArabicOcrState.ReopenCirclo,
                    RestartRequired => ArabicOcrState.RestartWindows,
                    _ => ArabicOcrState.Failed
                });
            }
            catch (Win32Exception ex)
            {
                SetState(ex.NativeErrorCode == Cancelled ? ArabicOcrState.Cancelled : ArabicOcrState.Failed);
            }
        }

        private static bool IsAvailable()
        {
            try
            {
                return Ocr.InstalledLanguages().Any(tag =>
                    tag.Equals("ar", StringComparison.OrdinalIgnoreCase) || tag.StartsWith("ar-", StringComparison.OrdinalIgnoreCase));
            }
            catch (System.Runtime.InteropServices.COMException) { return false; }
        }

        private static void SetState(ArabicOcrState state)
        {
            if (State == state) return;
            State = state;
            Changed?.Invoke();
        }

        // This entry point runs before tray initialization and accepts only the fixed Arabic capability.
        internal static int InstallAsAdministrator()
        {
            using var identity = WindowsIdentity.GetCurrent();
            if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return 740;
            try
            {
                using var dism = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "dism.exe"),
                    "/Online /Add-Capability /CapabilityName:Language.OCR~~~ar-SA~0.0.1.0 /NoRestart /Quiet")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                if (dism == null) return 1;
                dism.WaitForExit();
                return dism.ExitCode;
            }
            catch (Win32Exception ex) { return ex.NativeErrorCode; }
        }
    }
}
