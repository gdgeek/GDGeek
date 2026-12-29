using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace GDGeek.Tests
{
    public sealed class FSMRegressionTests
    {
        [TestCase(true, true)]
        [TestCase(false, true)]
        [TestCase(false, false)]
        public void CompletionBelongsToLoadingOnce(bool atStartup, bool synchronous)
        {
            var fsm = new FSM();
            int stale = 0, completions = 0;
            var idle = new State().addAction("load", "loading");
            idle.addAction("loaded", _ => stale++);
            var loading = new State();
            var payload = new object();
            void Complete() => fsm.post("loaded", payload);
            if (synchronous) loading.onStart = Complete;
            loading.addAction("loaded", evt =>
            {
                Assert.That(evt.obj, Is.SameAs(payload));
                Assert.That(fsm.currSubState, Is.SameAs(loading));
                completions++;
                return "done";
            });
            fsm.addState("idle", idle);
            fsm.addState("loading", loading);
            fsm.addState("done", new State());

            fsm.init(atStartup ? "loading" : "idle");
            if (!atStartup) fsm.post("load");
            if (!synchronous)
            {
                Assert.That(fsm.currSubState, Is.SameAs(loading));
                Complete();
            }

            Assert.That(stale, Is.Zero);
            Assert.That(completions, Is.EqualTo(1));
            Assert.That(fsm.currSubState.name, Is.EqualTo("done"));
            Assert.That(fsm.lastStateName, Is.EqualTo("loading"));
        }

        [Test]
        public void ExitAndEntryEventsWaitForDefaultChildAndKeepParentPriority()
        {
            var fsm = new FSM();
            var calls = new List<string>();
            var idle = new State().addOver(() => fsm.post("exit"));
            var parent = new State().addStart(() => fsm.post(new FSMEvent("entry")));
            var child = new State().addStart(() =>
            {
                calls.Add("started");
                fsm.post("ready");
            });
            parent.addAction("exit", _ => calls.Add("parent exit"));
            child.addAction("exit", _ => calls.Add("child exit"));
            child.addAction("entry", _ => calls.Add("child entry"));
            parent.addAction("ready", _ => { calls.Add("parent ready"); return "sibling"; });
            child.addAction("ready", _ => calls.Add("child ready"));
            fsm.addState("idle", idle);
            fsm.addState("parent", parent);
            fsm.addState("child", child, "parent");
            fsm.addState("sibling", new State(), "parent");
            fsm.init("idle");

            fsm.translation("parent");

            Assert.That(calls, Is.EqualTo(new[] { "started", "parent exit", "child exit",
                "child entry", "parent ready" }));
            Assert.That(fsm.getCurrState("parent"), Is.SameAs(parent));
            Assert.That(fsm.currSubState.name, Is.EqualTo("sibling"));
        }

        [Test]
        public void RestartFinishesEntryBeforeItsOwnCompletionRuns()
        {
            var fsm = new FSM();
            var calls = new List<string>();
            int entries = 0;
            var state = new State().addStart(() =>
            {
                if (++entries == 2) fsm.post("ready");
                calls.Add("started");
            }).addOver(() => calls.Add("exited")).addAction("ready", "done");
            fsm.addState("loading", state);
            fsm.addState("done", new State());
            fsm.init("loading");

            fsm.translation("loading");

            Assert.That(calls, Is.EqualTo(new[] { "started", "exited", "started", "exited" }));
            Assert.That(fsm.currSubState.name, Is.EqualTo("done"));
        }

        [Test]
        public void DirectTransitionInsideEntryPrecedesLaterPostsWithoutOverwritingNewState()
        {
            var fsm = new FSM();
            var calls = new List<string>();
            fsm.addState("first", new State().addStart(() =>
            {
                fsm.translation("second");
                fsm.post("next");
                calls.Add("started");
            }).addOver(() => calls.Add("exited")));
            fsm.addState("second", new State().addAction("next", "done"));
            fsm.addState("done", new State());

            fsm.init("first");

            Assert.That(calls, Is.EqualTo(new[] { "started", "exited" }));
            Assert.That(fsm.currSubState.name, Is.EqualTo("done"));
            Assert.That(fsm.lastStateName, Is.EqualTo("second"));
        }

        [Test]
        public void HandlerCompletesItsTransitionBeforeNestedEventsRunInOrder()
        {
            var fsm = new FSM();
            var calls = new List<int>();
            var idle = new State().addAction("load", _ =>
            {
                fsm.post("step", 1);
                fsm.post("step", 2);
                return "loading";
            });
            var loading = new State();
            loading.addAction("step", evt =>
            {
                int step = evt.getValue<int>();
                calls.Add(step);
                if (step == 1) fsm.post("step", 3);
            });
            fsm.addState("idle", idle);
            fsm.addState("loading", loading);
            fsm.init("idle");

            fsm.post("load");

            Assert.That(calls, Is.EqualTo(new[] { 1, 2, 3 }));
        }

        [Test]
        public void FailedEntryDropsPendingEventsAndAllowsAnotherTransition()
        {
            var fsm = new FSM();
            int calls = 0;
            var idle = new State();
            idle.addAction("stale", _ => calls++);
            var next = new State();
            next.addAction("stale", _ => calls++);
            next.addAction("fresh", _ => calls++);
            fsm.addState("idle", idle);
            fsm.addState("broken", new State().addStart(() =>
            {
                fsm.post("stale");
                throw new InvalidOperationException();
            }));
            fsm.addState("next", next);
            fsm.init("idle");

            Assert.Throws<InvalidOperationException>(() => fsm.translation("broken"));
            fsm.translation("next");
            fsm.post("fresh");

            Assert.That(calls, Is.EqualTo(1));
            Assert.That(fsm.currSubState, Is.SameAs(next));
        }
    }
}
