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

#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

namespace GDGeek
{
    [ExecuteInEditMode]
    public class TaskRunnerInEditor : MonoBehaviour, ITaskRunner
    {
        private readonly Filter filter_ = new Filter();
        private readonly TaskQueue queue = new TaskQueue();
        private bool running_;
        private DateTime time_;

        public static TaskRunner Create(GameObject obj)
        {
            var runner = obj.GetComponent<TaskRunner>();
            return runner != null ? runner : obj.AddComponent<TaskRunner>();
        }

        public void update(float d) => queue.Tick(d);

        public void addTask(Task task)
        {
            queue.Add(task);
            if (running_) return;
            running_ = true;
            EditorApplication.update += editorUpdate;
            time_ = DateTime.UtcNow;
            editorUpdate();
        }

        public void editorUpdate()
        {
            var now = DateTime.UtcNow;
            update(filter_.interval((float)(now - time_).TotalSeconds));
            time_ = now;
            if (queue.IsEmpty) StopUpdating();
        }

        private void StopUpdating()
        {
            EditorApplication.update -= editorUpdate;
            running_ = false;
        }

        private void OnDestroy()
        {
            StopUpdating();
            queue.Clear();
        }
    }
}
#endif
