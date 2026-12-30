
using UnityEngine;

namespace GDGeek.FileDownload
{

    public class Texture2DManager : ArchiveManager<Texture2D, Texture2DReader, Texture2DWeb, string>
    {
        protected override string Representation => "texture";
        public static bool CanCache(FileData file) =>
            !string.IsNullOrWhiteSpace(file?.key) && Texture2DReader.Supports(FormatFor(file, null));

        protected override string ContextFor(FileData file, string context) => FormatFor(file, context);

        private static string FormatFor(FileData file, string context)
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

        protected override bool NeedsFormatCheck(FileData file, string format, LocalFile local,
            System.IO.Stream input, bool online)
        {
            // Only online scene preparation can renew an expired URL. A local
            // preload or display still has to verify and decode the old file.
            if (!online) return false;

            // A corrected PNG type or an ambiguous JPEG selection is suspect.
            string mime = file.type?.Split(';')[0].Trim().ToLowerInvariant();
            bool inferredJpeg = format == "image/jpeg" && (string.IsNullOrEmpty(mime) ||
                mime == "application/octet-stream" || mime == "binary/octet-stream");
            return (format == "image/png" || inferredJpeg) && local.IsUncheckedJpeg(file, input);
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
