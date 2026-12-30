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

        public static string PersistentRoot => instance_?.persistentDataPath ?? Application.persistentDataPath;

        // Upper layers may have offline references from before version retention was
        // introduced. Run their migration on the worker before the first replacement,
        // including writes made by a menu thumbnail before any scene is requested.
        public static event Action<LocalFile, string> BeforeFirstReplacement;
        private readonly object migrationGate = new object();
        private bool migrated;

        private void PrepareReplacement(Slot slot)
        {
            if (!File.Exists(slot.Manifest)) return;
            lock (migrationGate)
            {
                if (migrated) return;
                var migrate = BeforeFirstReplacement;
                if (migrate == null) return;
                migrate(this, persistentDataPath);
                migrated = true;
            }
        }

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
            public bool textureFormatChecked;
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

            // Owner names and untrusted receipt fields never become path components.
            internal string Owners(string version) => Prefix + "." + Digest(version) + ".owners";
            internal string Marker(string owner) => Path.Combine(Owners(Version), Digest(owner) + ".pin");
            internal string History(string version) => Path.Combine(Owners(version), "receipt.json");

            internal bool IsRetained(string version)
            {
                if (string.IsNullOrEmpty(version)) return false;
                string directory = Owners(version);
                if (!Directory.Exists(directory)) return false;
                using var pins = Directory.EnumerateFiles(directory, "*.pin").GetEnumerator();
                return pins.MoveNext();
            }

            internal Slot(string root, FileData file, string representation)
            {
                Raw = representation == "raw";
                string key = Digest(representation + "\n" + file.key);
                Prefix = root == null ? key : Path.Combine(root, "Cache", "verified-v1", key.Substring(0, 2), key);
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

            // Recovery tokens contain only digests and the safe payload extension.
            // Rebuild the absolute path here, never use a path from a journal.
            internal Slot(string root, string token)
            {
                var parts = token.Split('.');
                if (parts.Length != 3 || parts[0].Length != 64 ||
                    (parts[1].Length != 32 && parts[1].Length != 64) ||
                    !Array.TrueForAll(parts[0].ToCharArray(), Uri.IsHexDigit) ||
                    !Array.TrueForAll(parts[1].ToCharArray(), Uri.IsHexDigit) ||
                    parts[2].Length < 1 || parts[2].Length > 11 ||
                    !Array.TrueForAll(parts[2].ToCharArray(), char.IsLetterOrDigit))
                    throw new InvalidDataException("Invalid offline resource reference.");
                Prefix = Path.Combine(root, "Cache", "verified-v1", parts[0].Substring(0, 2), parts[0]);
                Extension = "." + parts[2];
                Version = parts[1];
                Source = IsMd5(Version) ? Version : "";
            }

            private static string Digest(string value)
            {
                using var sha = SHA256.Create();
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "");
            }

            internal Receipt Find()
            {
                var current = Read(Manifest);
                if (Matches(current)) return current;
                var retained = Read(History(Version));
                return Matches(retained) && IsRetained(Version) ? retained : null;
            }

            internal static Receipt Read(string path)
            {
                if (!File.Exists(path)) return null;
                using var input = File.OpenRead(path);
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
            => OpenVerifiedArchive(file, representation).input;

        // Return the local digest of an unproven texture together with the exact
        // stream we hashed. A newer receipt for the same key must not vouch for it.
        internal (Stream input, string uncheckedTextureMd5) OpenVerifiedArchive(FileData file, string representation)
        {
            if (string.IsNullOrWhiteSpace(file?.key) || string.IsNullOrEmpty(persistentDataPath)) return default;
            FileStream input = null;
            try
            {
                var slot = new Slot(persistentDataPath, file, representation);
                Receipt receipt;
                lock (PublicationGate)
                {
                    receipt = slot.Find();
                    if (receipt != null)
                        input = OpenPayload(slot.Payload(receipt.generation));
                }

                if (input != null)
                {
                    if (input.Length != receipt.size || FileHash(input) != receipt.localMd5) return default;
                    var verified = input;
                    input = null;
                    return (verified, representation == "texture" && !receipt.textureFormatChecked
                        ? receipt.localMd5 : null);
                }

                // Pre-upgrade and bundled files have no local baseline. They are
                // only usable when their original bytes can be verified directly.
                foreach (var path in OriginalPaths(file.key, representation, slot))
                {
                    var original = OpenOriginal(path, slot.Source);
                    if (original != null) return (original, representation == "texture" ? slot.Source : null);
                }
                return default;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                                          error is ArgumentException || error is NotSupportedException)
            {
                return default;
            }
            finally { input?.Dispose(); }
        }

        private IEnumerable<string> OriginalPaths(string key, string representation, Slot slot, bool bundled = true)
        {
            if (slot.Source.Length == 0 || representation == "audio") yield break;
            if (bundled && _usingLocalFile && !string.IsNullOrEmpty(streamingAssetsPath))
                yield return getStreamingAssetsPath(Path.GetFileName(key));
            if (File.Exists(slot.LegacyExclusion)) yield break;
            // Legacy videos used the relative key, models only the basename.
            if (slot.Raw && key.Contains("/") && !key.Contains(@"\") &&
                !Path.IsPathRooted(key) && !Array.Exists(key.Split('/'), segment => segment == ".."))
            {
                yield return Path.Combine(persistentDataPath, "Cache", key);
            }
            yield return getPersistentDataPath(key);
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

        // Earlier JPEG encodes may have discarded alpha. Only migrate a
        // re-encoded JPEG from a receipt predating source format detection.
        internal bool IsUncheckedJpeg(FileData file, Stream input)
        {
            if (!(input is FileStream stored) || string.IsNullOrWhiteSpace(file?.key)) return false;
            bool jpeg = input.ReadByte() == 0xff && input.ReadByte() == 0xd8 && input.ReadByte() == 0xff;
            input.Position = 0;
            if (!jpeg) return false;
            var slot = new Slot(persistentDataPath, file, "texture");
            lock (PublicationGate)
            {
                var receipt = slot.Find();
                return receipt != null && !receipt.textureFormatChecked &&
                    receipt.localMd5 != receipt.sourceMd5 && slot.Payload(receipt.generation) == stored.Name;
            }
        }

        public static string ResourceVersionId(FileData file, string representation)
        {
            if (string.IsNullOrWhiteSpace(file?.key)) return null;
            var slot = new Slot(null, file, representation);
            return slot.Prefix + "." + slot.Version + slot.Extension;
        }

        // A menu hint only. Actual playback, preloading and retention still verify the bytes.
        public bool HasResourceFile(FileData file, string representation)
        {
            if (string.IsNullOrWhiteSpace(file?.key) || string.IsNullOrEmpty(persistentDataPath)) return false;
            try
            {
                var slot = new Slot(persistentDataPath, file, representation);
                lock (PublicationGate)
                {
                    var receipt = slot.Find();
                    if (receipt != null)
                    {
                        var payload = new FileInfo(slot.Payload(receipt.generation));
                        if (payload.Exists) return payload.Length == receipt.size;
                    }
                    foreach (var path in OriginalPaths(file.key, representation, slot))
                    {
                        var original = new FileInfo(path);
                        if (original.Exists && original.Length > 0) return true;
                    }
                    return false;
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                                          error is ArgumentException || error is NotSupportedException)
            {
                return false;
            }
        }

        // A published scene keeps one marker per version. Different accounts sharing the
        // same content retain the same immutable generation, even across process restarts.
        public bool RetainResource(FileData file, string representation, string owner)
            => RetainResourceForOwners(file, representation, new[] { owner });

        public bool RetainResourceForOwners(FileData file, string representation, IEnumerable<string> owners)
        {
            if (owners == null) return false;
            var requested = new List<string>(owners);
            if (requested.Count == 0 || requested.Exists(string.IsNullOrWhiteSpace)) return false;
            // Hash outside the publication lock and then confirm that the exact file is
            // still addressable. A concurrent replacement must never pin the wrong version.
            using var input = OpenVerifiedResource(file, representation) as FileStream;
            if (input == null) return false;
            var slot = new Slot(persistentDataPath, file, representation);
            lock (PublicationGate)
            {
                var receipt = slot.Find();
                if (receipt == null || Path.GetFullPath(slot.Payload(receipt.generation)) != input.Name)
                {
                    // A bundled or pre-upgrade original is never removed by slot publication.
                    foreach (var path in OriginalPaths(file.key, representation, slot))
                        if (Path.GetFullPath(path) == input.Name && File.Exists(path)) return true;
                    return false;
                }
                AddOwners(slot, requested);
                return true;
            }
        }

        // Migration only. Old scenes can keep the generations they already reference
        // without hashing an entire device's offline library at startup. New scene
        // commits must use RetainResourceForOwners, which also verifies the content.
        public void PreserveExistingResource(FileData file, string representation, string owner)
        {
            if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(file?.key) ||
                string.IsNullOrEmpty(persistentDataPath)) return;
            var slot = new Slot(persistentDataPath, file, representation);
            lock (PublicationGate)
            {
                var receipt = slot.Find();
                if (receipt == null) return;
                var payload = new FileInfo(slot.Payload(receipt.generation));
                if (payload.Exists && payload.Length == receipt.size)
                    AddOwners(slot, new[] { owner });
            }
        }

        private static void AddOwners(Slot slot, IEnumerable<string> requested)
        {
            var added = new List<string>();
            try
            {
                foreach (string owner in requested)
                {
                    string marker = slot.Marker(owner);
                    if (File.Exists(marker)) continue;
                    if (added.Count == 0) Directory.CreateDirectory(slot.Owners(slot.Version));
                    File.WriteAllBytes(marker, Array.Empty<byte>());
                    added.Add(marker);
                }
            }
            catch
            {
                foreach (string marker in added) TryDelete(marker);
                throw;
            }
        }

        public void ReleaseResource(FileData file, string representation, string owner)
        {
            if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(file?.key) ||
                string.IsNullOrEmpty(persistentDataPath)) return;
            Release(new Slot(persistentDataPath, file, representation), owner);
        }

        public void ReleaseResourceVersion(string versionId, string owner)
        {
            if (string.IsNullOrEmpty(versionId) || string.IsNullOrEmpty(owner) ||
                string.IsNullOrEmpty(persistentDataPath)) return;
            Release(new Slot(persistentDataPath, versionId), owner);
        }

        private static void Release(Slot slot, string owner)
        {
            lock (PublicationGate)
            {
                string marker = slot.Marker(owner);
                if (!File.Exists(marker)) return;
                File.Delete(marker);
                if (slot.IsRetained(slot.Version)) return;
                RemoveHistory(slot, Slot.Read(slot.Manifest));
                Directory.Delete(slot.Owners(slot.Version));
            }
        }

        // History only contains the receipt. The original payload stays in place so
        // existing media players and readers keep their exact paths and checksums.
        private static void RemoveHistory(Slot slot, Receipt current)
        {
            string path = slot.History(slot.Version);
            if (!File.Exists(path)) return;
            var retained = Slot.Read(path);
            File.Delete(path);
            if (slot.Matches(retained) && current?.generation != retained.generation)
                RetirePayload(slot.Payload(retained.generation));
        }

        private static void Publish(string temporary, string destination)
        {
            if (File.Exists(destination)) File.Replace(temporary, destination, null);
            else File.Move(temporary, destination);
        }

        public System.Threading.Tasks.Task<string> StoreResourceAsync(FileData file, string representation,
            Func<Stream, AsyncTask> write)
            => StoreResourceAsync(file, representation, null, write);

        public System.Threading.Tasks.Task<string> StoreResourceAsync(FileData file, string representation,
            string downloadedMd5, Func<Stream, AsyncTask> write)
            => StoreResourceAsync(file, representation, downloadedMd5, write, false);

        internal async System.Threading.Tasks.Task<string> StoreResourceAsync(FileData file, string representation,
            string downloadedMd5, Func<Stream, AsyncTask> write, bool textureFormatChecked,
            System.Threading.CancellationToken? preview = null)
        {
            if (string.IsNullOrWhiteSpace(file?.key) || string.IsNullOrEmpty(persistentDataPath))
                throw new ArgumentException("A resource key and a cache directory are required.");
            var slot = new Slot(persistentDataPath, file, representation);
            // A preview may populate an empty slot only. The second check
            // under the publication lock handles concurrent required writes.
            if (preview.HasValue && (preview.Value.IsCancellationRequested || File.Exists(slot.Manifest))) return null;
            bool verifyMedia = !slot.Raw && slot.Source.Length != 0;
            if (verifyMedia && !string.Equals(downloadedMd5, slot.Source, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Missing or incorrect media source checksum.");
            var receipt = new Receipt
            {
                schema = verifyMedia ? VerifiedMediaSchema : 1, sourceMd5 = slot.Source, version = slot.Version,
                textureFormatChecked = textureFormatChecked, generation = Guid.NewGuid().ToString("N")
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
                        PrepareReplacement(slot);
                    });
                }

                // The small receipt is the sole commit point. An interrupted write
                // cannot pair new bytes with old metadata or truncate a valid file.
                string json = JsonUtility.ToJson(receipt);
                File.WriteAllText(temporary, json);
                lock (PublicationGate)
                {
                    if (preview.HasValue && (preview.Value.IsCancellationRequested || File.Exists(slot.Manifest))) return null;
                    var old = Slot.Read(slot.Manifest);
                    bool keepOld = old != null && old.version != slot.Version && slot.IsRetained(old.version);
                    if (keepOld)
                    {
                        // Write history first. Disk exhaustion must leave the old head readable.
                        string history = slot.History(old.version);
                        string staged = history + ".tmp";
                        try
                        {
                            File.Copy(slot.Manifest, staged, true);
                            Publish(staged, history);
                        }
                        finally { TryDelete(staged); }
                    }
                    Publish(temporary, slot.Manifest);
                    published = true;
                    if (old != null && !keepOld) RetirePayload(slot.Payload(old.generation));
                    // Repairs supersede a damaged historical generation but keep its owners.
                    RemoveHistory(slot, receipt);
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
                foreach (var path in OriginalPaths(file.key, representation, slot, false))
                {
                    using var legacy = OpenOriginal(path, slot.Source);
                    if (legacy == null) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(slot.Prefix));
                    File.WriteAllBytes(slot.LegacyExclusion, Array.Empty<byte>());
                    break;
                }
            }
            lock (PublicationGate)
            {
                var current = Slot.Read(slot.Manifest);
                RemoveHistory(slot, current);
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
