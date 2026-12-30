using System;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Paramore.Darker.Logging
{
    public static class ApplicationLogging
    {
        public static ILoggerFactory LoggerFactory { get; set; } = new LoggerFactory();

        /// <summary>
        /// Creates a logger from the current <see cref="LoggerFactory"/>.
        /// </summary>
        /// <typeparam name="T">The type whose name categorises the logger.</typeparam>
        /// <returns>
        /// A logger from <see cref="LoggerFactory"/>, or a no-op logger if that factory has been disposed.
        /// </returns>
        /// <remarks>
        /// The factory is owned by whichever container last published it, and that container can be disposed while
        /// others are still live. Static logger fields create their logger once per closed type, so a throw here
        /// would surface as a cached <see cref="TypeInitializationException"/> that fails every later query.
        /// </remarks>
        public static ILogger CreateLogger<T>()
        {
            try
            {
                return LoggerFactory.CreateLogger<T>();
            }
            catch (ObjectDisposedException)
            {
                return NullLogger<T>.Instance;
            }
        }
    }
}
