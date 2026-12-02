using HarmonyLib;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

namespace MonkeyLoader.Resonite
{
    /// <summary>
    /// Contains extension methods to help with patching methods compiled with .NET 11's runtime-async feature.
    /// </summary>
    public static class RuntimeAsyncTools
    {
        /// <summary>
        /// Gets the type of the <see cref="AsyncHelpers"/> class used by runtime-async code.
        /// </summary>
        public static Type AsyncHelpersType { get; } = typeof(AsyncHelpers);

        /// <summary>
        /// Gets the <see cref="AsyncHelpers.Await(ConfiguredTaskAwaitable)"/> method used by
        /// runtime-async code to await a <see cref="Task.ConfigureAwait(bool)">configured</see> <see cref="Task"/>.
        /// </summary>
        public static MethodInfo AwaitConfiguredTaskMethod { get; }

        /// <summary>
        /// Gets the <see cref="AsyncHelpers.Await{T}(ConfiguredTaskAwaitable{T})"/> method used by
        /// runtime-async code to await a <see cref="Task{TResult}.ConfigureAwait(bool)">configured</see> <see cref="Task{TResult}"/>.
        /// </summary>
        public static MethodInfo AwaitConfiguredTaskWithResultMethod { get; }

        /// <summary>
        /// Gets the <see cref="AsyncHelpers.Await(ConfiguredValueTaskAwaitable)"/> method used by
        /// runtime-async code to await a <see cref="ValueTask.ConfigureAwait(bool)">configured</see> <see cref="ValueTask"/>.
        /// </summary>
        public static MethodInfo AwaitConfiguredValueTaskMethod { get; }

        /// <summary>
        /// Gets the <see cref="AsyncHelpers.Await{T}(ConfiguredValueTaskAwaitable{T})"/> method used by
        /// runtime-async code to await a <see cref="ValueTask{TResult}.ConfigureAwait(bool)">configured</see> <see cref="ValueTask{TResult}"/>.
        /// </summary>
        public static MethodInfo AwaitConfiguredValueTaskWithResultMethod { get; }

        /// <summary>
        /// Gets the <see cref="AsyncHelpers.Await(Task)"/> method used by
        /// runtime-async code to await a <see cref="Task"/>.
        /// </summary>
        public static MethodInfo AwaitTaskMethod { get; }

        /// <summary>
        /// Gets the <see cref="AsyncHelpers.Await{T}(Task{T})"/> method used by
        /// runtime-async code to await a <see cref="Task{TResult}"/>.
        /// </summary>
        public static MethodInfo AwaitTaskWithResultMethod { get; }

        /// <summary>
        /// Gets the <see cref="AsyncHelpers.Await(ValueTask)"/> method used by
        /// runtime-async code to await a <see cref="ValueTask"/>.
        /// </summary>
        public static MethodInfo AwaitValueTaskMethod { get; }

        /// <summary>
        /// Gets the <see cref="AsyncHelpers.Await{T}(ValueTask{T})"/> method used by
        /// runtime-async code to await a <see cref="ValueTask{TResult}"/>.
        /// </summary>
        public static MethodInfo AwaitValueTaskWithResultMethod { get; }

        /// <summary>
        /// Gets the type of <see cref="Task.ConfigureAwait(bool)">configured</see> <see cref="Task"/>s.
        /// </summary>
        public static Type ConfiguredTaskType { get; } = typeof(ConfiguredTaskAwaitable);

        /// <summary>
        /// Gets the type of <see cref="Task{TResult}.ConfigureAwait(bool)">configured</see> <see cref="Task{TResult}"/>s.
        /// </summary>
        public static Type ConfiguredTaskWithResultType { get; } = typeof(ConfiguredTaskAwaitable<>);

        /// <summary>
        /// Gets the type of <see cref="ValueTask.ConfigureAwait(bool)">configured</see> <see cref="ValueTask"/>s.
        /// </summary>
        public static Type ConfiguredValueTaskType { get; } = typeof(ConfiguredValueTaskAwaitable);

