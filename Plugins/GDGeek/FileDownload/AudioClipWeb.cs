using System;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace GDGeek.FileDownload
{
    public class AudioClipWeb : ArchiveWeb<AudioClip, AudioType>, IDisposable
    {
        private UnityWebRequest request;

        public override void get(string url, AudioType type = AudioType.WAV)
        {
            request = UnityWebRequestMultimedia.GetAudioClip(url, type);
            request.timeout = 300;
            request.SendWebRequest();
        }

        public override bool done => request.isDone;
        protected internal override byte[] SourceBytes => request.downloadHandler.data;

        public override AudioClip data
        {
            get
            {
                if (request.result != UnityWebRequest.Result.Success)
                    throw new ResourceHttpException(request.responseCode, $"Audio download failed ({request.result}, HTTP {request.responseCode}).");
                var clip = DownloadHandlerAudioClip.GetContent(request);
                if (!clip || clip.loadState == AudioDataLoadState.Failed)
                    throw new InvalidDataException("Could not decode downloaded audio.");
                return clip;
            }
        }

        public void Dispose() => request?.Dispose();
    }
}
