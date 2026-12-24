using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace LiteRec
{
    internal static class ImageExportHelper
    {
        public static readonly string SaveFilter =
            "PNG 无损图片 (*.png)|*.png|" +
            "JPEG 高画质图片 (*.jpg;*.jpeg)|*.jpg;*.jpeg|" +
            "BMP 无损位图 (*.bmp)|*.bmp|" +
            "TIFF 无损图片 (*.tif;*.tiff)|*.tif;*.tiff|" +
            "GIF 图片 (*.gif)|*.gif";

        public static int FilterIndexFromExt(string ext)
        {
            if (string.IsNullOrEmpty(ext)) return 1;
            switch (ext.ToLowerInvariant().TrimStart('.'))
            {
                case "jpg":
                case "jpeg": return 2;
                case "bmp": return 3;
                case "tif":
                case "tiff": return 4;
                case "gif": return 5;
                default: return 1;
            }
        }

        public static string ExtFromFilterIndex(int filterIndex)
        {
            switch (filterIndex)
            {
                case 2: return "jpg";
                case 3: return "bmp";
                case 4: return "tif";
                case 5: return "gif";
                default: return "png";
            }
        }

        public static void SaveWithColorFidelity(Bitmap bitmap, string filePath, Rectangle sourceScreenRect)
        {
            string ext = (Path.GetExtension(filePath) ?? ".png").ToLowerInvariant();
            byte[] iccBytes = LoadMonitorIccBytes(sourceScreenRect);

            if (ext == ".png")
            {
                byte[] rawPng;
                using (var ms = new MemoryStream())
                {
                    bitmap.Save(ms, ImageFormat.Png);
                    rawPng = ms.ToArray();
                }
                byte[] tagged = InjectPngColorProfile(rawPng, iccBytes);
                File.WriteAllBytes(filePath, tagged);
            }
            else if (ext == ".jpg" || ext == ".jpeg")
            {
                byte[] rawJpg = EncodeHighQualityJpeg(bitmap, 98L);
                byte[] tagged = iccBytes != null ? InjectJpegIccProfile(rawJpg, iccBytes) : rawJpg;
                File.WriteAllBytes(filePath, tagged);
            }
            else if (ext == ".bmp")
            {
                bitmap.Save(filePath, ImageFormat.Bmp);
            }
            else if (ext == ".tif" || ext == ".tiff")
            {
                bitmap.Save(filePath, ImageFormat.Tiff);
            }
            else if (ext == ".gif")
            {
                bitmap.Save(filePath, ImageFormat.Gif);
            }
            else
            {
                byte[] rawPng;
                using (var ms = new MemoryStream())
                {
                    bitmap.Save(ms, ImageFormat.Png);
                    rawPng = ms.ToArray();
                }
                File.WriteAllBytes(filePath, InjectPngColorProfile(rawPng, iccBytes));
            }
        }

        private static byte[] LoadMonitorIccBytes(Rectangle screenRect)
        {
            try
            {
                string iccPath = NativeMethods.GetMonitorIccProfilePath(screenRect);
                if (!string.IsNullOrEmpty(iccPath) && File.Exists(iccPath))
                {
                    byte[] data = File.ReadAllBytes(iccPath);
                    if (data.Length > 0 && data.Length < 4 * 1024 * 1024)
                        return data;
                }
            }
            catch { }
            return null;
        }

        private static byte[] EncodeHighQualityJpeg(Bitmap bitmap, long quality)
        {
            ImageCodecInfo jpegCodec = null;
            foreach (ImageCodecInfo codec in ImageCodecInfo.GetImageEncoders())
            {
                if (codec.FormatID == ImageFormat.Jpeg.Guid)
                {
                    jpegCodec = codec;
                    break;
                }
            }

            using (var ms = new MemoryStream())
            {
                if (jpegCodec != null)
                {
                    using (var encParams = new EncoderParameters(1))
                    {
                        encParams.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
                        bitmap.Save(ms, jpegCodec, encParams);
                    }
                }
                else
                {
                    bitmap.Save(ms, ImageFormat.Jpeg);
                }
                return ms.ToArray();
            }
        }

        private static byte[] InjectPngColorProfile(byte[] pngBytes, byte[] iccBytes)
        {
            // PNG signature (8 bytes) + IHDR chunk (4 len + 4 type + 13 data + 4 crc = 25 bytes) = 33 bytes
            if (pngBytes == null || pngBytes.Length < 33) return pngBytes;
            if (pngBytes[0] != 0x89 || pngBytes[1] != 0x50 || pngBytes[2] != 0x4E || pngBytes[3] != 0x47)
                return pngBytes;

            byte[] chunk;
            if (iccBytes != null && iccBytes.Length > 0)
            {
                byte[] zlibData = ZlibCompress(iccBytes);
                byte[] nameBytes = Encoding.ASCII.GetBytes("Monitor ICC");
                byte[] payload = new byte[nameBytes.Length + 2 + zlibData.Length];
                Buffer.BlockCopy(nameBytes, 0, payload, 0, nameBytes.Length);
                payload[nameBytes.Length] = 0; // null terminator
                payload[nameBytes.Length + 1] = 0; // compression method 0 (deflate)
                Buffer.BlockCopy(zlibData, 0, payload, nameBytes.Length + 2, zlibData.Length);
                chunk = BuildPngChunk("iCCP", payload);
            }
            else
            {
                // Standard sRGB perceptual intent chunk
                chunk = BuildPngChunk("sRGB", new byte[] { 0 });
            }

            const int insertOffset = 33;
            byte[] result = new byte[pngBytes.Length + chunk.Length];
            Buffer.BlockCopy(pngBytes, 0, result, 0, insertOffset);
            Buffer.BlockCopy(chunk, 0, result, insertOffset, chunk.Length);
            Buffer.BlockCopy(pngBytes, insertOffset, result, insertOffset + chunk.Length, pngBytes.Length - insertOffset);
            return result;
        }

        private static byte[] BuildPngChunk(string type, byte[] data)
        {
            byte[] typeBytes = Encoding.ASCII.GetBytes(type);
            int len = data.Length;
            byte[] chunk = new byte[4 + 4 + len + 4];
            WriteBigEndianInt32(chunk, 0, len);
            Buffer.BlockCopy(typeBytes, 0, chunk, 4, 4);
            Buffer.BlockCopy(data, 0, chunk, 8, len);

            uint crc = ComputeCrc32(chunk, 4, 4 + len);
            WriteBigEndianInt32(chunk, 8 + len, (int)crc);
            return chunk;
        }

        private static byte[] ZlibCompress(byte[] input)
        {
            using (var ms = new MemoryStream())
            {
                // Zlib header (CMF=0x78, FLG=0x9C)
                ms.WriteByte(0x78);
                ms.WriteByte(0x9C);
                using (var deflate = new DeflateStream(ms, CompressionMode.Compress, true))
                {
                    deflate.Write(input, 0, input.Length);
                }
                uint adler = ComputeAdler32(input);
                byte[] adlerBytes = new byte[4];
                WriteBigEndianInt32(adlerBytes, 0, (int)adler);
                ms.Write(adlerBytes, 0, 4);
                return ms.ToArray();
            }
        }

        private static byte[] InjectJpegIccProfile(byte[] jpgBytes, byte[] iccBytes)
        {
            if (jpgBytes == null || jpgBytes.Length < 4 || jpgBytes[0] != 0xFF || jpgBytes[1] != 0xD8)
                return jpgBytes;

            const int maxChunkData = 65519; // 65535 - 2(len) - 12("ICC_PROFILE\0") - 2(seq,count)
            int totalChunks = (iccBytes.Length + maxChunkData - 1) / maxChunkData;
            if (totalChunks > 255) return jpgBytes;

            byte[] sig = Encoding.ASCII.GetBytes("ICC_PROFILE\0");
            using (var ms = new MemoryStream(jpgBytes.Length + iccBytes.Length + totalChunks * 20))
            {
                // SOI marker
                ms.Write(jpgBytes, 0, 2);

                int offset = 0;
                for (int i = 0; i < totalChunks; i++)
                {
                    int chunkLen = Math.Min(maxChunkData, iccBytes.Length - offset);
                    int segLen = 2 + sig.Length + 2 + chunkLen;
                    ms.WriteByte(0xFF);
                    ms.WriteByte(0xE2); // APP2
                    ms.WriteByte((byte)((segLen >> 8) & 0xFF));
                    ms.WriteByte((byte)(segLen & 0xFF));
                    ms.Write(sig, 0, sig.Length);
                    ms.WriteByte((byte)(i + 1));
                    ms.WriteByte((byte)totalChunks);
                    ms.Write(iccBytes, offset, chunkLen);
                    offset += chunkLen;
                }

                ms.Write(jpgBytes, 2, jpgBytes.Length - 2);
                return ms.ToArray();
            }
        }

        private static void WriteBigEndianInt32(byte[] buf, int offset, int val)
        {
            buf[offset] = (byte)((val >> 24) & 0xFF);
            buf[offset + 1] = (byte)((val >> 16) & 0xFF);
            buf[offset + 2] = (byte)((val >> 8) & 0xFF);
            buf[offset + 3] = (byte)(val & 0xFF);
        }

        private static uint ComputeAdler32(byte[] data)
        {
            const uint mod = 65521;
            uint a = 1, b = 0;
            for (int i = 0; i < data.Length; i++)
            {
                a = (a + data[i]) % mod;
                b = (b + a) % mod;
            }
            return (b << 16) | a;
        }

        private static readonly uint[] CrcTable = CreateCrcTable();

        private static uint[] CreateCrcTable()
        {
            uint[] table = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++)
                {
                    c = (c & 1) != 0 ? (0xEDB88320U ^ (c >> 1)) : (c >> 1);
                }
                table[n] = c;
            }
            return table;
        }

        private static uint ComputeCrc32(byte[] buf, int offset, int length)
        {
            uint c = 0xFFFFFFFFU;
            for (int i = 0; i < length; i++)
            {
                c = CrcTable[(c ^ buf[offset + i]) & 0xFF] ^ (c >> 8);
            }
            return c ^ 0xFFFFFFFFU;
        }
    }
}
