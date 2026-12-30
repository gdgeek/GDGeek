using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace GDGeek.FileDownload
{
    internal static class ResourceQueue
    {
        // Playback and preload must share one queue. Otherwise a second writer
        // can replace and unlink the path just handed to VideoPlayer.
        private static readonly Dictionary<(string, string), TaskCompletionSource<bool>> Pending = new();

        internal static async Task<T> ForKey<T>(string representation, string key, Func<Task<T>> operation)
        {
            var slot = (representation, key);
            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<bool> previous;
            lock (Pending)
            {
                Pending.TryGetValue(slot, out previous);
                Pending[slot] = done;
            }
            try
            {
                if (previous != null) await previous.Task;
                return await operation();
            }
            finally
            {
                lock (Pending)
                {
                    if (Pending[slot] == done) Pending.Remove(slot);
                }
                // Unblock the next request even when this one failed.
                done.SetResult(true);
            }
        }
    }
}
