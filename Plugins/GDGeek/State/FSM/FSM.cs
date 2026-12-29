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


using UnityEngine;
using System.Collections;
using System.Collections.Generic;
using System;

namespace GDGeek
{
    public class FSM
    {

        public string lastStateName { get; private set; } = null;
        private Dictionary<string, StateBase> states_ = new Dictionary<string, StateBase>();
        private List<StateBase> currState_ = new List<StateBase>();
        private readonly Queue<(string target, FSMEvent evt)> pending_ = new Queue<(string, FSMEvent)>();
        private bool dispatching_;
        private bool debug_ = false;


        string[] currStatesName
        {
            get;
            set;
        }





        public FSM(bool debug = false)
        {
            debug_ = debug;
            StateBase root = new StateBase();
            root.name = "@root";
            this.states_[root.name] = root;
            this.currState_.Add(root);
        }
/*
        public FSM(string name, bool debug = false)
        {
          //  this._name = name;
            debug_ = debug;
            StateBase root = new StateBase();
            root.name = "@root";
            this.states_[root.name] = root;
            this.currState_.Add(root);
        }
*/
/*
        public void addState(StateBase state)
         => this.addState(state.name, (StateBase)(state));
       */

        public void addState(string stateName, StateBase state)
            => this.addState(stateName, state, "");
        


        public void addState(StateBase state, string fatherName)
            => this.addState(state.name, (StateBase)(state), fatherName);
        
      
        public void addState(string stateName, StateBase state, string fatherName)
        {

            if (fatherName == "")
            {
                state.fatherName = "@root";
            }
            else
            {
                state.fatherName = fatherName;
            }
            state.getCurrState = delegate (string name)
            {
                for (int i = 0; i < this.currState_.Count; ++i)
                {
                    StateBase s = this.currState_[i] as StateBase;
                    if (s.name == name)
                    {
                        return s;
                    }
                }
                return null;
            };
            if (this.states_.ContainsKey(state.fatherName))
            {
                if (string.IsNullOrEmpty(this.states_[state.fatherName].defSubState))
                {
                    this.states_[state.fatherName].defSubState = stateName;
                }
            }
            if (debug_)
            { 
                  Debug.Log("addState:" + stateName + " father:" + state.fatherName);
            }
            state.name = stateName;
            this.states_[stateName] = state;

        }


        public void translation(string name)
            => Enqueue(name, null);

        // Complete the current event and its transition before handling anything
        // posted by an action, over() or start(). The outer call still drains
        // synchronously, including during init and same-state restarts.
        private void Enqueue(string target, FSMEvent evt)
        {
            pending_.Enqueue((target, evt));
            if (dispatching_) return;

            dispatching_ = true;
            try
            {
                while (pending_.Count != 0)
                {
                    var next = pending_.Dequeue();
                    if (next.evt != null)
                        Dispatch(next.evt);
                    else
                        Transition(next.target);
                }
            }
            finally
            {
                // A throwing callback must not leak stale work into the next post.
                pending_.Clear();
                dispatching_ = false;
            }
        }

        private void Transition(string name)
        {

            if (!this.states_.ContainsKey(name))//if no target return!
            {
                return;
            }
            this.lastStateName = currSubState.name;
            StateBase target = this.states_[name];//target state
            while (!string.IsNullOrEmpty(target.defSubState) && this.states_.ContainsKey(target.defSubState))
            {
                target = this.states_[target.defSubState];
            }

            //if current, reset
            if (target == this.currState_[this.currState_.Count - 1])
            {
                target.over();
                target.start();
                return;
            }



            StateBase publicState = null;

            List<StateBase> stateList = new List<StateBase>();

            StateBase tempState = target;
            string fatherName = tempState.fatherName;

            //do loop 
            while (tempState != null)
            {
                //reiterator current list
                for (int i = this.currState_.Count - 1; i >= 0; i--)
                {
                    StateBase state = this.currState_[i] as StateBase;
                    //if has public 
                    if (state == tempState)
                    {
                        publicState = state;
                        break;
                    }
                }

                //end
                if (publicState != null)
                {
                    break;
                }

                //else push state_list
                stateList.Insert(0, tempState);
                //state_list.unshift(temp_state);

                if (fatherName != "")
                {
                    tempState = this.states_[fatherName] as StateBase;
                    fatherName = tempState.fatherName;
                }
                else
                {
                    tempState = null;
                }

            }
            //if no public return
            if (publicState == null)
            {
                return;
            }

            List<StateBase> newCurrState = new List<StateBase>();
            bool under = true;
            //-- 析构状态
            for (int i2 = this.currState_.Count - 1; i2 >= 0; --i2)
            {
                StateBase state2 = this.currState_[i2] as StateBase;
                if (state2 == publicState)
                {
                    under = false;
                }
                if (under)
                {
                    state2.over();
                }
                else
                {
                    newCurrState.Insert(0, state2);
                }

            }


            //-- 构建状态
            for (int i3 = 0; i3 < stateList.Count; ++i3)
            {
                StateBase state3 = stateList[i3] as StateBase;
                state3.start();

                newCurrState.Add(state3);
            }

            this.currState_ = newCurrState;

            //储存当前所有状态名字
            currStatesName = printCurrState();
         

        }

        public StateBase currSubState {
            get => getCurrSubState();
        }
        public StateBase getCurrSubState()
            => this.currState_[this.currState_.Count - 1];
        

        private string[] printCurrState() {
            string[] states = new string[this.currState_.Count];
            for (int i = 0; i < this.currState_.Count; ++i)
            {
                states [i]= this.currState_[i].name;
            }
            return states;
        }

        public StateBase getCurrState(string name)
        {
            for (int i = 0; i < this.currState_.Count; ++i)
            {
                StateBase state = this.currState_[i];
                if (state.name == name)
                {
                    return state;
                }
            }

            return null;

        }

        public void init(string state_name)
            => this.translation(state_name);
        


        public void shutdown()
        {
            for (int i = this.currState_.Count - 1; i >= 0; --i)
            {
                StateBase state = this.currState_[i] as StateBase;
                state.over();
            }
            this.currState_ = null;
        }

        public void post(string msg)
        {
            FSMEvent evt = new FSMEvent();
            evt.msg = msg;
            this.postEvent(evt);
        }

        public void post(string msg, object obj)
         => this.postEvent(new FSMEvent(msg, obj));
       

        public void post(FSMEvent evt)
            => postEvent(evt);
        

        private void postEvent(FSMEvent evt)
            => Enqueue(null, evt);

        private void Dispatch(FSMEvent evt)
        {
           

            for (int i = 0; i < this.currState_.Count; ++i)
            {
                StateBase state = this.currState_[i] as StateBase;
                if (debug_)
                {
                    Debug.Log("msg_post:" + evt.msg  +"#"+ state.name);
                }
                string stateName = state.postEvent(evt);
                if (!string.IsNullOrEmpty(stateName))
                {
                  
                    Transition(stateName);
                    break;
                }
            }
        }

   
    }
}
