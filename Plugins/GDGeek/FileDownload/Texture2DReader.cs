using System;
using System.IO;
using UnityEngine;
using BclTask = System.Threading.Tasks.Task;

namespace GDGeek.FileDownload
{
    public class Texture2DReader : ArchiveReader<Texture2D, string>
    {
        internal static bool Supports(string context)
            => context == "image/jpeg" || context == "image/png" || context == "image/tga";

        public override bool can(bool cache, string context) => cache && Supports(context);

        public override BclTask objectToStream(Stream stream, Texture2D texture, string context)
        {
            if (!texture) throw new InvalidDataException("Missing texture.");
            byte[] data = context switch
            {
                "image/png" => texture.EncodeToPNG(),
                "image/tga" => texture.EncodeToTGA(),
                _ => texture.EncodeToJPG()
            };
            if (data == null || data.Length == 0) throw new InvalidDataException("Texture encoding failed.");
            // The caller publishes and hashes only after this write has succeeded.
            return stream.WriteAsync(data, 0, data.Length);
        }

        public override System.Threading.Tasks.Task<Texture2D> streamToObject(Stream stream, string context)
        {
            long size = stream.Length - stream.Position;
            if (size <= 0 || size > int.MaxValue) throw new InvalidDataException("Invalid cached image size.");
            using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
            byte[] data = reader.ReadBytes((int)size);
            if (data.Length != size) throw new InvalidDataException("Truncated cached image.");

            // These are display images, matching UnityWebRequestTexture.GetTexture.
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, -1, linear: false);
            try
            {
                // Different scenes can describe the same verified file with different
                // MIME types. Decode the actual payload, including older shared files.
                if (IsTrueColorTga(data)) LoadTga(texture, data);
                else if (!texture.LoadImage(data)) throw new InvalidDataException("Invalid cached image.");
                return BclTask.FromResult(texture);
            }
            catch
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(texture);
                else UnityEngine.Object.DestroyImmediate(texture);
                throw;
            }
        }

        // LoadImage does not guarantee TGA support. Decode only the true-colour
        // layouts emitted by EncodeToTGA (BGR/BGRA, plain or run-length encoded).
        private static bool IsTrueColorTga(byte[] data) => data.Length >= 18 && data[1] == 0 &&
            (data[2] == 2 || data[2] == 10) && (data[16] == 24 || data[16] == 32);

        private static void LoadTga(Texture2D texture, byte[] data)
        {
            int width = data[12] | data[13] << 8;
            int height = data[14] | data[15] << 8;
            int offset = 18 + data[0];
            int stride = data[16] / 8;
            bool rle = data[2] == 10;
            long count = (long)width * height;
            long maxPixels = rle ? (data.Length - offset) / (stride + 1) * 128L : (data.Length - offset) / stride;
            if (count == 0 || count > maxPixels || count > int.MaxValue / 4 ||
                width > SystemInfo.maxTextureSize || height > SystemInfo.maxTextureSize)
                throw new InvalidDataException("Invalid cached TGA dimensions.");

            var pixels = new Color32[(int)count];
            int pixel = 0;
            while (pixel < pixels.Length)
            {
                if (offset >= data.Length) throw new InvalidDataException("Truncated cached TGA.");
                int header = rle ? data[offset++] : 0;
                bool repeat = (header & 128) != 0;
                int length = (header & 127) + 1;
                int bytes = repeat ? stride : length * stride;
                if (length > pixels.Length - pixel || bytes > data.Length - offset)
                    throw new InvalidDataException("Invalid cached TGA packet.");

                for (int i = 0; i < length; ++i, ++pixel)
                {
                    int index = offset + (repeat ? 0 : i * stride);
                    int x = pixel % width, y = pixel / width;
                    if ((data[17] & 16) != 0) x = width - 1 - x;
                    if ((data[17] & 32) != 0) y = height - 1 - y;
                    pixels[y * width + x] = new Color32(data[index + 2], data[index + 1], data[index],
                        stride == 4 ? data[index + 3] : (byte)255);
                }
                offset += bytes;
            }

            if (!texture.Reinitialize(width, height))
                throw new InvalidDataException("Failed to allocate cached TGA texture.");
            texture.SetPixels32(pixels);
            texture.Apply();
        }
    }
}
