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

namespace Paramore.Darker.Extensions.AspNetCore.Tests
{
    /// <summary>
    /// Pins <see cref="ApplicationLogging.LoggerFactory"/> to <see cref="Factory"/> once, at module load,
    /// before any test runs.
    /// <para>
    /// This project pins only, for consistency with the other test projects (NFR5). It asserts on no static
    /// logger, so there is no closed type to pre-bind.
    /// </para>
    /// <para>
    /// Unlike Brighter's <c>Extensions.AspNetCore.Tests</c>, it does not serialise the whole assembly and does not
    /// reset the global after each test. Only the two <c>AdoptionDiagnostics</c> tests need serialising, and they
    /// capture through their own container, so nothing here depends on the global being restored (ADR 0028).
    /// </para>
    /// <para>
    /// In a project where anything can re-point the global, any closed type whose static-logger output a test asserts on is pre-bound in that project's <c>Initializer</c>.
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
        }
    }
}
