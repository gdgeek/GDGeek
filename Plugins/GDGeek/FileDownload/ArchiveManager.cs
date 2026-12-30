using System;
using System.IO;
using UnityEngine;
using BclTask = System.Threading.Tasks.Task;

namespace GDGeek.FileDownload
{
    public class ArchiveManager<ARCHIVE, READER, WEB, CONTEXT> : MonoBehaviour
        where READER : ArchiveReader<ARCHIVE, CONTEXT>, new()
        where WEB : ArchiveWeb<ARCHIVE, CONTEXT>, new()
    {
        private readonly READER reader = new READER();

        protected virtual string Representation => typeof(ARCHIVE).FullName;
        protected virtual CONTEXT ContextFor(FileData file, CONTEXT context) => context;

        public DataTask<ARCHIVE> load(FileData data, bool cache = true, CONTEXT context = default)
            => Enqueue(data, cache, context, false);

        public DataTask preload(FileData data, CONTEXT context = default)
            => Enqueue(data, true, context, true);

        private DataTask<ARCHIVE> Enqueue(FileData data, bool cache, CONTEXT context, bool preloadOnly)
        {
            var file = data.Snapshot();
            var format = ContextFor(file, context);
            return new ThreadingTask<ARCHIVE>(() => reader.can(cache, format) && !string.IsNullOrWhiteSpace(file.key)
                ? ResourceQueue.ForKey(Representation, file.key, () => LoadAsync(file, LocalFile.Instance, format, preloadOnly))
                : LoadAsync(file, null, format, preloadOnly));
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

        private async System.Threading.Tasks.Task<ARCHIVE> LoadAsync(
            FileData file, LocalFile local, CONTEXT context, bool preloadOnly)
        {
            if (preloadOnly && !local)
                throw new InvalidOperationException("A cacheable media format, key and local cache are required for preload.");
            var representation = Representation;
            if (local)
            {
                using var input = await BclTask.Run(() => local.OpenVerifiedResource(file, representation));
                if (input != null)
                {
                    if (preloadOnly) return default;
                    try { return await reader.streamToObject(input, context); }
                    catch (Exception error) when (CacheError(error))
                    {
                        Debug.LogWarning("Unable to decode cached media: " + error.Message);
                    }
                }
            }

            var (archive, sourceMd5) = await DownloadAsync(file, context);
            try
            {
                if (local)
                {
                    await local.StoreResourceAsync(file, representation, sourceMd5,
                        output => reader.objectToStream(output, archive, context));
                }
            }
            catch (Exception error) when (CacheError(error))
            {
                // An online consumer can still use the downloaded object. A failed
                // preload, however, must not report the resource as ready offline.
                if (preloadOnly) throw;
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

        private static async System.Threading.Tasks.Task<(ARCHIVE archive, string sourceMd5)> DownloadAsync(
            FileData file, CONTEXT context)
        {
            ARCHIVE archive = default;
            try
            {
                byte[] bytes;
                var web = new WEB();
                using (web as IDisposable)
                {
                    web.get(file.cdn, context);
                    while (!web.done) await BclTask.Yield();
                    archive = web.data;
                    if (!LocalFile.IsMd5(file.md5)) return (archive, null);

                    // Copy from this request on Unity's thread and release its
                    // native buffer before hashing the managed bytes on a worker.
                    bytes = web.SourceBytes;
                }
                if (bytes == null || bytes.Length == 0)
                    throw new InvalidDataException("Missing media source bytes.");
                string digest = await BclTask.Run(() => LocalFile.ComputeMd5(bytes));
                if (!string.Equals(digest, file.md5, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Downloaded media checksum mismatch.");
                return (archive, digest);
            }
            catch
            {
                Release(archive);
                throw;
            }
        }
    }
}
