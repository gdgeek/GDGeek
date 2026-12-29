using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace GDGeek.Tests
{
    public sealed class SchedulerIntegrationTests
    {
        [UnityTest]
        public IEnumerator EditorCompletesNestedWorkOnlyOnceAndUnsubscribesOnDestroy()
        {
            var root = new GameObject("Editor scheduler");
            try
            {
                var runner = root.AddComponent<TaskRunnerInEditor>();
                int updates = 0, completions = 0;
                runner.addTask(new Task
                {
                    update = _ => updates++,
                    shutdown = () => runner.addTask(new Task { shutdown = () => completions++ })
                });
                for (int i = 0; i < 30 && completions == 0; i++) yield return null;
                Assert.AreEqual(1, updates);
                Assert.AreEqual(1, completions);

                runner.addTask(new Task { update = _ => updates++, isOver = () => false });
                Object.DestroyImmediate(root);
                int atDestroy = updates;
                yield return null;
                yield return null;
                Assert.AreEqual(atDestroy, updates);
                Assert.AreEqual(1, completions);
            }
            finally
            {
                if (root != null) Object.DestroyImmediate(root);
            }
        }

        [UnityTest]
        public IEnumerator RuntimeRunsEachPhaseOnTheExpectedFrameAndDropsPendingWorkOnDestroy()
        {
            yield return new EnterPlayMode();
            var root = new GameObject("Runtime scheduler");
            try
            {
                var runner = root.AddComponent<TaskRunner>();
                var events = new List<string>();
                int firstTick = -1, secondTick = -1;
                runner.addTask(new Task
                {
                    init = () => events.Add("init"),
                    update = _ =>
                    {
                        firstTick = Time.frameCount;
                        events.Add("first");
                        runner.addTask(new Task
                        {
                            update = elapsed => { secondTick = Time.frameCount; events.Add("second"); },
                            shutdown = () => events.Add("end second")
                        });
                    },
                    shutdown = () => events.Add("end first")
                });
                for (int i = 0; i < 20 && events.Count < 5; i++) yield return null;
                CollectionAssert.AreEqual(new[] { "init", "first", "end first", "second", "end second" }, events);
                Assert.Greater(secondTick, firstTick);

                runner.addTask(new Task { shutdown = () => events.Add("late") });
                Object.Destroy(root);
                yield return null;
                yield return null;
                Assert.AreEqual(5, events.Count);
            }
            finally
            {
                if (root != null) Object.Destroy(root);
            }
            yield return new ExitPlayMode();
        }

        [UnityTearDown]
        public IEnumerator RestoreEditMode()
        {
            if (EditorApplication.isPlaying) yield return new ExitPlayMode();
        }
    }
}
