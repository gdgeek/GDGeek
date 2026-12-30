using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using AsyncTask = System.Threading.Tasks.Task;

namespace GDGeek.FileDownload
{
    public partial class LocalFile
    {
        // Resource files are shared by all accounts. The full remote key and the
        // local representation identify a slot, independently of the project.
        private static readonly object PublicationGate = new object();
        // Schema 1 copied the catalog digest without checking the downloaded
        // bytes of re-encoded media. Keep readable generations for safe replacement.
        private const int VerifiedMediaSchema = 2;

        [Serializable]
        private sealed class Receipt
        {
            public int schema;
            public string sourceMd5;
            public string version;
            public string localMd5;
            public long size;
            public string generation;
        }

        private sealed class Slot
        {
            internal readonly string Prefix;
            internal readonly string Extension;
            internal readonly string Source;
            internal readonly string Version;
            internal readonly bool Raw;
            internal string Manifest => Prefix + ".json";
            internal string LegacyExclusion => Prefix + "." + Source + ".skip-legacy";
            internal string Payload(string generation) => Prefix + "." + generation + Extension;

            internal Slot(string root, FileData file, string representation)
            {
                Raw = representation == "raw";
                string key = Digest(representation + "\n" + file.key);
                Prefix = Path.Combine(root, "Cache", "verified-v1", key.Substring(0, 2), key);
                // VideoPlayer needs the extension. Never let a remote key select a directory.
                string ext = Path.GetExtension(file.key);
                Extension = Raw && ext.Length > 1 && ext.Length <= 12 &&
                    Array.TrueForAll(ext.Substring(1).ToCharArray(), char.IsLetterOrDigit) ? ext : ".bin";
                Source = IsMd5(file.md5) ? file.md5.ToLowerInvariant() : "";
                // Older descriptors carry a revision token or just a URL. Do not
                // store signed URLs, or claim that either is a verified source hash.
                Version = Source.Length != 0 ? Source : Digest(!string.IsNullOrEmpty(file.md5)
                    ? "tag:" + file.md5 : "url:" + file.url);
            }

            private static string Digest(string value)
            {
                using var sha = SHA256.Create();
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "");
            }

            internal Receipt Read()
            {
                if (!File.Exists(Manifest)) return null;
                using var input = File.OpenRead(Manifest);
                if (input.Length == 0 || input.Length > 4096) return null;
                using var reader = new StreamReader(input);
                Receipt receipt;
                try { receipt = JsonUtility.FromJson<Receipt>(reader.ReadToEnd()); }
                catch (ArgumentException) { return null; }
                if (receipt == null || (receipt.schema != 1 && receipt.schema != VerifiedMediaSchema) || receipt.size <= 0 ||
                    !IsMd5(receipt.localMd5) || !Guid.TryParseExact(receipt.generation, "N", out _)) return null;
                return receipt;
            }

            internal bool Matches(Receipt receipt) => receipt != null &&
                receipt.sourceMd5 == Source && receipt.version == Version &&
                (Source.Length == 0 || Source == receipt.localMd5 || (!Raw && receipt.schema == VerifiedMediaSchema));
        }

        internal static bool IsMd5(string value) =>
            value != null && value.Length == 32 && Array.TrueForAll(value.ToCharArray(), Uri.IsHexDigit);

        private static string FileHash(Stream input)
        {
            using var md5 = MD5.Create();
            input.Position = 0;
            string digest = FormatMD5(md5.ComputeHash(input));
            input.Position = 0;
            return digest;
        }

        // Return the exact stream checked, even if another writer publishes a new
        // version before decoding starts. Never open a second, unverified copy.
        public Stream OpenVerifiedResource(FileData file, string representation = "raw")
        {
            if (string.IsNullOrWhiteSpace(file?.key) || string.IsNullOrEmpty(persistentDataPath)) return null;
            FileStream input = null;
            try
            {
                var slot = new Slot(persistentDataPath, file, representation);
                Receipt receipt;
                lock (PublicationGate)
                {
                    receipt = slot.Read();
                    if (slot.Matches(receipt))
                        input = OpenPayload(slot.Payload(receipt.generation));
                }

                if (input != null)
                {
                    if (input.Length != receipt.size || FileHash(input) != receipt.localMd5) return null;
                    var verified = input;
                    input = null;
                    return verified;
                }

                // Pre-upgrade and bundled files have no local baseline. They are
                // only usable when their original bytes can be verified directly.
                if (slot.Source.Length == 0 || representation == "audio") return null;
                string name = Path.GetFileName(file.key);
                if (_usingLocalFile && !string.IsNullOrEmpty(streamingAssetsPath))
                {
                    var bundled = OpenOriginal(getStreamingAssetsPath(name), slot.Source);
                    if (bundled != null) return bundled;
                }
                return OpenLegacy(file.key, slot);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                                          error is ArgumentException || error is NotSupportedException)
            {
                return null;
            }
            finally { input?.Dispose(); }
        }

        private FileStream OpenLegacy(string key, Slot slot)
        {
            if (File.Exists(slot.LegacyExclusion)) return null;
            // Legacy videos used the relative key, models only the basename.
            if (slot.Raw && key.Contains("/") && !key.Contains(@"\") &&
                !Path.IsPathRooted(key) && !Array.Exists(key.Split('/'), segment => segment == ".."))
            {
                var video = OpenOriginal(Path.Combine(persistentDataPath, "Cache", key), slot.Source);
                if (video != null) return video;
            }
            return OpenOriginal(getPersistentDataPath(key), slot.Source);
        }

        private static FileStream OpenPayload(string path)
            => File.Exists(path) ? new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete) : null;