        /// <summary>
        /// Gets the type of <see cref="ValueTask{TResult}.ConfigureAwait(bool)">configured</see> <see cref="ValueTask{TResult}"/>.
        /// </summary>
        public static Type ConfiguredValueTaskWithResultType { get; } = typeof(ConfiguredValueTaskAwaitable<>);

        /// <summary>
        /// Gets the type of <see cref="Task"/>s.
        /// </summary>
        public static Type TaskType { get; } = typeof(Task);

        /// <summary>
        /// Gets the type of <see cref="Task{TResult}"/>.
        /// </summary>
        public static Type TaskWithResultType { get; } = typeof(Task<>);

        /// <summary>
        /// Gets the type of <see cref="ValueTask"/>s.
        /// </summary>
        public static Type ValueTaskType { get; } = typeof(ValueTask);

        /// <summary>
        /// Gets the type of <see cref="ValueTask{TResult}"/>s.
        /// </summary>
        public static Type ValueTaskWithResultType { get; } = typeof(ValueTask<>);

        static RuntimeAsyncTools()
        {
            const string Await = nameof(AsyncHelpers.Await);

            AwaitTaskMethod = AccessTools.Method(AsyncHelpersType, Await, [TaskType]);
            AwaitTaskWithResultMethod = AccessTools.FirstMethod(AsyncHelpersType,
                method => method.Name is Await && method.IsGenericMethodDefinition
                    && method.GetParameters() is { Length: 1 } parameters && parameters[0].ParameterType == TaskWithResultType);

            AwaitValueTaskMethod = AccessTools.Method(AsyncHelpersType, Await, [ValueTaskType]);
            AwaitValueTaskWithResultMethod = AccessTools.FirstMethod(AsyncHelpersType,
                method => method.Name is Await && method.IsGenericMethodDefinition
                    && method.GetParameters() is { Length: 1 } parameters && parameters[0].ParameterType == ValueTaskWithResultType);

            AwaitConfiguredTaskMethod = AccessTools.Method(AsyncHelpersType, Await, [ConfiguredTaskType]);
            AwaitConfiguredTaskWithResultMethod = AccessTools.FirstMethod(AsyncHelpersType,
                method => method.Name is Await && method.IsGenericMethodDefinition
                    && method.GetParameters() is { Length: 1 } parameters && parameters[0].ParameterType == ConfiguredTaskWithResultType);

            AwaitConfiguredValueTaskMethod = AccessTools.Method(AsyncHelpersType, Await, [ConfiguredValueTaskType]);
            AwaitConfiguredValueTaskWithResultMethod = AccessTools.FirstMethod(AsyncHelpersType,
                method => method.Name is Await && method.IsGenericMethodDefinition
                    && method.GetParameters() is { Length: 1 } parameters && parameters[0].ParameterType == ConfiguredValueTaskWithResultType);
        }

        /// <summary>
        /// Inserts the given instructions setting up a task and a call to the method awaiting it at the start of this sequence.
        /// </summary>
        /// <remarks>
        /// This method is used by the more concrete methods without the <paramref name="awaitMethod"/> parameter,
        /// but was made available for flexibility.
        /// </remarks>
        /// <param name="instructions">The instructions to insert awaited task into.</param>
        /// <param name="awaitMethod">The method to call to await the task set up by the instructions.</param>
        /// <param name="setUpTask">A sequence of instructions used to set up the task.</param>
        /// <returns>A new sequence of instructions with the inserted awaited task.</returns>
        /// <exception cref="InvalidOperationException">When <paramref name="setUpTask"/> yields an empty sequence.</exception>
        public static IEnumerable<CodeInstruction> AwaitAtStart(
            this IEnumerable<CodeInstruction> instructions, MethodInfo awaitMethod, params IEnumerable<CodeInstruction> setUpTask)
        {
            var injected = setUpTask.ToArray();

            if (injected.Length is 0)
                throw new InvalidOperationException("Task Setup must always have instructions!");

            foreach (var injectedInstruction in injected)
                yield return injectedInstruction;

            yield return new CodeInstruction(OpCodes.Call, awaitMethod);

            foreach (var instruction in instructions)
                yield return instruction;
        }

