using System;
using System.IO;
using System.Text;
using UnityEngine;
using BclTask = System.Threading.Tasks.Task;

namespace GDGeek.FileDownload
{
    public class AudioClipReader : ArchiveReader<AudioClip, AudioType>
    {
        // The length in the header counts bytes. A clip name can be empty or
        // arbitrary Unicode, and is not necessarily a Base64 string.
        private static readonly Encoding Text = new UTF8Encoding(false, true);

        public override BclTask objectToStream(Stream stream, AudioClip audio, AudioType type)
        {
            if (!audio) throw new InvalidDataException("Missing audio clip.");
            byte[] name = Text.GetBytes(audio.name ?? string.Empty);
            int samples = audio.samples;
            int channels = audio.channels;
            int frequency = audio.frequency;
            var pcm = new float[checked(samples * channels)];
            if (pcm.Length == 0 || !audio.GetData(pcm, 0))
                throw new InvalidDataException("Could not read audio samples.");

            // Only managed PCM and the caller-owned stream cross the thread boundary.
            return BclTask.Run(() =>
            {
                using var writer = new BinaryWriter(stream, Text, leaveOpen: true);
                writer.Write(name.Length);
                writer.Write(name);
                writer.Write(samples);
                writer.Write(channels);
                writer.Write(frequency);
                byte[] bytes = new byte[checked(pcm.Length * sizeof(float))];
                Buffer.BlockCopy(pcm, 0, bytes, 0, bytes.Length);
                writer.Write(bytes);
            });
        }

        public override System.Threading.Tasks.Task<AudioClip> streamToObject(Stream stream, AudioType type)
        {
            using var reader = new BinaryReader(stream, Text, leaveOpen: true);
            const int headerBytes = 4 * sizeof(int);
            long length = stream.Length - stream.Position;
            if (length < headerBytes) throw new InvalidDataException("Truncated audio header.");
            int nameLength = reader.ReadInt32();
            if (nameLength < 0 || nameLength > length - headerBytes)
                throw new InvalidDataException("Invalid audio name size.");

            string name;
            try { name = Text.GetString(reader.ReadBytes(nameLength)); }
            catch (DecoderFallbackException error) { throw new InvalidDataException("Invalid audio name.", error); }

            int samples = reader.ReadInt32();
            int channels = reader.ReadInt32();
            int frequency = reader.ReadInt32();
            long count = (long)samples * channels;
            if (samples <= 0 || channels <= 0 || frequency <= 0 || count > int.MaxValue / sizeof(float) ||
                length - headerBytes - nameLength != count * sizeof(float))
                throw new InvalidDataException("Invalid audio sample layout.");

            int payloadSize = (int)count * sizeof(float);
            byte[] bytes = reader.ReadBytes(payloadSize);
            if (bytes.Length != payloadSize) throw new InvalidDataException("Truncated audio samples.");
            var pcm = new float[(int)count];
            Buffer.BlockCopy(bytes, 0, pcm, 0, payloadSize);
            var clip = AudioClip.Create(name, samples, channels, frequency, false);
            if (!clip) throw new InvalidDataException("Failed to create audio clip.");
            try
            {
                if (!clip.SetData(pcm, 0)) throw new InvalidDataException("Failed to restore audio samples.");
                return BclTask.FromResult(clip);
            }
            catch
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(clip);
                else UnityEngine.Object.DestroyImmediate(clip);
                throw;
            }
        }
    }
}
