using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using BclTask = System.Threading.Tasks.Task;

namespace GDGeek.Tests
{
    public sealed class DataTaskRegressionTests
    {
        [Test]
        public void FirstFailureWinsAcrossBothRejectOverloadsAndResolve()
        {
            var task = new DataTask();
            int successes = 0;
            var errors = new List<Exception>();
            var first = new OperationCanceledException();
            task.then(() => successes++).error(errors.Add);

            task.reject(first);
            task.resolve();
            task.reject("late");

            Assert.That(task.isOver(), Is.True);
            Assert.That(successes, Is.Zero);
            Assert.That(errors, Is.EqualTo(new[] { first }));
        }

        [Test]
        public void TypedResultIsPublishedBeforeBaseCallbackAndSurvivesReentry()
        {
            var task = new DataTask<int>();
            var calls = new List<int>();
            ((DataTask)task).then(() =>
            {
                calls.Add(task.isOver() ? task.data : -1);
                if (calls.Count == 1)
                {
                    task.reject("nested");
                    task.resolve(9);
                }
            });
            task.then(value => calls.Add(value * 10)).error(_ => calls.Add(-2));

            task.resolve(7);
            task.resolve(8);
            ((DataTask)task).resolve();

            Assert.That(calls, Is.EqualTo(new[] { 7, 70 }));
            Assert.That(task.data, Is.EqualTo(7));
        }

        [Test]
        public void RejectedGenericTaskNeverStoresALateResult()
        {
            var task = new DataTask<string>();
            int failures = 0;
            task.error(_ => failures++);
            task.reject("first");
            task.resolve("late");

            Assert.That(task.data, Is.Null);
            Assert.That(failures, Is.EqualTo(1));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void LateSubscriptionsDoNotReplayOrReceiveASecondOutcome(bool success)
        {
            var task = new DataTask<string>();
            var reason = new InvalidOperationException("first");
            if (success)
                task.resolve("accepted");
            else
            {
                LogAssert.Expect(LogType.Error, "Error:first");
                task.reject(reason);
            }

            int completions = 0;
            string result = null;
            Exception failure = null;
            ((DataTask)task).then(() => completions++);
            task.then(value => result = value).error(error => failure = error);
            task.resolve("late");
            Assert.That(completions, Is.Zero);
            Assert.That(result, Is.Null);
            Assert.That(failure, Is.Null);
        }

        [Test]
        public void DirectSubscriberExceptionPropagatesWithoutChangingOutcome()
        {
            var task = new DataTask<int>();
            int failures = 0;
            var consumer = new InvalidOperationException("consumer");
            task.then(_ => throw consumer).error(_ => failures++);
            Assert.That(Assert.Throws<InvalidOperationException>(() => task.resolve(4)), Is.SameAs(consumer));
            task.reject(consumer);
            Assert.That(task.data, Is.EqualTo(4));
            Assert.That(failures, Is.Zero);
        }

        [Test]
        public void ConcurrentSettlersPublishOneConsistentResult()
        {
            for (int i = 0; i < 16; ++i)
            {
                var task = new DataTask<int>();
                int notifications = 0, delivered = 0;
                task.then(value =>
                {
                    Interlocked.Exchange(ref delivered, value);
                    Interlocked.Increment(ref notifications);
                }).error(_ => Interlocked.Increment(ref notifications));
                using (var start = new ManualResetEventSlim())
                {
                    var first = BclTask.Run(() => { start.Wait(); task.resolve(1); });
                    var second = BclTask.Run(() => { start.Wait(); task.resolve(2); });
                    var failure = BclTask.Run(() => { start.Wait(); task.reject("offline"); });
                    start.Set();
                    Assert.That(BclTask.WaitAll(new[] { first, second, failure }, 5000), Is.True);
                }
                Assert.That(notifications, Is.EqualTo(1));
                Assert.That(task.data, Is.EqualTo(delivered));
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ThreadedSuccessSubscriberFaultIsReportedOnceAndNeverRejected(bool typed)
        {
            int successes = 0, errors = 0;
            void Throw()
            {
                successes++;
                throw new InvalidOperationException("subscriber failure");
            }

            DataTask task;
            if (typed)
                task = new ThreadingTask<int>(() => BclTask.FromResult(42)).then(_ => Throw());
            else
                task = new ThreadingTask(() => BclTask.CompletedTask).then(Throw);
            task.error(_ => errors++);
            task.init();
            LogAssert.Expect(LogType.Exception, new Regex("InvalidOperationException: subscriber failure"));
            task.update(0);
            task.update(0);

            Assert.That(task.isOver(), Is.True);
            Assert.That(successes, Is.EqualTo(1));
            Assert.That(errors, Is.Zero);
        }

        [TestCase(true, true)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(false, false)]
        public void ThreadedCancellationAndFaultRejectOnce(bool typed, bool cancelled)
        {
            var source = new System.Threading.Tasks.TaskCompletionSource<int>();
            DataTask task = typed
                ? (DataTask)new ThreadingTask<int>(() => source.Task)
                : new ThreadingTask(() => source.Task);
            var errors = new List<Exception>();
            task.error(errors.Add);
            task.init();
            task.update(0);
            Assert.That(task.isOver(), Is.False);
            var problem = new InvalidOperationException("transport");
            if (cancelled)
                source.SetCanceled();
            else
                source.SetException(problem);
            task.update(0);
            task.update(0);
            task.resolve();
            Assert.That(errors.Count, Is.EqualTo(1));
            if (cancelled)
                Assert.That(errors[0], Is.InstanceOf<OperationCanceledException>());
            else
                Assert.That(errors[0], Is.SameAs(problem));
        }
    }
}