        /// <summary>
        /// Inserts instructions to call the given task and await it at the start of this sequence.
        /// </summary>
        /// <param name="instructions">The instructions to insert awaited task into.</param>
        /// <param name="task">The task to be called. Must be static and not an open generic.</param>
        /// <returns>A new sequence of instructions with the inserted awaited task.</returns>
        /// <exception cref="ArgumentException">When the <paramref name="task"/> is invalid.</exception>
        public static IEnumerable<CodeInstruction> AwaitAtStart(this IEnumerable<CodeInstruction> instructions, Func<Task> task)
            => instructions.AwaitAtStart(task.Method);

        /// <inheritdoc cref="AwaitAtStart(IEnumerable{CodeInstruction}, Func{Task})"/>
        public static IEnumerable<CodeInstruction> AwaitAtStart<T>(this IEnumerable<CodeInstruction> instructions, Func<Task<T>> task)
            => instructions.AwaitAtStart(task.Method);

        /// <inheritdoc cref="AwaitAtStart(IEnumerable{CodeInstruction}, Func{Task})"/>
        public static IEnumerable<CodeInstruction> AwaitAtStart(this IEnumerable<CodeInstruction> instructions, Func<ConfiguredTaskAwaitable> task)
            => instructions.AwaitAtStart(task.Method);

        /// <inheritdoc cref="AwaitAtStart(IEnumerable{CodeInstruction}, Func{Task})"/>
        public static IEnumerable<CodeInstruction> AwaitAtStart<T>(this IEnumerable<CodeInstruction> instructions, Func<ConfiguredTaskAwaitable<T>> task)
            => instructions.AwaitAtStart(task.Method);

        /// <inheritdoc cref="AwaitAtStart(IEnumerable{CodeInstruction}, Func{Task})"/>
        public static IEnumerable<CodeInstruction> AwaitAtStart(this IEnumerable<CodeInstruction> instructions, Func<ValueTask> task)
            => instructions.AwaitAtStart(task.Method);

        /// <inheritdoc cref="AwaitAtStart(IEnumerable{CodeInstruction}, Func{Task})"/>
        public static IEnumerable<CodeInstruction> AwaitAtStart<T>(this IEnumerable<CodeInstruction> instructions, Func<ValueTask<T>> task)
            => instructions.AwaitAtStart(task.Method);

        /// <inheritdoc cref="AwaitAtStart(IEnumerable{CodeInstruction}, Func{Task})"/>
        public static IEnumerable<CodeInstruction> AwaitAtStart(this IEnumerable<CodeInstruction> instructions, Func<ConfiguredValueTaskAwaitable> task)
            => instructions.AwaitAtStart(task.Method);

        /// <inheritdoc cref="AwaitAtStart(IEnumerable{CodeInstruction}, Func{Task})"/>
        public static IEnumerable<CodeInstruction> AwaitAtStart<T>(this IEnumerable<CodeInstruction> instructions, Func<ConfiguredValueTaskAwaitable<T>> task)
            => instructions.AwaitAtStart(task.Method);

