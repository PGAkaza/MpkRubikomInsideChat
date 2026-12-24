using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CorpChatApp.Modules.Files
{
    internal static class AttachmentImage
    {
        private const int MaximumPreviewEdge = 1920;
        private const long MaximumSourcePixels = 40_000_000;

        public static bool IsImagePath(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".jpg": case ".jpeg": case ".png": case ".bmp": case ".gif":
                case ".tif": case ".tiff": case ".ico": case ".webp": return true;
                default: return false;
            }
        }

        public static bool CanPreview(string name) => string.Equals(Path.GetExtension(name), ".jpg", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Path.GetExtension(name), ".png", StringComparison.OrdinalIgnoreCase);

        public static (string Name, byte[] Bytes) Prepare(string path, BitmapSource clipboard, bool preview)
        {
            if (clipboard != null) return Encode(clipboard, "Изображение.png", preview);
            if (!preview) return (Path.GetFileName(path), ChatAttachment.Read(path));

            using (var input = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnDemand);
                return Encode(decoder.Frames[0], Path.GetFileName(path), true);
            }
        }

        public static BitmapSource LoadPreview(byte[] bytes, int decodeEdge = 0)
        {
            using (var input = new MemoryStream(bytes, writable: false))
            {
                var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnDemand);
                if (!(decoder is JpegBitmapDecoder) && !(decoder is PngBitmapDecoder))
                    throw new IOException("The attachment is not a preview image.");
                BitmapFrame frame = decoder.Frames[0];
                int width = frame.PixelWidth;
                int height = frame.PixelHeight;
                if (width > MaximumPreviewEdge || height > MaximumPreviewEdge)
                    throw new IOException("The preview image exceeds the allowed dimensions.");

                input.Position = 0;
                var image = new BitmapImage();
                image.BeginInit();
                image.StreamSource = input;
                image.CacheOption = BitmapCacheOption.OnLoad;
                if (decodeEdge > 0 && Math.Max(width, height) > decodeEdge)
                {
                    if (width >= height) image.DecodePixelWidth = decodeEdge;
                    else image.DecodePixelHeight = decodeEdge;
                }
                image.EndInit();
                image.Freeze();
                return image;
            }
        }

        private static (string Name, byte[] Bytes) Encode(BitmapSource source, string name, bool preview)
        {
            if ((long)source.PixelWidth * source.PixelHeight > MaximumSourcePixels)
                throw new IOException("The source image exceeds the allowed dimensions.");

            bool opaque = source.Format == PixelFormats.Bgr24 || source.Format == PixelFormats.Bgr32 ||
                source.Format == PixelFormats.Rgb24 || source.Format == PixelFormats.Gray8;
            if (preview)
            {
                double scale = Math.Min(1.0, MaximumPreviewEdge / (double)Math.Max(source.PixelWidth, source.PixelHeight));
                if (scale < 1) source = new TransformedBitmap(source, new ScaleTransform(scale, scale));
            }

            bool useJpeg = preview && opaque;
            BitmapEncoder encoder = useJpeg ? (BitmapEncoder)new JpegBitmapEncoder { QualityLevel = 85 } : new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            string extension = useJpeg ? ".jpg" : ".png";
            string stem = Path.GetFileNameWithoutExtension(name);
            if (stem.Length > 250) stem = stem.Substring(0, 250);
            string resultName = stem + extension;
            using (var output = new MemoryStream())
            {
                encoder.Save(output);
                if (output.Length > ChatAttachment.MaximumSize || !ChatAttachment.IsValid(resultName, (int)output.Length))
                    throw new IOException("The prepared image exceeds the attachment limit.");
                return (resultName, output.ToArray());
            }
        }
    }
}
