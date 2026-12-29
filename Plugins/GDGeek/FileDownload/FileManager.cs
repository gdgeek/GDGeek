using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace GDGeek.FileDownload
{ 


    public class FileManager : GDGeek.Singleton<FileManager> {

      
        private Dictionary<string, DataDownload<Stream, string>> downloads_ = new Dictionary<string, DataDownload<Stream, string>>();
        //private HashTable
      
          

        class TaskPack {
            public DataTask<Stream> task;
            public FileData data;
            public TaskPack(DataTask<Stream> task, FileData data) {
                this.task = task;
                this.data = data;
            }
        }
        private void Update()
        {
            foreach (var fd in this.downloads_) {

                if (fd.Value.queue.Count != 0 && !fd.Value.busy)
                {
                    fd.Value.busy = true;
                    DataDownload<Stream, string>.TaskPack pack = fd.Value.queue.Dequeue();
                    DataTask<Stream>  task =  loadImpl(pack.data, pack.cache);
                    task.then(stream=>pack.task.resolve(stream)).error(e=> pack.task.reject(e));
                  
                    
                    task.pushBack(() =>
                    {
                        fd.Value.busy = false;
                    });
                    task.run();
                }
            }
         
        }
        public DataTask<Stream> load(FileData data, bool cache = true) {

            DataTask<Stream> task = new DataTask<Stream>();
            TaskManager.PushFront(task, delegate
            {
                DataDownload<Stream, string> download = this.getDownload(data);
                download.queue.Enqueue(new DataDownload<Stream,string>.TaskPack(task, data, cache));
            });
            task.then(stream =>
            {
                stream.Position = 0;
            });
            return task;
        }

        private DataDownload<Stream, string> getDownload(FileData data)
            => getDownload(data.key);

        private DataDownload<Stream, string> getDownload(string fileName)
        {
            if (downloads_.ContainsKey(fileName))
            {
                return downloads_[fileName];
            }
            else {
                DataDownload<Stream,string> download = new DataDownload<Stream, string>();
                downloads_[fileName] = download;
                return download;
            }
        }

        private DataTask<Stream> loadImpl(FileData data, bool cache)
            => new ThreadingTask<Stream>(() => LoadAsync(data, cache));

        private async System.Threading.Tasks.Task<Stream> LoadAsync(FileData data, bool cache)
        {
            var local = LocalFile.Instance;
            if (cache)
            {
                var path = local.VerifiedPath(data.key, data.md5);
                if (path != null) return File.OpenRead(path);
            }

            // A failed download must reject the queued DataTask before touching the cache.
            var stream = await _readFromWeb(data);
            try
            {
                if (cache)
                    await _writeToCache(local, data.key, stream);
                else
                    cacheDelete(data);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                // The online result is still usable when the cache is read-only or full.
                Debug.LogWarning("Unable to cache download: " + error.Message);
            }
            finally
            {
                stream.Position = 0;
            }
            return stream;
        }

        public bool hasCache(FileData data)
            => LocalFile.Instance.exists(data.key, data.md5);
/*
        public string cachePath(FileData data)
          => LocalFile.Instance.getPathFile(data.key);
*/
        public void cacheDelete(FileData data)
            => LocalFile.Instance.delete(data.key);




        public bool hasFile(FileData data)
            => hasFile(data.key, data.md5);

        private bool hasFile(string fileName, string md5)
        => LocalFile.Instance.exists(fileName, md5);

        /*
        public string getPath(FileData data)
        {
            if (hasCache(data))
            {
                return cachePath(data);
            }
            return null;
        }
*/
  

        private static async System.Threading.Tasks.Task _writeToCache(LocalFile local, string key, Stream stream)
        {
            using (var output = local.write(key))
            {
                output.SetLength(0);
                await stream.CopyToAsync(output);
            }
        }

        public async System.Threading.Tasks.Task<Stream> _readFromWeb(FileData file)
        {
            using (var request = UnityWebRequest.Get(file.cdn))
            {
                request.timeout = 300;
                var operation = request.SendWebRequest();
                while (!operation.isDone)
                    await System.Threading.Tasks.Task.Yield();

                return OpenResponse(request.result, request.responseCode,
                    request.result == UnityWebRequest.Result.Success ? request.downloadHandler?.data : null,
                    file.md5);
            }
        }

        private static Stream OpenResponse(UnityWebRequest.Result result, long status, byte[] bytes, string md5)
        {
            // Local file requests can succeed with a zero HTTP response code.
            if (result != UnityWebRequest.Result.Success || (status != 0 && (status < 200 || status >= 300)))
                throw new IOException($"Download failed ({result}, HTTP {status}).");
            if (bytes == null || bytes.Length == 0)
                throw new InvalidDataException("Download was empty.");
            if (!LocalFile.MatchesChecksum(bytes, md5))
                throw new InvalidDataException("Downloaded file checksum mismatch.");
            return new MemoryStream(bytes);
        }
    }
}