        /// <summary>
        /// Inserts instructions to call the given task method and await it at the start of this sequence.
        /// </summary>
        /// <param name="instructions">The instructions to insert awaited task into.</param>
        /// <param name="taskMethod">The task method to be called. Must be static, not an open generic, and return a supported task type (see concrete methods).</param>
        /// <returns>A new sequence of instructions with the inserted awaited task.</returns>
        /// <exception cref="ArgumentException">When the <paramref name="taskMethod"/> is invalid.</exception>
        public static IEnumerable<CodeInstruction> AwaitAtStart(this IEnumerable<CodeInstruction> instructions, MethodInfo taskMethod)
        {
            if (!taskMethod.IsStatic)
                throw new ArgumentException("Method must be static!", nameof(taskMethod));

            if (taskMethod.IsGenericMethodDefinition)
                throw new ArgumentException("Method must not have open generic parameters!", nameof(taskMethod));

            var returnType = taskMethod.ReturnType;
            var taskCallInstructions = new[] { new CodeInstruction(OpCodes.Call, taskMethod) };

            if (returnType.IsGenericType)
            {
                returnType = taskMethod.ReturnType.GetGenericTypeDefinition();

                if (returnType == TaskWithResultType)
                    return instructions.AwaitTaskWithResultAtStart(taskCallInstructions);
                else if (returnType == ConfiguredTaskWithResultType)
                    return instructions.AwaitConfiguredTaskWithResultAtStart(taskCallInstructions);
                else if (returnType == ValueTaskWithResultType)
                    return instructions.AwaitValueTaskWithResultAtStart(taskCallInstructions);
                else if (returnType == ConfiguredValueTaskWithResultType)
                    return instructions.AwaitConfiguredValueTaskWithResultAtStart(taskCallInstructions);
            }
            else
            {
                if (returnType == TaskType)
                    return instructions.AwaitTaskAtStart(taskCallInstructions);
                else if (returnType == ConfiguredTaskType)
                    return instructions.AwaitConfiguredTaskAtStart(taskCallInstructions);
                else if (returnType == ValueTaskType)
                    return instructions.AwaitValueTaskAtStart(taskCallInstructions);
                else if (returnType == ConfiguredValueTaskType)
                    return instructions.AwaitConfiguredValueTaskAtStart(taskCallInstructions);
            }

            throw new ArgumentException($"Method return type {returnType.CompactDescription()} is not a known Task type!", nameof(taskMethod));
        }

        /// <summary>
        /// Inserts the given instructions setting up a task and a call to the method awaiting it in front of every return instruction in this sequence.
        /// </summary>
        /// <remarks>
        /// This method is used by the more concrete methods without the <paramref name="awaitMethod"/> parameter,
        /// but was made available for flexibility.
        /// </remarks>
        /// <param name="instructions">The instructions to insert the awaited tasks into.</param>
        /// <param name="awaitMethod">The method to call to await the task set up by the instructions.</param>
        /// <param name="setUpTask">A sequence of instructions used to set up the task. Evaluated once per return instruction.</param>
        /// <returns>A new sequence of instructions with the inserted awaited tasks.</returns>
        /// <exception cref="InvalidOperationException">When <paramref name="setUpTask"/> yields an empty sequence.</exception>
        public static IEnumerable<CodeInstruction> AwaitBeforeReturn(
            this IEnumerable<CodeInstruction> instructions, MethodInfo awaitMethod, params IEnumerable<CodeInstruction> setUpTask)
        {
            foreach (var instruction in instructions)
            {
                if (instruction.opcode == OpCodes.Ret)
                {
                    var injected = setUpTask.ToArray();

                    if (injected.Length is 0)
                        throw new InvalidOperationException("Task Setup must always have instructions!");

                    // Branches pointing to the return statement and ends of exception blocks now have to target the code injected before them.
                    // Otherwise, those paths would skip over the injections.
                    instruction.MoveLabelsTo(injected[0]);
                    instruction.MoveBlocksTo(injected[0]);

                    foreach (var injectedInstruction in injected)
                        yield return injectedInstruction;

                    yield return new CodeInstruction(OpCodes.Call, awaitMethod);
                }

                yield return instruction;
            }
        }

        /// <summary>
        /// Inserts instructions to call the given task and await it in front of every return instruction in this sequence.
        /// </summary>
        /// <param name="instructions">The instructions to insert the awaited tasks into.</param>
        /// <param name="task">The task to be called. Must be static and not an open generic.</param>
        /// <returns>A new sequence of instructions with the inserted awaited tasks.</returns>
        /// <exception cref="ArgumentException">When the <paramref name="task"/> is invalid.</exception>
        public static IEnumerable<CodeInstruction> AwaitBeforeReturn(this IEnumerable<CodeInstruction> instructions, Func<Task> task)
            => instructions.AwaitBeforeReturn(task.Method);

