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

        protected internal override string EncodingContext(string requested, byte[] source)
        {
            // File extensions and CDN metadata can disagree with the response.
            // Only let the lossy encoder discard alpha for an actual JPEG.
            if (requested != "image/jpeg") return requested;
            var bytes = source ?? SourceBytes;
            return bytes != null && bytes.Length >= 3 && bytes[0] == 0xff &&
                   bytes[1] == 0xd8 && bytes[2] == 0xff ? "image/jpeg" : "image/png";
        }

        public override Texture2D data
        {
            get
            {
                if (request.result != UnityWebRequest.Result.Success)
                    throw new ResourceHttpException(request.responseCode, $"Image download failed ({request.result}, HTTP {request.responseCode}).");
                var texture = DownloadHandlerTexture.GetContent(request);
                if (!texture) throw new InvalidDataException("Could not decode downloaded image.");
                return texture;
            }
        }

        public void Dispose() => request?.Dispose();
    }
}
