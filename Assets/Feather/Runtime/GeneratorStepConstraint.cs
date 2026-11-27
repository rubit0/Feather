using System;
using Jint;
using Jint.Native;
using Jint.Native.Function;
using Jint.Native.Object;

namespace Feather
{
    internal sealed class GeneratorStepConstraint : Constraint
    {
        private const int MaxStatementsPerStep = 100000;
        private const string GeneratorLimitMessage = "The JavaScript generator did not yield within the statement limit. Use a timed callback for repeating work.";
        private int _remaining = -1;
        private string _limitMessage;

        internal static JsValue Call(Function function, ObjectInstance receiver)
        {
            var constraint = function.Engine.Constraints.Find<GeneratorStepConstraint>();
            var ownsLimit = constraint?.Begin(GeneratorLimitMessage) == true;
            try
            {
                return function.Call(receiver, Array.Empty<JsValue>());
            }
            finally
            {
                if (ownsLimit)
                    constraint.End();
            }
        }

        internal static string Evaluate(Engine engine, Func<string> evaluate)
        {
            var constraint = engine.Constraints.Find<GeneratorStepConstraint>();
            var ownsLimit = constraint.Begin("The REPL command exceeded the JavaScript statement limit.");
            try
            {
                return evaluate();
            }
            finally
            {
                if (ownsLimit)
                    constraint.End();
            }
        }

        private bool Begin(string limitMessage)
        {
            if (_remaining >= 0)
                return false;
            _remaining = MaxStatementsPerStep;
            _limitMessage = limitMessage;
            return true;
        }

        private void End()
        {
            _remaining = -1;
            _limitMessage = null;
        }

        public override void Check()
        {
            if (_remaining == 0)
                throw new TimeoutException(_limitMessage);
            if (_remaining > 0)
                _remaining--;
        }

        public override void Reset()
        {
            // A nested Jint call shares the enclosing operation's statement limit.
        }
    }
}
