using System;
using UnityEngine;

using GDGeek.FileDownload;
namespace GDGeek.FileDownload
{
    // Keep HTTP failures distinct from a disk write or a bad digest. Only
    // authorization/expiration responses can warrant renewing a scene URL.
    public sealed class ResourceHttpException : System.IO.IOException
    {
        public long Status { get; }
        public bool MayNeedNewUrl => NeedsNewUrl(Status);
        internal static bool NeedsNewUrl(long status) => status == 401 || status == 403 || status == 410;

        public ResourceHttpException(long status, string message) : base(message) => Status = status;
    }

    public abstract class ArchiveWeb<ARCHIVE,CONTEXT>
    {
    
        public abstract void get(string url, CONTEXT context);
        public abstract bool done { get; }
        public abstract ARCHIVE data { get; }

        protected internal virtual CONTEXT EncodingContext(CONTEXT requested, byte[] source) => requested;

        // Available only while the completed request is still alive.
        protected internal virtual byte[] SourceBytes => null;
    }
}

