/*-----------------------------------------------------------------------------
The MIT License (MIT)

This source file is part of GDGeek
    (Game Develop & Game Engine Extendable Kits)
For the latest info, see http://gdgeek.com/

Copyright (c) 2014-2021 GDGeek Software Ltd

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE.
-----------------------------------------------------------------------------
*/

using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using BclTask = System.Threading.Tasks.Task;

namespace GDGeek
{
    public class ThreadingTask : DataTask
    {
        private BclTask threading;

        public ThreadingTask(Func<BclTask> taskCreator)
        {
            if (taskCreator == null) throw new ArgumentNullException(nameof(taskCreator));
            init = () => threading = taskCreator();
            update = _ =>
            {
                if (TryTakeCompleted(ref threading, out var completed))
                    Notify(completed, this, resolve);
            };
        }

        // Detach before dispatch so reentrant polling cannot deliver or dispose
        // the same BCL task twice.
        internal static bool TryTakeCompleted<TTask>(ref TTask pending, out TTask completed) where TTask : BclTask
        {
            completed = Volatile.Read(ref pending);
            return completed != null && completed.IsCompleted &&
                   Interlocked.CompareExchange(ref pending, null, completed) == completed;
        }

        internal static void Notify(BclTask completed, DataTask receiver, Action success)
        {
            try
            {
                if (completed.IsCanceled)
                    receiver.reject(new OperationCanceledException("Task was canceled."));
                else if (completed.IsFaulted)
                    receiver.reject(completed.Exception.InnerException ?? completed.Exception);
                else
                    success();
            }
            catch (Exception error)
            {
                // The outcome is already committed. An observer's exception is
                // diagnostic information, not a second failure of the operation.
                Debug.LogException(error);
            }
            finally
            {
                completed.Dispose();
            }
        }
    }

    public class ThreadingTask<T> : DataTask<T>
    {
        private Task<T> threading;

        public ThreadingTask(Func<Task<T>> taskCreator)
        {
            if (taskCreator == null) throw new ArgumentNullException(nameof(taskCreator));
            init = () => threading = taskCreator();
            update = _ =>
            {
                if (ThreadingTask.TryTakeCompleted(ref threading, out var completed))
                    ThreadingTask.Notify(completed, this, () => resolve(completed.Result));
            };
        }
    }
}
