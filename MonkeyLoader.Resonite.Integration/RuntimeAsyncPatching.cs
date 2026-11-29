using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace MonkeyLoader.Resonite
{
    /// <summary>
    /// Helpers for patching methods compiled with .NET 11 runtime-async.
    /// </summary>
    /// <remarks>
    /// HarmonyX patches runtime-async methods directly: prefixes and postfixes must be synchronous,
    /// and postfixes run after the original has completed. When a patch needs to await something,
    /// it has to be injected into the method body using <see cref="AwaitBeforeReturn"/> in a transpiler.
    /// </remarks>
    internal static class RuntimeAsyncPatching
    {
        /// <summary>
        /// The <see cref="AsyncHelpers.Await(Task)"/> method used by runtime-async code to await a <see cref="Task"/>.
        /// </summary>
        public static readonly MethodInfo AwaitTaskMethod =
            typeof(AsyncHelpers).GetMethod(nameof(AsyncHelpers.Await), [typeof(Task)])!;

        /// <summary>
        /// Inserts the given instructions, which must leave a <see cref="Task"/> on the stack,
        /// followed by an await of that task in front of every <c>ret</c> of a runtime-async method
        /// that returns a non-generic <see cref="Task"/>.
        /// </summary>
        public static IEnumerable<CodeInstruction> AwaitBeforeReturn(IEnumerable<CodeInstruction> instructions, Func<IEnumerable<CodeInstruction>> createTask)
        {
            foreach (var instruction in instructions)
            {
                if (instruction.opcode == OpCodes.Ret)
                {
                    var injected = createTask().Append(new CodeInstruction(OpCodes.Call, AwaitTaskMethod)).ToArray();

                    // Branches to the ret and exception block ends now have to go to the injected code
                    instruction.MoveLabelsTo(injected[0]);
                    instruction.MoveBlocksTo(injected[0]);

                    foreach (var injectedInstruction in injected)
                        yield return injectedInstruction;
                }

                yield return instruction;
            }
        }

        /// <summary>
        /// Determines whether the given method was compiled with runtime-async.
        /// </summary>
        public static bool IsRuntimeAsync(this MethodBase method)
            => method.MethodImplementationFlags.HasFlag(MethodImplAttributes.Async);
    }
}
