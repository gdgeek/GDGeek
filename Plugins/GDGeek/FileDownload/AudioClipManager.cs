using System;
using UnityEngine;  

namespace GDGeek.FileDownload
{
    public class AudioClipManager : ArchiveManager<AudioClip, AudioClipReader, AudioClipWeb, AudioType> {
        protected override string Representation => "audio";

        protected override AudioType ContextFor(FileData file, AudioType context)
        {
            if (context != AudioType.UNKNOWN) return context;
            string type = file.type ?? string.Empty;
            if (type.IndexOf("mpeg", StringComparison.OrdinalIgnoreCase) >= 0) return AudioType.MPEG;
            if (type.IndexOf("wav", StringComparison.OrdinalIgnoreCase) >= 0) return AudioType.WAV;
            return AudioType.UNKNOWN;
        }

        public static AudioClipManager Singleton {
            get;
            set;
        }
        protected void Awake() {
            AudioClipManager.Singleton = this;
        }

        protected void OnDestroy() {
            AudioClipManager.Singleton = null;
        }   
    };
   
}

