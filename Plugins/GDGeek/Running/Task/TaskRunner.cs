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
using System.Collections.Generic;
using UnityEngine;

namespace GDGeek
{
    // The editor and the player must isolate callback failures in the same way.
    internal sealed class TaskQueue
    {
        private readonly Queue<Task> active = new Queue<Task>();
        private readonly Queue<Task> completed = new Queue<Task>();

        public bool IsEmpty => active.Count == 0 && completed.Count == 0;

        public void Add(Task task)
        {
            task.init();
            active.Enqueue(task);
        }

        public void Tick(float deltaTime)
        {
            // Remove each completion before invoking user code so it cannot replay.
            while (completed.Count != 0)
            {
                var task = completed.Dequeue();
                try
                {
                    task.shutdown();
                }
                catch (Exception error)
                {
                    Debug.LogException(error);
                }
            }

            // Work added from update() belongs to the next tick.
            int count = active.Count;
            for (int i = 0; i < count && active.Count != 0; i++)
            {
                var task = active.Dequeue();
                try
                {
                    task.update(deltaTime);
                    if (task.isOver())
                        completed.Enqueue(task);
                    else
                        active.Enqueue(task);
                }
                catch (Exception error)
                {
                    // shutdown also runs success continuations. Do not advance a failed task.
                    Debug.LogException(error);
                }
            }
        }

        public void Clear()
        {
            active.Clear();
            completed.Clear();
        }
    }

    public class TaskRunner : MonoBehaviour, ITaskRunner
    {
        private readonly Filter filter_ = new Filter();
        private readonly TaskQueue queue = new TaskQueue();

        public void update(float d) => queue.Tick(d);
        public void addTask(Task task) => queue.Add(task);
        protected virtual void Update() => update(filter_.interval(Time.deltaTime));
        public void OnDestroy() => queue.Clear();
    }
}
