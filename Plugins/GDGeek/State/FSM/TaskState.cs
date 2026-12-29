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

namespace GDGeek
{
    public class TaskState : State
    {
        protected static int index_ = 0;

        private static void Bind(State state, Func<Task> creater, FSM fsm, Func<FSMEvent, string> nextState)
        {
            string over = "over" + index_++;
            Task current = null;
            int generation = 0;
            state.onStart += () =>
            {
                int entry = ++generation;
                current = creater();
                current.pushBack(() =>
                {
                    // The runner can deliver shutdown after an exit or a restart.
                    if (entry == generation)
                        fsm.post(over);
                }).run();
            };
            state.onOver += () =>
            {
                ++generation;
                if (current != null)
                    current.isOver = () => true;
                current = null;
            };
            state.addAction(over, nextState);
        }

        public TaskState(Func<Task> creater, FSM fsm, string nextState)
            : this(creater, fsm, _ => nextState) { }

        public TaskState(Func<Task> creater, FSM fsm, Func<FSMEvent, string> nextState)
        {
            Bind(this, creater, fsm, nextState);
        }

        public static State Create(Func<Task> creater, FSM fsm, Func<FSMEvent, string> nextState)
        {
            var state = new State();
            Bind(state, creater, fsm, nextState);
            return state;
        }

        public static State Create(Func<Task> creater, FSM fsm, string nextState)
            => Create(creater, fsm, _ => nextState);
    }
}
