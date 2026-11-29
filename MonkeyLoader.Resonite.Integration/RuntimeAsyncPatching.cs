using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading.Tasks;

namespace MonkeyLoader.Resonite
{
    /// <summary>
    /// Helpers for patching methods compiled with .NET 11 runtime-async.
    /// </summary>
    /// <remarks>
    /// Runtime-async methods carry the await logic in their own body instead of a state machine.
    /// HarmonyX patches them directly: prefixes and postfixes must be synchronous,
    /// postfixes run after the original has completed and see the awaited value as <c>__result</c>.<br/>
    /// When a patch needs to await something itself, it has to be injected into the
    /// method body using <see cref="AwaitBeforeReturn"/> in a transpiler.
    /// </remarks>
    internal static class RuntimeAsyncPatching
    {
        // MethodImplAttributes.Async - not available as a named member in all reference assemblies
        private const MethodImplAttributes AsyncImplFlag = (MethodImplAttributes)0x2000;

        private static readonly Lazy<MethodInfo> _awaitTask = new(() =>
        {
            var asyncHelpers = Type.GetType("System.Runtime.CompilerServices.AsyncHelpers", true)!;

            return asyncHelpers.GetMethod("Await", BindingFlags.Public | BindingFlags.Static, null, [typeof(Task)], null)
                ?? throw new MissingMethodException(asyncHelpers.FullName, "Await(Task)");
        });

        /// <summary>
        /// Gets the <c>AsyncHelpers.Await(Task)</c> method used by runtime-async code to await a <see cref="Task"/>.
        /// </summary>
        public static MethodInfo AwaitTaskMethod => _awaitTask.Value;

        /// <summary>
        /// Inserts the given instructions, which must leave a <see cref="Task"/> on the stack,
        /// followed by an await of that task in front of every <c>ret</c> of a runtime-async method
        /// whose awaited result is <see langword="void"/> (it returns a non-generic <see cref="Task"/>).
        /// </summary>
        /// <param name="instructions">The instructions of the runtime-async method.</param>
        /// <param name="createTask">Creates the instructions that leave the task to await on the stack.</param>
        /// <returns>The modified instructions.</returns>
        public static IEnumerable<CodeInstruction> AwaitBeforeReturn(IEnumerable<CodeInstruction> instructions, Func<IEnumerable<CodeInstruction>> createTask)
        {
            foreach (var instruction in instructions)
            {
                if (instruction.opcode != OpCodes.Ret)
                {
                    yield return instruction;
                    continue;
                }

                var injected = createTask()
                    .Append(new CodeInstruction(OpCodes.Call, AwaitTaskMethod))
                    .ToArray();

                // Branches to the ret and exception block ends now have to go to the injected code
                instruction.MoveLabelsTo(injected[0]);
                instruction.MoveBlocksTo(injected[0]);

                foreach (var injectedInstruction in injected)
                    yield return injectedInstruction;

                yield return instruction;
            }
        }

        /// <summary>
        /// Determines whether the given method was compiled with runtime-async,
        /// i.e. awaits inline instead of using a state machine.
        /// </summary>
        /// <param name="method">The method to check.</param>
        /// <returns><see langword="true"/> if the method is runtime-async; otherwise, <see langword="false"/>.</returns>
        public static bool IsRuntimeAsync(this MethodBase method)
            => (method.MethodImplementationFlags & AsyncImplFlag) != 0;
    }
}
