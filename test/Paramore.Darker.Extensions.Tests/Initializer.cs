#region Licence

/* The MIT License (MIT)
Copyright © 2026 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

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
THE SOFTWARE. */

#endregion

using System;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Paramore.Darker.Extensions.Tests.TestDoubles;
using Paramore.Darker.Logging;
using Paramore.Darker.Logging.Handlers;

namespace Paramore.Darker.Extensions.Tests
{
    /// <summary>
    /// Pins <see cref="ApplicationLogging.LoggerFactory"/> to <see cref="Factory"/> once, at module load,
    /// then pre-binds the closed types whose static-logger output a test asserts on, so each binds to
    /// <see cref="Factory"/> before any test can re-point the global.
    /// <para>
    /// In a project where anything can re-point the global, any closed type whose static-logger output a test asserts on is pre-bound in that project's <c>Initializer</c>.
    /// </para>
    /// <para>
    /// Pre-bound types, and the test file that asserts on each:
    /// <list type="bullet">
    /// <item><description><c>PipelineBuilder&lt;ThrowingDisposeDependencyResult&gt;</c>: <c>When_a_scoped_service_throws_on_dispose_inside_the_per_query_scope_…</c></description></item>
    /// <item><description><c>PipelineBuilder&lt;AsyncOnlyDisposableResult&gt;</c>: <c>When_execute_tears_down_a_scope_holding_an_IAsyncDisposable_only_service_…</c></description></item>
    /// <item><description><c>PipelineBuilder&lt;AsyncTeardownResult&gt;</c>: <c>When_execute_async_completes_with_an_IAsyncDisposable_only_service_…</c> (asserts that no Error was logged)</description></item>
    /// <item><description><c>PipelineBuilder&lt;AsyncTeardownStreamItem&gt;</c>: the same file, stream case</description></item>
    /// <item><description><c>PipelineBuilder&lt;FaultingAsyncDisposeResult&gt;</c>: <c>When_a_scoped_service_faults_in_dispose_async_on_execute_async_…</c></description></item>
    /// <item><description><c>PipelineBuilder&lt;FaultingAsyncDisposeStreamItem&gt;</c>: the same file, stream case</description></item>
    /// <item><description><c>QueryLoggingDecorator&lt;IQuery&lt;ExtensionsLoggingTestQuery.Result&gt;, ExtensionsLoggingTestQuery.Result&gt;</c>: <c>When_AddJsonQueryLogging_called_should_configure_json_options</c>. The query argument is <c>IQuery&lt;TResult&gt;</c>, not the concrete query, because <c>PipelineBuilder</c> closes every decorator over <c>IQuery&lt;TResult&gt;</c></description></item>
    /// </list>
    /// </para>
    /// <para>
    /// Left out on purpose:
    /// <list type="bullet">
    /// <item><description><c>QueryProcessor</c>, because no test here asserts on its output.</description></item>
    /// <item><description>The deliberate-override types <c>LoggingFaultReleaseResult</c>, <c>LoggingFaultLifetimeResult</c>,
    /// <c>DebugLogFaultResult&lt;TTag&gt;</c>, <c>LoggingFaultAsyncResult&lt;TTag&gt;</c> and <c>LoggingFaultStreamItem&lt;TTag&gt;</c>.
    /// Those tests need their loggers to bind to the override, and pre-binding one would make its test pass without checking anything.</description></item>
    /// </list>
    /// </para>
    /// <para>
    /// Naming the internal <c>PipelineBuilder&lt;TResult&gt;</c> by reflection is the single C5 exception: it is allowed
    /// only inside this class, and only to run the type's class constructor.
    /// </para>
    /// <para>
    /// <see cref="Factory"/> is never disposed.
    /// </para>
    /// </summary>
    internal static class Initializer
    {
        public static readonly ILoggerFactory Factory = new LoggerFactory();

        [ModuleInitializer]
        public static void Initialize()
        {
            ApplicationLogging.LoggerFactory = Factory;

            PreBindPipelineBuilder(typeof(ThrowingDisposeDependencyResult));
            PreBindPipelineBuilder(typeof(AsyncOnlyDisposableResult));
            PreBindPipelineBuilder(typeof(AsyncTeardownResult));
            PreBindPipelineBuilder(typeof(AsyncTeardownStreamItem));
            PreBindPipelineBuilder(typeof(FaultingAsyncDisposeResult));
            PreBindPipelineBuilder(typeof(FaultingAsyncDisposeStreamItem));

            RuntimeHelpers.RunClassConstructor(
                typeof(QueryLoggingDecorator<IQuery<ExtensionsLoggingTestQuery.Result>, ExtensionsLoggingTestQuery.Result>).TypeHandle);
        }

        private static void PreBindPipelineBuilder(Type result)
        {
            // PipelineBuilder<TResult> is internal; resolving it by name fails the run at once if it is renamed (C5).
            var openType = typeof(QueryProcessor).Assembly.GetType("Paramore.Darker.PipelineBuilder`1", throwOnError: true)!;
            RuntimeHelpers.RunClassConstructor(openType.MakeGenericType(result).TypeHandle);
        }
    }
}
