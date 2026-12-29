using System;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace GDGeek.Tests
{
    public sealed class TaskRunnerRegressionTests
    {
        private GameObject root;
        private TaskRunner runner;

        [SetUp]
        public void SetUp()
        {
            root = new GameObject("Task runner test");
            runner = root.AddComponent<TaskRunner>();
        }

        [TearDown]
        public void TearDown() => UnityEngine.Object.DestroyImmediate(root);

        [TestCase(false)]
        [TestCase(true)]
        public void FaultDoesNotDropOtherTasksOrRepeatTheFault(bool inCompletionCheck)
        {
            int attempts = 0, ticks = 0, completed = 0;
            var broken = new Task();
            if (inCompletionCheck)
                broken.isOver = () => { attempts++; throw new InvalidOperationException("task fault"); };
            else
                broken.update = _ => { attempts++; throw new InvalidOperationException("task fault"); };
            runner.addTask(broken);
            runner.addTask(new Task
            {
                update = _ => ticks++,
                isOver = () => ticks == 2,
                shutdown = () => completed++
            });

            LogAssert.Expect(LogType.Exception, new Regex("InvalidOperationException: task fault"));
            for (int i = 0; i < 4; i++) runner.update(0.01f);
            Assert.AreEqual(1, attempts);
            Assert.AreEqual(2, ticks);
            Assert.AreEqual(1, completed);
        }

        [Test]
        public void ThrowingShutdownDoesNotReplayOrStarveOtherCallbacks()
        {
            int first = 0, last = 0, nested = 0;
            runner.addTask(new Task { shutdown = () => first++ });
            runner.addTask(new Task { shutdown = () => throw new InvalidOperationException("shutdown fault") });
            runner.addTask(new Task { shutdown = () =>
            {
                last++;
                runner.addTask(new Task { shutdown = () => nested++ });
            }});
            runner.update(0.01f);
            Assert.AreEqual(0, first, "Completion is deferred by one tick");
            LogAssert.Expect(LogType.Exception, new Regex("InvalidOperationException: shutdown fault"));
            for (int i = 0; i < 3; i++) runner.update(0.01f);
            Assert.AreEqual(1, first);
            Assert.AreEqual(1, last);
            Assert.AreEqual(1, nested);
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void ReentryIgnoresPreviousCompletion(bool useFactory, bool previousAlreadyFinished)
        {
            var manager = root.AddComponent<TaskManager>();
            var editor = (TaskRunnerInEditor)manager.editorRunner;
            var fsm = new FSM();
            int entries = 0, completions = 0;
            bool ready = false;
            Task StartTask()
            {
                int entry = ++entries;
                return new Task { isOver = () => entry == 1 ? previousAlreadyFinished : ready };
            }
            string Finish(FSMEvent _) { completions++; return "done"; }
            State state = useFactory
                ? TaskState.Create(StartTask, fsm, Finish)
                : new TaskState(StartTask, fsm, Finish);
            fsm.addState("loading", state);
            fsm.addState("done", new State());
            fsm.init("loading");
            fsm.translation("loading");
            editor.editorUpdate();
            editor.editorUpdate();
            Assert.AreEqual("loading", fsm.currSubState.name);
            Assert.AreEqual(0, completions);
            ready = true;
            editor.editorUpdate();
            editor.editorUpdate();
            Assert.AreEqual("done", fsm.currSubState.name);
            Assert.AreEqual(1, completions);
        }
    }
}
