using System;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Circlo
{
    /// <summary>Everything the wheels can do. All processing happens locally.</summary>
    public static class Catalog
    {
        private static readonly string[] ImageExts = { ".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff", ".gif", ".ico", ".heic", ".webp", ".jxr" };
        private static readonly string[] AvExts = { ".mp4", ".mov", ".mkv", ".webm", ".avi", ".wmv", ".mp3", ".m4a", ".wav", ".flac", ".ogg", ".opus", ".aiff", ".wma" };
        private static readonly string[] AudioExts = { ".mp3", ".m4a", ".wav", ".flac", ".ogg", ".opus", ".aiff", ".wma" };

        public static readonly FileMenuGroup[] Groups =
        {
            new("Convert", "\uE8AB", new[]
            {
                Conv("PNG", FileKind.Image, "Image only"),
                Conv("JPG", FileKind.Image, "Image only", ".jpeg"),
                Conv("WEBP", FileKind.Image, "Image only"),
                Conv("TIFF", FileKind.Image, "Image only", ".tif"),
                Conv("GIF", FileKind.Image | FileKind.Video, "Image or video only"),
                Conv("MP4", FileKind.Video, "Video only"),
                Conv("MP3", FileKind.Audio | FileKind.Video, "Audio or video only"),
                Conv("WAV", FileKind.Audio | FileKind.Video, "Audio or video only"),
                new WheelItem("Smaller copy", "Compress the files", fs => Each(fs, Compress),
                    Allowed: FileKind.Image | FileKind.Audio | FileKind.Video, Restriction: "Image, audio or video only")
            }),
            new("Edit image", "\uE70F", new[]
            {
                new WheelItem("Resize 50%", "Halve image dimensions", fs => Each(fs, f => ResizeImage(f, 0.5)), Allowed: FileKind.Image, Restriction: "Image only"),
                new WheelItem("Strip metadata", "Remove embedded camera and GPS details", fs => Each(fs, StripMetadata), Allowed: FileKind.Image, Restriction: "Image only"),
                new WheelItem("Gray", "Make a grayscale copy", fs => Each(fs, Grayscale), Allowed: FileKind.Image, Restriction: "Image only")
            }),
            new("Archive", "\uE7B8", new[]
            {
                new WheelItem("Zip", "Pack the selection into one ZIP", Zip),
                new WheelItem("Unzip", "Extract archives beside the originals", fs => Each(fs, Unzip), Allowed: FileKind.Zip, Restriction: "ZIP archive only")
            }),
            new("File actions", "\uE8B7", new[]
            {
                new WheelItem("Copy", "Copy files for pasting in Explorer", CopyFiles, RunsOnUi: true),
                new WheelItem("Move…", "Move the originals to a folder you pick", MoveFiles, RunsOnUi: true),
                new WheelItem("Copy path", "Copy the full paths as text", fs => Clipboard.SetText(string.Join(Environment.NewLine, fs)), RunsOnUi: true),
                new WheelItem("Shelf", "Keep the files on the floating shelf", fs => ShelfWindow.Instance.Add(fs), RunsOnUi: true),
                new WheelItem("Reveal", "Select the first file in Explorer", fs => Process.Start("explorer.exe", $"/select,\"{fs[0]}\""), RunsOnUi: true),
                new WheelItem("Terminal", "Open a terminal in the containing folder", OpenTerminal, RunsOnUi: true)
            })
        };

        public static FileKind KindOf(string path)
        {
            if (Directory.Exists(path)) return FileKind.Folder;
            if (IsImage(path)) return FileKind.Image;
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (AudioExts.Contains(ext)) return FileKind.Audio;
            if (AvExts.Contains(ext)) return FileKind.Video;
            return ext == ".zip" ? FileKind.Zip : FileKind.Other;
        }

        public static WheelItem FindCommand(string label)
        {
            if (label.Equals("Extract audio", StringComparison.OrdinalIgnoreCase)) label = "MP3";
            if (label.Equals("Compress", StringComparison.OrdinalIgnoreCase)) label = "Smaller copy";
            return Groups.SelectMany(group => group.Items).FirstOrDefault(item =>
                !item.RunsOnUi && item.Label.Equals(label, StringComparison.OrdinalIgnoreCase));
        }

        private static WheelItem Conv(string format, FileKind allowed, string restriction, string alias = null)
        {
            string ext = "." + format.ToLowerInvariant();
            string hint = format is "MP3" or "WAV" ? "Save the audio track" : $"Convert to {format}";
            return new WheelItem(format, hint, fs => Each(fs, f => ConvertTo(f, ext)), Allowed: allowed,
                Restriction: restriction, Extension: ext, AlternateExtension: alias);
        }

        private static void ConvertTo(string src, string ext)
        {
            bool targetIsImage = ImageExts.Contains(ext);
            if (IsImage(src) && targetIsImage && ext != ".webp") { SaveImage(LoadImage(src), Out(src, ext), ext); return; }
            string args = ext switch
            {
                ".mp4" => "-c:v libx264 -preset medium -crf 23 -c:a aac -movflags +faststart -pix_fmt yuv420p",
                ".mp3" => "-vn -q:a 2",
                ".wav" => "-vn",
                ".gif" => "-vf \"fps=12,scale=640:-1:flags=lanczos\" -loop 0",
                _ => ""
            };
            Ffmpeg(src, ext, args);
        }

        // ---------- tools ----------

        private static void Compress(string f)
        {
            if (IsImage(f))
            {
                var img = LoadImage(f);
                double longest = Math.Max(img.PixelWidth, img.PixelHeight);
                if (longest > 2560) img = Scale(img, 2560 / longest);
                SaveImage(img, Out(f, ".jpg", "compressed"), ".jpg", quality: 72);
            }
            else if (AudioExts.Contains(Path.GetExtension(f).ToLowerInvariant()))
                Ffmpeg(f, ".mp3", "-vn -c:a libmp3lame -q:a 5", "compressed");
            else if (IsAv(f)) Ffmpeg(f, ".mp4",
                "-c:v libx264 -preset fast -crf 28 -c:a aac -b:a 128k -pix_fmt yuv420p", "compressed");
            else throw new NotSupportedException($"Can't compress {Path.GetFileName(f)}");
        }

        private static void ResizeImage(string f, double factor)
        {
            RequireImage(f);
            SaveEditedImage(Scale(LoadImage(f), factor), f, "resized");
        }

        private static void StripMetadata(string f)
        {
            RequireImage(f);
            // Re-encoding from decoded pixels writes no EXIF/XMP/GPS blocks.
            SaveEditedImage(LoadImage(f), f, "clean");
        }

        private static void Grayscale(string f)
        {
            RequireImage(f);
            SaveEditedImage(new FormatConvertedBitmap(LoadImage(f), PixelFormats.Gray8, null, 0), f, "gray");
        }

        private static void SaveEditedImage(BitmapSource image, string source, string tag)
        {
            string ext = Path.GetExtension(source).ToLowerInvariant() switch
            {
                ".jpg" or ".jpeg" or ".bmp" or ".tif" or ".tiff" or ".gif" => Path.GetExtension(source),
                _ => ".png"
            };
            SaveImage(image, Out(source, ext, tag), ext);
        }

        private static void Zip(string[] files)
        {
            string dir = Path.GetDirectoryName(files[0]);
            string name = files.Length == 1 ? Path.GetFileNameWithoutExtension(files[0]) : "Archive";
            string dest = Unique(Path.Combine(dir, name + ".zip"));
            using var zip = ZipFile.Open(dest, ZipArchiveMode.Create);
            foreach (var f in files)
            {
                if (Directory.Exists(f))
                {
                    string root = Path.GetDirectoryName(f.TrimEnd('\\'));
                    foreach (var file in Directory.EnumerateFiles(f, "*", SearchOption.AllDirectories))
                        zip.CreateEntryFromFile(file, Path.GetRelativePath(root, file));
                }
                else zip.CreateEntryFromFile(f, Path.GetFileName(f));
            }
        }

        private static void Unzip(string f)
        {
            if (!f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) throw new NotSupportedException("Only .zip archives are supported");
            string dest = Unique(Path.Combine(Path.GetDirectoryName(f), Path.GetFileNameWithoutExtension(f)));
            ZipFile.ExtractToDirectory(f, dest);
        }

        // ---------- file actions ----------

        private static void CopyFiles(string[] files)
        {
            var list = new StringCollection();
            list.AddRange(files);
            Clipboard.SetFileDropList(list);
            Toast.Show($"Copied {files.Length} item(s). Paste in Explorer.");
        }

        private static void MoveFiles(string[] files)
        {
            using var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "Move to…", UseDescriptionForTitle = true };
            if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
            foreach (var f in files)
            {
                string dest = Unique(Path.Combine(dlg.SelectedPath, Path.GetFileName(f.TrimEnd('\\'))));
                if (Directory.Exists(f)) Directory.Move(f, dest); else File.Move(f, dest);
            }
            Toast.Show($"Moved {files.Length} item(s).");
        }

        private static void OpenTerminal(string[] files)
        {
            string dir = Directory.Exists(files[0]) ? files[0] : Path.GetDirectoryName(files[0]);
            try { Process.Start(new ProcessStartInfo("wt.exe", $"-d \"{dir}\"") { UseShellExecute = true }); }
            catch { Process.Start(new ProcessStartInfo("powershell.exe") { WorkingDirectory = dir, UseShellExecute = true }); }
        }

        // ---------- helpers ----------

        private static void Each(string[] files, Action<string> act)
        {
            var errors = files.Select(f => { try { act(f); return null; } catch (Exception ex) { return $"{Path.GetFileName(f)}: {ex.Message}"; } })
                              .Where(e => e != null).ToList();
            if (errors.Count > 0) throw new Exception(string.Join("; ", errors));
        }

        private static bool IsImage(string f) => ImageExts.Contains(Path.GetExtension(f).ToLowerInvariant());
        private static bool IsAv(string f) => AvExts.Contains(Path.GetExtension(f).ToLowerInvariant());
        private static void RequireImage(string f) { if (!IsImage(f)) throw new NotSupportedException("not an image"); }

        private static BitmapSource LoadImage(string path)
        {
            // Uses Windows Imaging Component, so HEIC/WEBP decode too when the Store codecs are installed.
            using var fs = File.OpenRead(path);
            var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            var frame = dec.Frames[0];
            frame.Freeze();
            return frame;
        }

        private static BitmapSource Scale(BitmapSource img, double f)
        {
            var t = new TransformedBitmap(img, new ScaleTransform(f, f));
            t.Freeze();
            return t;
        }

        private static void SaveImage(BitmapSource img, string dest, string ext, int quality = 92)
        {
            BitmapEncoder enc = ext.ToLowerInvariant() switch
            {
                ".jpg" or ".jpeg" => new JpegBitmapEncoder { QualityLevel = quality },
                ".bmp" => new BmpBitmapEncoder(),
                ".tif" or ".tiff" => new TiffBitmapEncoder(),
                ".gif" => new GifBitmapEncoder(),
                _ => new PngBitmapEncoder()
            };
            if (enc is JpegBitmapEncoder or BmpBitmapEncoder && img.Format.Masks.Count == 4)
            {
                // JPG/BMP have no alpha: flatten onto white.
                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen())
                {
                    dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, img.Width, img.Height));
                    dc.DrawImage(img, new Rect(0, 0, img.Width, img.Height));
                }
                var rtb = new RenderTargetBitmap(img.PixelWidth, img.PixelHeight, img.DpiX, img.DpiY, PixelFormats.Pbgra32);
                rtb.Render(dv);
                img = rtb;
            }
            enc.Frames.Add(BitmapFrame.Create(img));
            using var outFs = File.Create(dest);
            enc.Save(outFs);
        }

        private static string Out(string src, string ext, string tag = null)
        {
            string name = Path.GetFileNameWithoutExtension(src) + (tag != null ? $" ({tag})" : "");
            return Unique(Path.Combine(Path.GetDirectoryName(src), name + ext));
        }

        private static string Unique(string path)
        {
            if (!File.Exists(path) && !Directory.Exists(path)) return path;
            string dir = Path.GetDirectoryName(path), stem = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
            for (int i = 2; ; i++)
            {
                string p = Path.Combine(dir, $"{stem} {i}{ext}");
                if (!File.Exists(p) && !Directory.Exists(p)) return p;
            }
        }

        private static string FindFfmpeg()
        {
            string local = Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe");
            if (File.Exists(local)) return local;
            // Also read the saved user/machine PATH, so a fresh install is found without restarting Circlo.
            string path = string.Join(";", Environment.GetEnvironmentVariable("PATH"),
                Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User),
                Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine));
            foreach (var dir in path.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                try { string p = Path.Combine(dir.Trim(), "ffmpeg.exe"); if (File.Exists(p)) return p; } catch { }
            }
            throw new Exception("needs ffmpeg — run: winget install Gyan.FFmpeg (or put ffmpeg.exe next to Circlo.exe)");
        }

        private static void Ffmpeg(string src, string ext, string args, string tag = null)
        {
            string dest = Out(src, ext, tag);
            var psi = new ProcessStartInfo(FindFfmpeg(), $"-hide_banner -loglevel error -y -i \"{src}\" {args} \"{dest}\"")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            using var p = Process.Start(psi);
            string err = p.StandardError.ReadToEnd();
            p.WaitForExit();
            if (p.ExitCode != 0) { try { File.Delete(dest); } catch { } throw new Exception(err.Trim().Split('\n').LastOrDefault() ?? "ffmpeg failed"); }
        }
    }
}
