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

using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Paramore.Darker.Logging;

namespace Paramore.Darker.Core.Tests
{
    /// <summary>
    /// Pins <see cref="ApplicationLogging.LoggerFactory"/> to <see cref="Factory"/> once, at module load,
    /// before any test runs and before any static logger caches its factory.
    /// <para>
    /// <see cref="Factory"/> is never disposed.
    /// </para>
    /// <para>
    /// This project pins only. Nothing in <c>Core.Tests</c> re-points the global, so no closed type needs
    /// pre-binding. This departs from Brighter's <c>Core.Tests</c> initializer, as ADR 0028 records.
    /// </para>
    /// <para>
    /// In a project where anything can re-point the global, any closed type whose static-logger output a test asserts on is pre-bound in that project's <c>Initializer</c>.
    /// </para>
    /// <para>
    /// The first <c>Core.Tests</c> test that resolves <c>IQueryProcessor</c> from a container, or overrides
    /// the global, makes this project subject to that rule.
    /// </para>
    /// </summary>
    internal static class Initializer
    {
        public static readonly ILoggerFactory Factory = new LoggerFactory();

        [ModuleInitializer]
        public static void Initialize()
        {
            ApplicationLogging.LoggerFactory = Factory;
        }
    }
}
