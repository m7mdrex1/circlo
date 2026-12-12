using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;

namespace Circlo
{
    internal static class AppUpdate
    {
        private const string Repo = "m7mdrex1/circlo", Asset = "Circlo-Portable.zip";
        private const long MaxDownload = 256L * 1024 * 1024;
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };
        private static readonly Version Current = typeof(AppUpdate).Assembly.GetName().Version;
        public static string VersionText => Current.ToString(3);
        public static bool Busy { get; private set; }
        public static string Status { get; private set; } = "Get the latest Circlo release from GitHub.";
        public static event Action Changed;

        static AppUpdate() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("Circlo/" + VersionText);

        private static void Report(string status)
        {
            Status = status;
            Changed?.Invoke();
        }

        public static async Task<bool> CheckAsync()
        {
            if (Busy) return false;
            Busy = true;
            string stage = null;
            bool handedOff = false;
            Report("Checking for updates…");
            try
            {
                using var release = JsonDocument.Parse(await Http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest"));
                var data = release.RootElement;
                string tag = data.GetProperty("tag_name").GetString();
                if (tag == null || !tag.StartsWith('v') || !Version.TryParse(tag[1..], out var version)
                    || version.Build < 0 || version.Revision >= 0 || tag != $"v{version}")
                    throw new InvalidDataException("The latest release has an invalid version.");
                if (new Version(version.Major, version.Minor, version.Build, 0) <= Current)
                {
                    Report("You’re up to date.");
                    return false;
                }

                if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "coreclr.dll")))
                    throw new InvalidOperationException("In-app updates are available for the packaged Windows build.");

                var asset = data.GetProperty("assets").EnumerateArray()
                    .FirstOrDefault(a => a.GetProperty("name").GetString() == Asset);
                if (asset.ValueKind == JsonValueKind.Undefined)
                    throw new InvalidDataException("The release is missing its Windows update package.");
                string digest = asset.TryGetProperty("digest", out var hash) ? hash.GetString() : null;
                long size = asset.GetProperty("size").GetInt64();
                if (digest == null || !digest.StartsWith("sha256:", StringComparison.Ordinal) || digest.Length != 71
                    || size <= 0 || size > MaxDownload)
                    throw new InvalidDataException("The release is missing valid package verification details.");

                stage = Directory.CreateTempSubdirectory("Circlo-update-").FullName;
                string zip = Path.Combine(stage, Asset), package = Path.Combine(stage, "package");
                Report($"Downloading Circlo {version}…");
                using var timeout = new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(5));
                using (var response = await Http.GetAsync($"https://github.com/{Repo}/releases/download/{tag}/{Asset}",
                    HttpCompletionOption.ResponseHeadersRead, timeout.Token))
                {
                    response.EnsureSuccessStatusCode();
                    if (response.RequestMessage.RequestUri.Scheme != Uri.UriSchemeHttps)
                        throw new InvalidDataException("GitHub redirected the download away from HTTPS.");
                    using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
                    await using var output = File.Create(zip);
                    var buffer = new byte[81920];
                    long received = 0;
                    int read;
                    while ((read = await input.ReadAsync(buffer, timeout.Token)) > 0)
                    {
                        received += read;
                        if (received > size) throw new InvalidDataException("The update download exceeded its published size.");
                        await output.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
                    }
                    if (received != size) throw new InvalidDataException("The update download was incomplete.");
                }

                Report($"Verifying Circlo {version}…");
                using (var stream = File.OpenRead(zip))
                {
                    string actual = Convert.ToHexString(await SHA256.HashDataAsync(stream));
                    if (!actual.Equals(digest[7..], StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("The download did not match GitHub’s checksum.");
                }
                await Task.Run(() => ZipFile.ExtractToDirectory(zip, package));
                foreach (string file in new[] { "Circlo.exe", "Circlo.dll", "Circlo.deps.json", "Circlo.runtimeconfig.json", "coreclr.dll" })
                    if (!File.Exists(Path.Combine(package, file)))
                        throw new InvalidDataException("The update package is incomplete.");
                if (AssemblyName.GetAssemblyName(Path.Combine(package, "Circlo.dll")).Version.ToString(3) != version.ToString(3))
                    throw new InvalidDataException("The package version does not match the release.");
                if (ArabicOcrInstall.IsBusy)
                    throw new InvalidOperationException("Wait for Arabic recognition setup to finish, then check again.");

                var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = stage
                };
                string script = Path.Combine(stage, "ApplyUpdate.ps1");
                using (var resource = typeof(AppUpdate).Assembly.GetManifestResourceStream("Circlo.ApplyUpdate.ps1"))
                using (var output = File.Create(script))
                    resource.CopyTo(output);
                foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script,
                    Environment.ProcessId.ToString(), Environment.ProcessPath })
                    start.ArgumentList.Add(arg);
                Report($"Installing Circlo {version}. The app will reopen shortly.");
                using var helper = Process.Start(start) ?? throw new InvalidOperationException("Circlo couldn’t start the installer.");
                handedOff = true;
                return true;
            }
            catch (InvalidDataException ex) { Report(ex.Message); }
            catch (InvalidOperationException ex) { Report(ex.Message); }
            catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException
                or System.ComponentModel.Win32Exception or OperationCanceledException or JsonException or BadImageFormatException
                or System.Collections.Generic.KeyNotFoundException)
            {
                Report("The update could not be prepared. Check your connection and folder permissions, then try again.");
            }
            finally
            {
                if (!handedOff)
                {
                    if (stage != null)
                    {
                        try { Directory.Delete(stage, recursive: true); }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                    }
                    Busy = false;
                    Changed?.Invoke();
                }
            }
            return false;
        }
    }
}