        private static FileStream OpenOriginal(string path, string expected)
        {
            var stream = OpenPayload(path);
            if (stream == null) return null;
            try
            {
                if (stream.Length > 0 && FileHash(stream) == expected) return stream;
            }
            catch { stream.Dispose(); throw; }
            stream.Dispose();
            return null;
        }

        public string VerifiedResourcePath(FileData file, string representation = "raw")
        {
            using var stream = OpenVerifiedResource(file, representation);
            return (stream as FileStream)?.Name;
        }

        public System.Threading.Tasks.Task<string> StoreResourceAsync(FileData file, string representation,
            Func<Stream, AsyncTask> write)
            => StoreResourceAsync(file, representation, null, write);

        public async System.Threading.Tasks.Task<string> StoreResourceAsync(FileData file, string representation,
            string downloadedMd5, Func<Stream, AsyncTask> write)
        {
            if (string.IsNullOrWhiteSpace(file?.key) || string.IsNullOrEmpty(persistentDataPath))
                throw new ArgumentException("A resource key and a cache directory are required.");
            var slot = new Slot(persistentDataPath, file, representation);
            bool verifyMedia = !slot.Raw && slot.Source.Length != 0;
            if (verifyMedia && !string.Equals(downloadedMd5, slot.Source, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Missing or incorrect media source checksum.");
            var receipt = new Receipt
            {
                schema = verifyMedia ? VerifiedMediaSchema : 1, sourceMd5 = slot.Source, version = slot.Version,
                generation = Guid.NewGuid().ToString("N")
            };
            string payload = slot.Payload(receipt.generation);
            string temporary = payload + ".tmp";
            bool published = false;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(payload));
                // Each writer owns an unpublished file. The callback may call
                // Unity's encoders, so start it on the calling thread.
                using (var output = new FileStream(payload, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                {
                    await write(output);
                    await AsyncTask.Run(() =>
                    {
                        output.Flush();
                        receipt.size = output.Length;
                        if (receipt.size == 0) throw new InvalidDataException("Empty resource cache entry.");
                        receipt.localMd5 = FileHash(output);
                        if (!slot.Matches(receipt))
                            throw new InvalidDataException("Downloaded resource checksum mismatch.");
                    });
                }

                // The small receipt is the sole commit point. An interrupted write
                // cannot pair new bytes with old metadata or truncate a valid file.
                string json = JsonUtility.ToJson(receipt);
                File.WriteAllText(temporary, json);
                lock (PublicationGate)
                {
                    var old = slot.Read();
                    if (File.Exists(slot.Manifest)) File.Replace(temporary, slot.Manifest, null);
                    else File.Move(temporary, slot.Manifest);
                    published = true;
                    if (old != null) RetirePayload(slot.Payload(old.generation));
                }
                return payload;
            }
            finally
            {
                if (!published)
                {
                    TryDelete(temporary);
                    TryDelete(payload);
                }
            }
        }

        public void DeleteResource(FileData file, string representation = "raw")
        {
            if (string.IsNullOrWhiteSpace(file?.key) || string.IsNullOrEmpty(persistentDataPath)) return;
            var slot = new Slot(persistentDataPath, file, representation);
            // A pre-upgrade file can serve several full keys. Suppress only
            // this verified version, without deleting shared or bundled bytes.
            if (slot.Source.Length != 0 && representation != "audio")
            {
                using var legacy = OpenLegacy(file.key, slot);
                if (legacy != null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(slot.Prefix));
                    File.WriteAllBytes(slot.LegacyExclusion, Array.Empty<byte>());
                }
            }
            lock (PublicationGate)
            {
                var current = slot.Read();
                if (!slot.Matches(current)) return;
                File.Delete(slot.Manifest);
                RetirePayload(slot.Payload(current.generation));
            }
        }

        private sealed class PlaybackUsers
        {
            internal int Count;
            internal bool Retired;
        }

        private static readonly Dictionary<string, PlaybackUsers> Playing = new();

        // VideoPlayer can reopen its URL after a pause or a delayed Prepare.
        // A published generation is immutable until its last player lets go.
        public sealed class PlaybackFile : IDisposable
        {
            public string Path { get; }
            private bool released;

            internal PlaybackFile(string path)
            {
                Path = path;
                lock (PublicationGate)
                {
                    if (!File.Exists(path)) throw new FileNotFoundException("Video cache entry no longer exists.", path);
                    if (!Playing.TryGetValue(path, out var users))
                        Playing.Add(path, users = new PlaybackUsers());
                    users.Count++;
                }
            }

            public void Dispose()
            {
                lock (PublicationGate)
                {
                    if (released) return;
                    released = true;
                    var users = Playing[Path];
                    if (--users.Count != 0) return;
                    Playing.Remove(Path);
                    if (users.Retired) TryDelete(Path);
                }
            }
        }

        // Called under PublicationGate when replacing or explicitly deleting a record.
        private static void RetirePayload(string path)
        {
            if (Playing.TryGetValue(path, out var users)) users.Retired = true;
            else TryDelete(path);
        }

        private static void TryDelete(string path)
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
