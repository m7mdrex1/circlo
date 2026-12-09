using System;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Drawing = System.Drawing;

namespace Circlo
{
    /// <summary>
    /// Sends an image straight to Google Lens the way Chrome's "Search with Google Lens" does:
    /// a multipart POST of <c>encoded_image</c> to lens.google.com/v3/upload, which answers with a
    /// 303 redirect to the results page. We open that URL in the default browser.
    /// </summary>
    internal static class Lens
    {
        internal static void OpenBrowser(string url)
        {
            foreach (var folder in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ProgramFilesX86 })
            {
                string chrome = Path.Combine(Environment.GetFolderPath(folder), "Google", "Chrome", "Application", "chrome.exe");
                if (!File.Exists(chrome)) continue;
                var start = new ProcessStartInfo(chrome) { UseShellExecute = false };
                start.ArgumentList.Add(url);
                Process.Start(start);
                return;
            }
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }

        // Serve the form once from memory. The browser owns the upload and its result cookies.
        public static async Task OpenInBrowserAsync(Drawing.Bitmap image, string engine)
        {
            if (engine == "Yandex")
            {
                var result = await YandexResultsUrlAsync(image);
                OpenBrowser(result);
                return;
            }
            bool bing = engine == "Bing";
            string endpoint = bing ? "https://www.bing.com/images/search?view=detailv2&amp;iss=sbiupload&amp;FORM=SBIHMP"
                                   : "https://lens.google.com/v3/upload?hl=en&amp;ep=gsbubb";
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            string path = "/" + Guid.NewGuid().ToString("N");
            string address = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}{path}";
            OpenBrowser(address);
            string payload = Convert.ToBase64String(Jpeg(image));
            string page = $$"""
                <!doctype html><meta charset="utf-8"><title>Circlo image search</title>
                <form method="post" enctype="multipart/form-data" action="{{endpoint}}">
                <input type="file" hidden name="{{(bing ? "image" : "encoded_image")}}"><button>Search image</button></form>
                <script>
                const bytes = Uint8Array.from(atob('{{payload}}'), c => c.charCodeAt(0));
                const transfer = new DataTransfer();
                transfer.items.add(new File([bytes], 'selection.jpg', {type:'image/jpeg'}));
                document.querySelector('input').files = transfer.files;
                document.forms[0].submit();
                </script>
                """;
            byte[] body = Encoding.UTF8.GetBytes(page);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            while (true)
            {
                using var client = await listener.AcceptTcpClientAsync(timeout.Token);
                using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, true);
                try
                {
                    using var request = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
                    request.CancelAfter(TimeSpan.FromSeconds(3));
                    var line = await reader.ReadLineAsync(request.Token);
                    if (line != $"GET {path} HTTP/1.1") continue;
                    while (await reader.ReadLineAsync(request.Token) is { Length: > 0 }) { }
                    var headers = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
                    await stream.WriteAsync(headers, timeout.Token);
                    await stream.WriteAsync(body, timeout.Token);
                    return;
                }
                catch (OperationCanceledException) when (!timeout.IsCancellationRequested) { }
                catch (IOException) when (!timeout.IsCancellationRequested) { }
            }
        }
        private static readonly HttpClient Http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(30)
        };

        static Lens()
        {
            Http.DefaultRequestHeaders.UserAgent.ParseAdd(
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/141.0 Safari/537.36");
        }

        /// <summary>
        /// Builds the same multipart upload as a request a browser can navigate with, so the results
        /// session (and the uploaded image thumbnail) belongs to that browser.
        /// </summary>
        public static (string Url, byte[] Body, string ContentType) BuildUpload(Drawing.Bitmap image) =>
            BuildUpload(image, "encoded_image", $"https://lens.google.com/v3/upload?hl=en&re=df&st={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}&ep=gsbubb");

        /// <summary>Bing renders its results page straight from a multipart POST of <c>image</c>.</summary>
        public static (string Url, byte[] Body, string ContentType) BuildBingUpload(Drawing.Bitmap image) =>
            BuildUpload(image, "image", "https://www.bing.com/images/search?view=detailv2&iss=sbiupload&FORM=SBIHMP");

        /// <summary>Yandex returns a cbir id for an uploaded <c>upfile</c>; the results page is then a plain GET.</summary>
        public static async Task<string> YandexResultsUrlAsync(Drawing.Bitmap image)
        {
            const string request = "%7B%22blocks%22%3A%5B%7B%22block%22%3A%22b-page_type_search-by-image__link%22%7D%5D%7D";
            // Yandex requires a browser-style, unquoted multipart boundary.
            var upload = BuildUpload(image, "upfile", "https://yandex.com/images/search?rpt=imageview&format=json&request=" + request);
            using var form = new ByteArrayContent(upload.Body);
            form.Headers.ContentType = MediaTypeHeaderValue.Parse(upload.ContentType);
            using var resp = await Http.PostAsync(upload.Url, form);
            resp.EnsureSuccessStatusCode();
            string json = await resp.Content.ReadAsStringAsync();
            var m = System.Text.RegularExpressions.Regex.Match(json, "\"cbirId\":\"([^\"]+)\"");
            if (!m.Success) throw new Exception("Yandex did not accept the image");
            return "https://yandex.com/images/search?rpt=imageview&cbir_id=" + Uri.EscapeDataString(m.Groups[1].Value);
        }

        private static (string Url, byte[] Body, string ContentType) BuildUpload(Drawing.Bitmap image, string field, string url)
        {
            byte[] jpg = Jpeg(image);
            string boundary = "----CircloLens" + Guid.NewGuid().ToString("N");
            using var ms = new MemoryStream();
            void W(string s) { var b = System.Text.Encoding.ASCII.GetBytes(s); ms.Write(b, 0, b.Length); }
            W($"--{boundary}\r\nContent-Disposition: form-data; name=\"{field}\"; filename=\"image.jpg\"\r\nContent-Type: image/jpeg\r\n\r\n");
            ms.Write(jpg, 0, jpg.Length);
            W($"\r\n--{boundary}--\r\n");
            return (url, ms.ToArray(), "multipart/form-data; boundary=" + boundary);
        }

        private static byte[] Jpeg(Drawing.Bitmap image)
        {
            using var ms = new MemoryStream();
            double scale = Math.Min(1.0, 1600.0 / Math.Max(image.Width, image.Height));
            using var sized = scale < 1 ? new Drawing.Bitmap(image, Math.Max(1, (int)(image.Width * scale)), Math.Max(1, (int)(image.Height * scale))) : new Drawing.Bitmap(image);
            var codec = Array.Find(ImageCodecInfo.GetImageEncoders(), c => c.FormatID == ImageFormat.Jpeg.Guid);
            using var p = new EncoderParameters(1) { Param = { [0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 90L) } };
            sized.Save(ms, codec, p);
            return ms.ToArray();
        }

        /// <summary>Headless variant: uploads, then opens the results in the default browser.</summary>
        public static async Task SearchAsync(Drawing.Bitmap image)
        {
            byte[] jpg = Jpeg(image);
            long ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            using var form = new MultipartFormDataContent();
            var file = new ByteArrayContent(jpg);
            file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            form.Add(file, "encoded_image", "image.jpg");

            using var resp = await Http.PostAsync($"https://lens.google.com/v3/upload?hl=en&re=df&st={ts}&ep=gsbubb", form);
            var location = resp.Headers.Location;
            if ((resp.StatusCode == HttpStatusCode.SeeOther || resp.StatusCode == HttpStatusCode.Found) && location != null)
                Process.Start(new ProcessStartInfo(location.IsAbsoluteUri ? location.ToString() : "https://lens.google.com" + location) { UseShellExecute = true });
            else
                throw new Exception($"Google Lens answered {(int)resp.StatusCode}");
        }
    }
}