        /// <inheritdoc cref="AwaitBeforeReturn(IEnumerable{CodeInstruction}, Func{Task})"/>
        public static IEnumerable<CodeInstruction> AwaitBeforeReturn<T>(this IEnumerable<CodeInstruction> instructions, Func<Task<T>> task)
            => instructions.AwaitBeforeReturn(task.Method);

        /// <inheritdoc cref="AwaitBeforeReturn(IEnumerable{CodeInstruction}, Func{Task})"/>
        public static IEnumerable<CodeInstruction> AwaitBeforeReturn(this IEnumerable<CodeInstruction> instructions, Func<ConfiguredTaskAwaitable> task)
            => instructions.AwaitBeforeReturn(task.Method);

        /// <inheritdoc cref="AwaitBeforeReturn(IEnumerable{CodeInstruction}, Func{Task})"/>
        public static IEnumerable<CodeInstruction> AwaitBeforeReturn<T>(this IEnumerable<CodeInstruction> instructions, Func<ConfiguredTaskAwaitable<T>> task)
            => instructions.AwaitBeforeReturn(task.Method);

        /// <inheritdoc cref="AwaitBeforeReturn(IEnumerable{CodeInstruction}, Func{Task})"/>
        public static IEnumerable<CodeInstruction> AwaitBeforeReturn(this IEnumerable<CodeInstruction> instructions, Func<ValueTask> task)
            => instructions.AwaitBeforeReturn(task.Method);

        /// <inheritdoc cref="AwaitBeforeReturn(IEnumerable{CodeInstruction}, Func{Task})"/>
        public static IEnumerable<CodeInstruction> AwaitBeforeReturn<T>(this IEnumerable<CodeInstruction> instructions, Func<ValueTask<T>> task)
            => instructions.AwaitBeforeReturn(task.Method);

        /// <inheritdoc cref="AwaitBeforeReturn(IEnumerable{CodeInstruction}, Func{Task})"/>
        public static IEnumerable<CodeInstruction> AwaitBeforeReturn(this IEnumerable<CodeInstruction> instructions, Func<ConfiguredValueTaskAwaitable> task)
            => instructions.AwaitBeforeReturn(task.Method);

        /// <inheritdoc cref="AwaitBeforeReturn(IEnumerable{CodeInstruction}, Func{Task})"/>
        public static IEnumerable<CodeInstruction> AwaitBeforeReturn<T>(this IEnumerable<CodeInstruction> instructions, Func<ConfiguredValueTaskAwaitable<T>> task)
            => instructions.AwaitBeforeReturn(task.Method);

        /// <summary>
        /// Inserts instructions to call the given task method and await it in front of every return instruction in this sequence.
        /// </summary>
        /// <param name="instructions">The instructions to insert the awaited tasks into.</param>
        /// <param name="taskMethod">The task method to be called. Must be static, not an open generic, and return a supported task type (see concrete methods).</param>
        /// <returns>A new sequence of instructions with the inserted awaited tasks.</returns>
        /// <exception cref="ArgumentException">When the <paramref name="taskMethod"/> is invalid.</exception>
        public static IEnumerable<CodeInstruction> AwaitBeforeReturn(this IEnumerable<CodeInstruction> instructions, MethodInfo taskMethod)
        {
            if (!taskMethod.IsStatic)
                throw new ArgumentException("Method must be static!", nameof(taskMethod));

            if (taskMethod.IsGenericMethodDefinition)
                throw new ArgumentException("Method must not have open generic parameters!", nameof(taskMethod));

            var returnType = taskMethod.ReturnType;
            var taskCallInstructions = new[] { new CodeInstruction(OpCodes.Call, taskMethod) };

            if (returnType.IsGenericType)
            {
                returnType = taskMethod.ReturnType.GetGenericTypeDefinition();

                if (returnType == TaskWithResultType)
                    return instructions.AwaitTaskWithResultBeforeReturn(taskCallInstructions);
                else if (returnType == ConfiguredTaskWithResultType)
                    return instructions.AwaitConfiguredTaskWithResultBeforeReturn(taskCallInstructions);
                else if (returnType == ValueTaskWithResultType)
                    return instructions.AwaitValueTaskWithResultBeforeReturn(taskCallInstructions);
                else if (returnType == ConfiguredValueTaskWithResultType)
                    return instructions.AwaitConfiguredValueTaskWithResultBeforeReturn(taskCallInstructions);
            }
            else
            {
                if (returnType == TaskType)
                    return instructions.AwaitTaskBeforeReturn(taskCallInstructions);
                else if (returnType == ConfiguredTaskType)
                    return instructions.AwaitConfiguredTaskBeforeReturn(taskCallInstructions);
                else if (returnType == ValueTaskType)
                    return instructions.AwaitValueTaskBeforeReturn(taskCallInstructions);
                else if (returnType == ConfiguredValueTaskType)
                    return instructions.AwaitConfiguredValueTaskBeforeReturn(taskCallInstructions);
            }

            throw new ArgumentException($"Method return type {returnType.CompactDescription()} is not a known Task type!", nameof(taskMethod));
        }

