using System;
using UnityEngine;

namespace GDGeek
{
    public class DataTask : Task
    {
        protected Action doThen;
        protected Action<Exception> doError;
        protected readonly object settlementGate = new object();
        private volatile bool completed;

        // The runner can observe completion without taking the subscription lock.
        // WhiteLabelRequest also sets this flag when it owns cancellation or rejection.
        protected bool over
        {
            get => completed;
            set => completed = value;
        }

        public DataTask()
        {
            isOver = () => over;
        }

        // Subscriptions are for a future outcome only. A late subscription never
        // replays completion or changes the order in which a BranchList starts.
        public DataTask then(Action callback)
        {
            lock (settlementGate)
            {
                if (!over) doThen += callback;
            }
            return this;
        }

        public DataTask error(Action<Exception> callback)
        {
            lock (settlementGate)
            {
                if (!over) doError += callback;
            }
            return this;
        }

        public void reject(string message) => reject(new Exception(message));

        public void reject(Exception exception)
        {
            Action<Exception> failure;
            lock (settlementGate)
            {
                if (over) return;
                failure = doError;
                CompleteLocked();
            }

            if (failure != null)
                failure(exception);
            else
                Debug.LogError("Error:" + exception?.Message);
        }

        public void resolve()
        {
            Action success;
            lock (settlementGate)
            {
                if (over) return;
                success = doThen;
                CompleteLocked();
            }

            success?.Invoke();
        }

        // Snapshot the winning callbacks and publish any payload before setting
        // over. Never execute subscribers under the lock.
        protected virtual void CompleteLocked()
        {
            doThen = null;
            doError = null;
            over = true;
        }

        public new static DataTask T
        {
            get
            {
                var task = new DataTask();
                task.pushFront(task.resolve);
                return task;
            }
        }
    }

    public class DataTask<D> : DataTask
    {
        protected Action<D> doThenWithData;
        public D data { private set; get; }

        public DataTask(D data)
        {
            init = () => resolve(data);
        }

        public DataTask() { }

        public DataTask<D> then(Action<D> callback)
        {
            lock (settlementGate)
            {
                if (!over) doThenWithData += callback;
            }
            return this;
        }

        public new DataTask<D> error(Action<Exception> callback)
        {
            base.error(callback);
            return this;
        }

        public void resolve(D data)
        {
            Action success;
            Action<D> typedSuccess;
            lock (settlementGate)
            {
                if (over) return;
                this.data = data;
                success = doThen;
                typedSuccess = doThenWithData;
                CompleteLocked();
            }

            success?.Invoke();
            typedSuccess?.Invoke(data);
        }

        protected override void CompleteLocked()
        {
            doThenWithData = null;
            base.CompleteLocked();
        }

        public new static DataTask<D> T
        {
            get
            {
                var task = new DataTask<D>();
                task.pushFront(() => task.resolve(default(D)));
                return task;
            }
        }
    }
}
