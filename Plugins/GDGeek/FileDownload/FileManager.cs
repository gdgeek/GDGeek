using System;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;
using BclTask = System.Threading.Tasks.Task;

namespace GDGeek.FileDownload
{
    public class FileManager : GDGeek.Singleton<FileManager>
    {
        public DataTask<Stream> load(FileData data, bool cache = true)
        {
            var file = data.Snapshot();
            return new ThreadingTask<Stream>(() => LoadSnapshotAsync(file, cache));
        }

        // Awaitable importers can outlive a scene's GDGeek task runner.
        public static Task<Stream> LoadAsync(FileData data)
            => LoadSnapshotAsync(data.Snapshot(), true);

        private static Task<Stream> LoadSnapshotAsync(FileData file, bool cache)
            // Bypassing the cache must not evict a copy used by another consumer.
            => cache && !string.IsNullOrWhiteSpace(file.key)
                ? ResourceQueue.ForKey("raw", file.key, () => LoadCachedAsync(file))
                : DownloadAsync(file);

        private static async Task<Stream> LoadCachedAsync(FileData data)
        {
            var local = LocalFile.Instance;
            if (!local) return await DownloadAsync(data);
            var cached = await BclTask.Run(() => local.OpenVerifiedResource(data));
            if (cached != null) return cached;

            var stream = await DownloadAsync(data);
            try
            {
                await local.StoreResourceAsync(data, "raw", output => stream.CopyToAsync(output));
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                // The verified online result remains usable on read-only or full storage.
                Debug.LogWarning("Unable to cache download: " + error.Message);
            }
            finally
            {
                stream.Position = 0;
            }
            return stream;
        }

        // VideoPlayer needs a real verified file path, not an in-memory stream.
        // Publish in the same raw representation as the model and preload paths.
        public static Task<string> LoadPathAsync(FileData data)
            => WithCachedPathAsync(data, path => path);

        public static Task<LocalFile.PlaybackFile> AcquirePlaybackAsync(FileData data)
            => WithCachedPathAsync(data, path => new LocalFile.PlaybackFile(path));

        private static async Task<T> WithCachedPathAsync<T>(FileData data, Func<string, T> acquire)
        {
            var file = data.Snapshot();
            if (string.IsNullOrWhiteSpace(file.key))
                throw new InvalidDataException("A resource key is required for file playback.");
            // Pin a player's generation before the next same-key writer can run.
            return await ResourceQueue.ForKey("raw", file.key, async () => acquire(await LoadCachedPathAsync(file)));
        }

        private static async Task<string> LoadCachedPathAsync(FileData file)
        {
            var local = LocalFile.Instance;
            if (!local) throw new InvalidOperationException("Local file cache is unavailable.");
            var path = await BclTask.Run(() => local.VerifiedResourcePath(file));
            if (path != null) return path;

            using var stream = await DownloadAsync(file);
            return await local.StoreResourceAsync(file, "raw", output => stream.CopyToAsync(output));
        }

        public bool hasCache(FileData data) => LocalFile.Instance.VerifiedResourcePath(data) != null;

        public bool hasFile(FileData data) => hasCache(data);

        public void cacheDelete(FileData data) => LocalFile.Instance.DeleteResource(data);

        public Task<Stream> _readFromWeb(FileData file) => DownloadAsync(file);

        private static async Task<Stream> DownloadAsync(FileData file)
        {
            var checksum = file.md5;
            using var request = UnityWebRequest.Get(file.cdn);
            request.timeout = 300;
            var operation = request.SendWebRequest();
            while (!operation.isDone)
                await BclTask.Yield();

            var result = request.result;
            var status = request.responseCode;
            var bytes = result == UnityWebRequest.Result.Success ? request.downloadHandler?.data : null;
            return await BclTask.Run(() => OpenResponse(result, status, bytes, checksum));
        }

        private static Stream OpenResponse(UnityWebRequest.Result result, long status, byte[] bytes, string md5)
        {
            // Local file requests can succeed with a zero HTTP response code.
            if (result != UnityWebRequest.Result.Success || (status != 0 && (status < 200 || status >= 300)))
            {
                string message = $"Download failed ({result}, HTTP {status}).";
                if (ResourceHttpException.NeedsNewUrl(status)) throw new ResourceHttpException(status, message);
                throw new IOException(message);
            }
            if (bytes == null || bytes.Length == 0)
                throw new InvalidDataException("Download was empty.");
            if (!LocalFile.MatchesChecksum(bytes, md5))
                throw new InvalidDataException("Downloaded file checksum mismatch.");
            return new MemoryStream(bytes);
        }
    }
}
