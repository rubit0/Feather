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
        private int _remaining = -1;

        internal static JsValue Call(Function function, ObjectInstance receiver)
        {
            var constraint = function.Engine.Constraints.Find<GeneratorStepConstraint>();
            if (constraint == null || constraint._remaining >= 0)
                return function.Call(receiver, Array.Empty<JsValue>());

            constraint._remaining = MaxStatementsPerStep;
            try
            {
                return function.Call(receiver, Array.Empty<JsValue>());
            }
            finally
            {
                constraint._remaining = -1;
            }
        }

        public override void Check()
        {
            if (_remaining == 0)
                throw new TimeoutException("The JavaScript generator did not yield within the statement limit. Use a timed callback for repeating work.");
            if (_remaining > 0)
                _remaining--;
        }

        public override void Reset()
        {
            // A nested Jint call must share the outer generator step's limit.
        }
    }
}