        /// <summary>
        /// Inserts the given instructions setting up a <see cref="ConfiguredTaskAwaitable"/> and awaiting it at the start of this sequence.
        /// </summary>
        /// <inheritdoc cref="AwaitAtStart(IEnumerable{CodeInstruction}, MethodInfo, IEnumerable{CodeInstruction})"/>
        public static IEnumerable<CodeInstruction> AwaitConfiguredTaskAtStart(this IEnumerable<CodeInstruction> instructions, params IEnumerable<CodeInstruction> setUpTask)
            => instructions.AwaitAtStart(AwaitConfiguredTaskMethod, setUpTask);

        /// <summary>
        /// Inserts the given instructions setting up a <see cref="ConfiguredTaskAwaitable"/> and awaiting it in front of every return instruction in this sequence.
        /// </summary>
        /// <inheritdoc cref="AwaitBeforeReturn(IEnumerable{CodeInstruction}, MethodInfo, IEnumerable{CodeInstruction})"/>
        public static IEnumerable<CodeInstruction> AwaitConfiguredTaskBeforeReturn(this IEnumerable<CodeInstruction> instructions, params IEnumerable<CodeInstruction> setUpTask)
            => instructions.AwaitBeforeReturn(AwaitConfiguredTaskMethod, setUpTask);

        /// <summary>
        /// Inserts the given instructions setting up a <see cref="ConfiguredTaskAwaitable{TResult}"/> and awaiting it at the start of this sequence.
        /// </summary>
        /// <inheritdoc cref="AwaitAtStart(IEnumerable{CodeInstruction}, MethodInfo, IEnumerable{CodeInstruction})"/>
        public static IEnumerable<CodeInstruction> AwaitConfiguredTaskWithResultAtStart(this IEnumerable<CodeInstruction> instructions, params IEnumerable<CodeInstruction> setUpTask)
            => instructions.AwaitAtStart(AwaitConfiguredTaskWithResultMethod, setUpTask);

        /// <summary>
        /// Inserts the given instructions setting up a <see cref="ConfiguredTaskAwaitable{TResult}"/> and awaiting it in front of every return instruction in this sequence.
        /// </summary>
        /// <inheritdoc cref="AwaitBeforeReturn(IEnumerable{CodeInstruction}, MethodInfo, IEnumerable{CodeInstruction})"/>
        public static IEnumerable<CodeInstruction> AwaitConfiguredTaskWithResultBeforeReturn(this IEnumerable<CodeInstruction> instructions, params IEnumerable<CodeInstruction> setUpTask)
            => instructions.AwaitBeforeReturn(AwaitConfiguredTaskWithResultMethod, setUpTask);

