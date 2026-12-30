using System;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;
using BclTask = System.Threading.Tasks.Task;

namespace GDGeek.FileDownload
{
    public class ArchiveManager<ARCHIVE, READER, WEB, CONTEXT> : MonoBehaviour
        where READER : ArchiveReader<ARCHIVE, CONTEXT>, new()
        where WEB : ArchiveWeb<ARCHIVE, CONTEXT>, new()
    {
        private enum Use { Display, Offline, Online, Preview }
        private readonly READER reader = new READER();

        protected virtual string Representation => typeof(ARCHIVE).FullName;
        protected virtual CONTEXT ContextFor(FileData file, CONTEXT context) => context;

        protected virtual bool NeedsFormatCheck(FileData file, CONTEXT format, LocalFile local, Stream input,
            bool online) => false;

        public DataTask<ARCHIVE> load(FileData data, bool cache = true, CONTEXT context = default)
            => Enqueue(data, cache, context, Use.Display);

        public DataTask preload(FileData data, CONTEXT context = default)
            => Enqueue(data, true, context, Use.Offline);

        // Scene readiness is different from a promise to have a durable file.
        // A decoded and verified online response can survive a local I/O failure.
        public DataTask PrepareOnline(FileData data, CONTEXT context = default)
            => Enqueue(data, true, context, Use.Online);

        // Isolated previews can read a published file but must never own a
        // writer's queue position or evict a version required by a scene.
        public DataTask<ARCHIVE> Preview(FileData data, CancellationToken cancellation, CONTEXT context = default)
        {
            var file = data.Snapshot();
            var format = ContextFor(file, context);
            return new ThreadingTask<ARCHIVE>(() => LoadAsync(file, LocalFile.Instance,
                format, Use.Preview, cancellation));
        }

        private DataTask<ARCHIVE> Enqueue(FileData data, bool cache, CONTEXT context, Use use)
        {
            var file = data.Snapshot();
            var format = ContextFor(file, context);
            return new ThreadingTask<ARCHIVE>(() => reader.can(cache, format) && !string.IsNullOrWhiteSpace(file.key)
                ? ResourceQueue.ForKey(Representation, file.key, () => LoadAsync(file, LocalFile.Instance, format, use))
                : LoadAsync(file, null, format, use));
        }

        public bool hasCache(FileData file)
        {
            var local = LocalFile.Instance;
            return local && local.VerifiedResourcePath(file, Representation) != null;
        }

        private static bool CacheError(Exception error) =>
            error is IOException || error is UnauthorizedAccessException || error is InvalidDataException ||
            error is ArgumentException || error is InvalidOperationException || error is NotSupportedException ||
            error is UnityException || error is OverflowException;

        // Keep only positive decode results for old media, never the texture
        // itself. A different digest or decoder needs a new check, even if the
        // key, source hash or URL is unchanged. Modern archives skip this step.
        private readonly HashSet<(string, CONTEXT)> decodedLegacy = new();

        private async System.Threading.Tasks.Task<ARCHIVE> ReadCachedAsync(
            Stream input, string uncheckedDigest, CONTEXT context, bool preloadOnly)
        {
            if (preloadOnly && (uncheckedDigest == null || decodedLegacy.Contains((uncheckedDigest, context))))
                return default;

            var decoded = await reader.streamToObject(input, context);
            if (uncheckedDigest != null)
            {
                if (decodedLegacy.Count >= 512) decodedLegacy.Clear();
                decodedLegacy.Add((uncheckedDigest, context));
            }
            if (!preloadOnly) return decoded;
            Release(decoded);
            return default;
        }

        private async System.Threading.Tasks.Task<ARCHIVE> LoadAsync(
            FileData file, LocalFile local, CONTEXT context, Use use,
            CancellationToken cancellation = default)
        {
            cancellation.ThrowIfCancellationRequested();
            bool preloadOnly = use == Use.Offline || use == Use.Online;
            if (use == Use.Offline && !local)
                throw new InvalidOperationException("A cacheable media format, key and local cache are required for preload.");
            var representation = Representation;
            bool refreshFormat = false;
            if (local)
            {
                var cached = await BclTask.Run(() => local.OpenVerifiedArchive(file, representation));
                using var input = cached.input;
                cancellation.ThrowIfCancellationRequested();
                if (input != null && use != Use.Preview)
                    refreshFormat = NeedsFormatCheck(file, context, local, input, use == Use.Online);
                if (input != null && !refreshFormat)
                {
                    try { return await ReadCachedAsync(input, cached.uncheckedTextureMd5, context, preloadOnly); }
                    catch (Exception error) when (CacheError(error))
                    {
                        Debug.LogWarning("Unable to decode cached media: " + error.Message);
                    }
                }
            }

            ARCHIVE archive;
            string sourceMd5;
            CONTEXT encoding;
            try { (archive, sourceMd5, encoding) = await DownloadAsync(file, context, cancellation); }
            catch (ResourceHttpException error) when (refreshFormat && !error.MayNeedNewUrl)
            {
                // If an upgrade cannot reach the source, the last verified
                // copy remains usable. Do not mark it as repaired.
                var cached = await BclTask.Run(() => local.OpenVerifiedArchive(file, representation));
                using var previous = cached.input;
                if (previous == null) throw;
                return await ReadCachedAsync(previous, cached.uncheckedTextureMd5, context, preloadOnly);
            }
            try
            {
                if (local && (use != Use.Preview || (reader.can(true, context) && !string.IsNullOrWhiteSpace(file.key))))
                {
                    await local.StoreResourceAsync(file, representation, sourceMd5,
                        output => reader.objectToStream(output, archive, encoding), representation == "texture",
                        use == Use.Preview ? cancellation : (CancellationToken?)null);
                }
            }
            catch (Exception error) when (CacheError(error))
            {
                // An online consumer can still use the downloaded object. A failed
                // preload, however, must not report the resource as ready offline.
                if (preloadOnly && !(use == Use.Online && (error is IOException ||
                    error is UnauthorizedAccessException || error is NotSupportedException))) throw;
                Debug.LogWarning("Unable to cache media: " + error.Message);
            }
            finally
            {
                if (preloadOnly) Release(archive);
            }
            return preloadOnly ? default : archive;
        }

        public async System.Threading.Tasks.Task<ARCHIVE> _readFromWeb(FileData file, CONTEXT context)
            => (await DownloadAsync(file.Snapshot(), context)).archive;

        private static void Release(ARCHIVE archive)
        {
            if (archive is UnityEngine.Object temporary && temporary)
            {
                if (Application.isPlaying) Destroy(temporary);
                else DestroyImmediate(temporary);
            }
        }

        private static async System.Threading.Tasks.Task<(ARCHIVE archive, string sourceMd5, CONTEXT encoding)> DownloadAsync(
            FileData file, CONTEXT context, CancellationToken cancellation = default)
        {
            ARCHIVE archive = default;
            try
            {
                byte[] bytes;
                CONTEXT encoding;
                var web = new WEB();
                using (web as IDisposable)
                {
                    cancellation.ThrowIfCancellationRequested();
                    web.get(file.cdn, context);
                    while (!web.done)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        await BclTask.Yield();
                    }
                    cancellation.ThrowIfCancellationRequested();
                    archive = web.data;
                    if (!LocalFile.IsMd5(file.md5)) return (archive, null, web.EncodingContext(context, null));

                    // Copy from this request on Unity's thread and release its
                    // native buffer before hashing the managed bytes on a worker.
                    bytes = web.SourceBytes;
                    encoding = web.EncodingContext(context, bytes);
                }
                if (bytes == null || bytes.Length == 0)
                    throw new InvalidDataException("Missing media source bytes.");
                string digest = await BclTask.Run(() => LocalFile.ComputeMd5(bytes));
                cancellation.ThrowIfCancellationRequested();
                if (!string.Equals(digest, file.md5, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Downloaded media checksum mismatch.");
                return (archive, digest, encoding);
            }
            catch
            {
                Release(archive);
                throw;
            }
        }
    }
}
