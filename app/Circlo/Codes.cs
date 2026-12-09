using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using ZXing;
using ZXing.Common;
using Drawing = System.Drawing;

namespace Circlo
{
    /// <summary>On-device QR code / barcode reading (ZXing.Net) for circled regions.</summary>
    internal static class Codes
    {
        /// <summary>The decoded text of the first QR code or barcode in the image, or null.</summary>
        public static string Read(Drawing.Bitmap bmp)
        {
            try
            {
                // Small screen QR codes decode better when enlarged.
                using var big = bmp.Width < 400 ? new Drawing.Bitmap(bmp, bmp.Width * 2, bmp.Height * 2) : new Drawing.Bitmap(bmp);
                var data = big.LockBits(new Drawing.Rectangle(0, 0, big.Width, big.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                var bytes = new byte[data.Stride * data.Height];
                Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                big.UnlockBits(data);
                var source = new RGBLuminanceSource(bytes, big.Width, big.Height, RGBLuminanceSource.BitmapFormat.BGRA32);
                var reader = new BarcodeReaderGeneric { AutoRotate = true, Options = new DecodingOptions { TryHarder = true, TryInverted = true } };
                return reader.Decode(source)?.Text;
            }
            catch { return null; }
        }
    }
}