        /// <summary>
        /// Inserts the given instructions setting up a <see cref="ConfiguredValueTaskAwaitable"/> and awaiting it at the start of this sequence.
        /// </summary>
        /// <inheritdoc cref="AwaitAtStart(IEnumerable{CodeInstruction}, MethodInfo, IEnumerable{CodeInstruction})"/>
        public static IEnumerable<CodeInstruction> AwaitConfiguredValueTaskAtStart(this IEnumerable<CodeInstruction> instructions, params IEnumerable<CodeInstruction> setUpTask)
            => instructions.AwaitAtStart(AwaitConfiguredValueTaskMethod, setUpTask);

        /// <summary>
        /// Inserts the given instructions setting up a <see cref="ConfiguredValueTaskAwaitable"/> and awaiting it in front of every return instruction in this sequence.
        /// </summary>
        /// <inheritdoc cref="AwaitBeforeReturn(IEnumerable{CodeInstruction}, MethodInfo, IEnumerable{CodeInstruction})"/>
        public static IEnumerable<CodeInstruction> AwaitConfiguredValueTaskBeforeReturn(this IEnumerable<CodeInstruction> instructions, params IEnumerable<CodeInstruction> setUpTask)
            => instructions.AwaitBeforeReturn(AwaitConfiguredValueTaskMethod, setUpTask);

        /// <summary>
        /// Inserts the given instructions setting up a <see cref="ConfiguredValueTaskAwaitable{TResult}"/> and awaiting it at the start of this sequence.
        /// </summary>
        /// <inheritdoc cref="AwaitAtStart(IEnumerable{CodeInstruction}, MethodInfo, IEnumerable{CodeInstruction})"/>
        public static IEnumerable<CodeInstruction> AwaitConfiguredValueTaskWithResultAtStart(this IEnumerable<CodeInstruction> instructions, params IEnumerable<CodeInstruction> setUpTask)
            => instructions.AwaitAtStart(AwaitConfiguredValueTaskWithResultMethod, setUpTask);

        /// <summary>
        /// Inserts the given instructions setting up a <see cref="ConfiguredValueTaskAwaitable{TResult}"/> and awaiting it in front of every return instruction in this sequence.
        /// </summary>
        /// <inheritdoc cref="AwaitBeforeReturn(IEnumerable{CodeInstruction}, MethodInfo, IEnumerable{CodeInstruction})"/>
        public static IEnumerable<CodeInstruction> AwaitConfiguredValueTaskWithResultBeforeReturn(this IEnumerable<CodeInstruction> instructions, params IEnumerable<CodeInstruction> setUpTask)
            => instructions.AwaitBeforeReturn(AwaitConfiguredValueTaskWithResultMethod, setUpTask);

        /// <summary>
        /// Inserts the given instructions setting up a <see cref="Task"/> and awaiting it at the start of this sequence.
        /// </summary>
        /// <inheritdoc cref="AwaitAtStart(IEnumerable{CodeInstruction}, MethodInfo, IEnumerable{CodeInstruction})"/>
        public static IEnumerable<CodeInstruction> AwaitTaskAtStart(this IEnumerable<CodeInstruction> instructions, params IEnumerable<CodeInstruction> setUpTask)
            => instructions.AwaitAtStart(AwaitTaskMethod, setUpTask);

        /// <summary>
        /// Inserts the given instructions setting up a <see cref="Task"/> and awaiting it in front of every return instruction in this sequence.
        /// </summary>
        /// <inheritdoc cref="AwaitBeforeReturn(IEnumerable{CodeInstruction}, MethodInfo, IEnumerable{CodeInstruction})"/>
        public static IEnumerable<CodeInstruction> AwaitTaskBeforeReturn(this IEnumerable<CodeInstruction> instructions, params IEnumerable<CodeInstruction> setUpTask)
            => instructions.AwaitBeforeReturn(AwaitTaskMethod, setUpTask);

        /// <summary>
        /// Inserts the given instructions setting up a <see cref="Task{TResult}"/> and awaiting it at the start of this sequence.
        /// </summary>
        /// <inheritdoc cref="AwaitAtStart(IEnumerable{CodeInstruction}, MethodInfo, IEnumerable{CodeInstruction})"/>
        public static IEnumerable<CodeInstruction> AwaitTaskWithResultAtStart(this IEnumerable<CodeInstruction> instructions, params IEnumerable<CodeInstruction> setUpTask)
            => instructions.AwaitAtStart(AwaitTaskWithResultMethod, setUpTask);

