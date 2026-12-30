
using UnityEngine;

namespace GDGeek.FileDownload
{

    public class Texture2DManager : ArchiveManager<Texture2D, Texture2DReader, Texture2DWeb, string>
    {
        protected override string Representation => "texture";
        protected override string ContextFor(FileData file, string context)
        {
            string format = (string.IsNullOrWhiteSpace(context) ? file.type : context)?.Split(';')[0].Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(format) || format == "application/octet-stream" || format == "binary/octet-stream")
                format = System.IO.Path.GetExtension(file.key)?.ToLowerInvariant();
            return format switch
            {
                "image/jpg" or "image/pjpeg" or ".jpg" or ".jpeg" => "image/jpeg",
                ".png" => "image/png",
                ".tga" or "image/x-tga" => "image/tga",
                _ => format
            };
        }

        public static Texture2DManager Singleton
        {
            get;
            private set;
        } = null;
        protected void Awake()
        {
            if (Texture2DManager.Singleton)
            {
                Debug.LogError("More Texture2DManager in Scene");
                
            }

            Texture2DManager.Singleton = this;
        }

        protected void OnDestroy()
        {
            Texture2DManager.Singleton = null;
        }
    };
   
}
