// Circlo-Setup.exe: a tiny self-extracting installer. Compiled by publish-portable.ps1 with the
// .NET Framework csc.exe that ships with Windows, so it runs on any Windows 10/11 PC.
// It carries install.ps1 and circlo.tar.xz as embedded resources, unpacks them to a temp folder,
// runs the install script, then cleans up.
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;

class Setup
{
    [STAThread]
    static int Main()
    {
        string dir = Path.Combine(Path.GetTempPath(), "CircloSetup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            foreach (var name in new[] { "install.ps1", "circlo.tar.xz" })
                using (var s = asm.GetManifestResourceStream(name))
                using (var f = File.Create(Path.Combine(dir, name)))
                    s.CopyTo(f);

            var psi = new ProcessStartInfo("powershell.exe",
                "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + Path.Combine(dir, "install.ps1") + "\"")
            { UseShellExecute = false, CreateNoWindow = true };
            using (var p = Process.Start(psi))
            {
                p.WaitForExit();
                return p.ExitCode;
            }
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