        /// <summary>
        /// Inserts the given instructions setting up a <see cref="Task{TResult}"/> and awaiting it in front of every return instruction in this sequence.
        /// </summary>
        /// <inheritdoc cref="AwaitBeforeReturn(IEnumerable{CodeInstruction}, MethodInfo, IEnumerable{CodeInstruction})"/>
        public static IEnumerable<CodeInstruction> AwaitTaskWithResultBeforeReturn(this IEnumerable<CodeInstruction> instructions, params IEnumerable<CodeInstruction> setUpTask)
            => instructions.AwaitBeforeReturn(AwaitTaskWithResultMethod, setUpTask);

        /// <summary>
        /// Inserts the given instructions setting up a <see cref="ValueTask"/> and awaiting it at the start of this sequence.
        /// </summary>
        /// <inheritdoc cref="AwaitAtStart(IEnumerable{CodeInstruction}, MethodInfo, IEnumerable{CodeInstruction})"/>
        public static IEnumerable<CodeInstruction> AwaitValueTaskAtStart(this IEnumerable<CodeInstruction> instructions, params IEnumerable<CodeInstruction> setUpTask)
            => instructions.AwaitAtStart(AwaitValueTaskMethod, setUpTask);

        /// <summary>
        /// Inserts the given instructions setting up a <see cref="ValueTask"/> and awaiting it in front of every return instruction in this sequence.
        /// </summary>
        /// <inheritdoc cref="AwaitBeforeReturn(IEnumerable{CodeInstruction}, MethodInfo, IEnumerable{CodeInstruction})"/>
        public static IEnumerable<CodeInstruction> AwaitValueTaskBeforeReturn(this IEnumerable<CodeInstruction> instructions, params IEnumerable<CodeInstruction> setUpTask)
            => instructions.AwaitBeforeReturn(AwaitValueTaskMethod, setUpTask);

        /// <summary>
        /// Inserts the given instructions setting up a <see cref="ValueTask{TResult}"/> and awaiting it at the start of this sequence.
        /// </summary>
        /// <inheritdoc cref="AwaitAtStart(IEnumerable{CodeInstruction}, MethodInfo, IEnumerable{CodeInstruction})"/>
        public static IEnumerable<CodeInstruction> AwaitValueTaskWithResultAtStart(this IEnumerable<CodeInstruction> instructions, params IEnumerable<CodeInstruction> setUpTask)
            => instructions.AwaitAtStart(AwaitValueTaskWithResultMethod, setUpTask);

        /// <summary>
        /// Inserts the given instructions setting up a <see cref="ValueTask{TResult}"/> and awaiting it in front of every return instruction in this sequence.
        /// </summary>
        /// <inheritdoc cref="AwaitBeforeReturn(IEnumerable{CodeInstruction}, MethodInfo, IEnumerable{CodeInstruction})"/>
        public static IEnumerable<CodeInstruction> AwaitValueTaskWithResultBeforeReturn(this IEnumerable<CodeInstruction> instructions, params IEnumerable<CodeInstruction> setUpTask)
            => instructions.AwaitBeforeReturn(AwaitValueTaskWithResultMethod, setUpTask);

        /// <summary>
        /// Determines whether this method is an async method that was compiled with the runtime-async feature.
        /// </summary>
        /// <remarks>
        /// This method returning <see langword="false"/> does not guarantee that the method has
        /// a state machine with a <c><see cref="AccessTools.AsyncMoveNext(MethodBase)">MoveNext</see>()</c> method.
        /// </remarks>
        /// <returns><see langword="true"/> if this method is async and was compiled with runtime-async enabled; otherwise, <see langword="false"/>.</returns>
        public static bool IsRuntimeAsync(this MethodBase method)
            => method.MethodImplementationFlags.HasFlag(MethodImplAttributes.Async);

        // Todo: Add versions supplying the instance too
    }
}