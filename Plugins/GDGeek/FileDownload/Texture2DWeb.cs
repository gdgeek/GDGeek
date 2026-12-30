using System;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace GDGeek.FileDownload
{
    public class Texture2DWeb : ArchiveWeb<Texture2D, string>, IDisposable
    {
        private UnityWebRequest request;

        public override void get(string url, string context)
        {
            request = UnityWebRequestTexture.GetTexture(url);
            request.timeout = 300;
            request.SendWebRequest();
        }

        public override bool done => request.isDone;
        protected internal override byte[] SourceBytes => request.downloadHandler.data;

        public override Texture2D data
        {
            get
            {
                if (request.result != UnityWebRequest.Result.Success)
                    throw new IOException($"Image download failed ({request.result}, HTTP {request.responseCode}).");
                var texture = DownloadHandlerTexture.GetContent(request);
                if (!texture) throw new InvalidDataException("Could not decode downloaded image.");
                return texture;
            }
        }

        public void Dispose() => request?.Dispose();
    }
}
